using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

/// <summary>Where an edge flange's length is measured from (SOLIDWORKS swFlangeDimTypes_e: outer and inner virtual sharp, tangent).</summary>
public enum EdgeFlangeLengthMeasure { OuterVirtualSharp=0, InnerVirtualSharp=1, Straight=2 }
/// <summary>Where an edge flange sits against its edge (SOLIDWORKS swFlangePositionTypes_e 1–3).</summary>
public enum EdgeFlangePosition { MaterialInside=0, MaterialOutside=1, BendOutside=2 }
/// <summary>The relief cut beside a bend end where material goes on past it (SOLIDWORKS swSheetMetalReliefTypes_e rectangular and obround).</summary>
public enum EdgeFlangeRelief { Rectangular=0, Obround=1 }

/// <summary>
/// One straight edge an edge flange stands on: where a planar face of the sheet meets a side face of its thickness. <see cref="Start"/> and
/// <see cref="End"/> are the edge's ends in body coordinates, ordered so that the sheet lies on the left seen from <see cref="Normal"/>, the
/// outward normal of the face the edge lies on: <see cref="Inward"/> = <see cref="Normal"/> × <see cref="Direction"/> points into the material.
/// The points are kept so that the edge is found again when the body is rebuilt (<see cref="Edge"/> names it on the body it was picked on).
/// </summary>
public sealed record SheetMetalFlangeEdge(ExactTopologySelection Edge,Vector3d Start,Vector3d End,Vector3d Normal)
{
    [JsonIgnore] public double Length=>(End-Start).Length;
    [JsonIgnore] public Vector3d Direction=>(End-Start)/Length;
    [JsonIgnore] public Vector3d Inward=>Normal.Cross(Direction);
    public void Validate()
    {
        if(Edge is null)throw CadMessage.Failure("Db.EdgeFlangeInvalidEdge","An edge flange needs straight edges between a face of the sheet and a side face.");
        Edge.Validate();CadGuard.Finite(Start.X,Start.Y,Start.Z,End.X,End.Y,End.Z,Normal.X,Normal.Y,Normal.Z);
        if(Edge.Kind!=HistoryShapeKind.Edge||Length is <= 1e-6 or > 1_000_000||Math.Abs(Normal.Length-1)>1e-9||Math.Abs(Normal.Dot(Direction))>1e-9)
            throw CadMessage.Failure("Db.EdgeFlangeInvalidEdge","An edge flange needs straight edges between a face of the sheet and a side face.");
    }
}

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): an edge flange on straight edges of a sheet-metal body, as SOLIDWORKS's Edge
/// Flange. Each edge gets a flange of <see cref="AngleDegrees"/> rising from the face the edge lies on (from the opposite face when
/// <see cref="Flip"/> is set), with the inner bend radius <see cref="BendRadius"/>; the sheet's thickness is measured from the body.
/// <see cref="Length"/> is measured along the wall from the outer or inner virtual sharp, or is the straight wall after the bend
/// (<see cref="LengthMeasure"/>). <see cref="Position"/> puts the outer virtual sharp (material inside) or the inner one (material outside) on
/// the edge, trimming the sheet back, or starts the bend at the edge (bend outside). <see cref="StartOffset"/> and <see cref="EndOffset"/> keep
/// the flange back from the edge's ends; where the sheet goes on beside a bend that cuts into it, a <see cref="Relief"/> of
/// <see cref="ReliefWidth"/> reaching <see cref="ReliefDepth"/> past the bend is cut. Flanges of the feature meeting at a corner of one face
/// are mitred with <see cref="MitreGap"/> between them.
/// </summary>
public sealed record SheetMetalEdgeFlangeRecipe(GeometryAssetRef Source,ImmutableArray<SheetMetalFlangeEdge> Edges,double Length,double AngleDegrees,
    double BendRadius,double KFactor):GeometryRecipe,ISheetMetalFeatureRecipe
{
    public const int MaxEdges=64;
    /// <summary>SOLIDWORKS's relief ratio: relief width and depth are half the thickness unless set.</summary>
    public const double DefaultReliefRatio=0.5;
    public const double DefaultMitreGap=0.25;
    public static double DefaultRelief(double thickness)=>DefaultReliefRatio*thickness;
    public EdgeFlangeLengthMeasure LengthMeasure {get;init;}
    public EdgeFlangePosition Position {get;init;}
    public bool Flip {get;init;}
    public double StartOffset {get;init;}
    public double EndOffset {get;init;}
    public EdgeFlangeRelief Relief {get;init;}
    public double ReliefWidth {get;init;}=1;
    public double ReliefDepth {get;init;}=1;
    public double MitreGap {get;init;}=DefaultMitreGap;
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    [JsonIgnore] public double AngleRadians=>AngleDegrees*Math.PI/180;

    /// <summary>How far into the sheet the bend starts from the edge: the setback that puts the chosen virtual sharp on the edge.</summary>
    public double BendStart(double thickness)=>Position switch
    {
        EdgeFlangePosition.MaterialInside=>(BendRadius+thickness)*Math.Tan(AngleRadians/2),
        EdgeFlangePosition.MaterialOutside=>BendRadius*Math.Tan(AngleRadians/2),
        _=>0
    };
    /// <summary>The straight wall after the bend.</summary>
    public double Wall(double thickness)=>LengthMeasure switch
    {
        EdgeFlangeLengthMeasure.OuterVirtualSharp=>Length-(BendRadius+thickness)*Math.Tan(AngleRadians/2),
        EdgeFlangeLengthMeasure.InnerVirtualSharp=>Length-BendRadius*Math.Tan(AngleRadians/2),
        _=>Length
    };
    /// <summary>Bend allowance BA = θ(R + K·T).</summary>
    public double Allowance(double thickness)=>AngleRadians*(BendRadius+KFactor*thickness);

    public override void Validate()
    {
        Source.Validate();
        if(Source.Kind!=BodyKind.Solid||Edges.IsDefaultOrEmpty||Edges.Length>MaxEdges||Edges.Any(e=>e is null))
            throw CadMessage.Failure("Db.EdgeFlangeInvalidEdge","An edge flange needs straight edges between a face of the sheet and a side face.");
        var first=Edges[0].Edge;
        foreach(var edge in Edges)
        {
            edge.Validate();var e=edge.Edge;
            if(e.DocumentId!=first?.DocumentId||e.FeatureId!=first.FeatureId||e.Fingerprint!=first.Fingerprint||e.AdapterVersion!=first.AdapterVersion||
                e.Asset!=Source.AssetId||e.Revision!=Source.Revision)
                throw CadMessage.Failure("Db.EdgeFlangeEdgesNotOneBody","The edges of an edge flange must all be on the body it is made on.");
        }
        if(Edges.Select(e=>e.Edge.FullTopologyIndex).Distinct().Count()!=Edges.Length)
            throw CadMessage.Failure("Db.EdgeFlangeEdgeTwice","Each edge takes one flange of the feature.");
        if(!double.IsFinite(Length)||Length is <= 1e-6 or > 100_000||!double.IsFinite(AngleDegrees)||AngleDegrees is <= 0 or > 180||
            !Enum.IsDefined(LengthMeasure)||!Enum.IsDefined(Position)||!Enum.IsDefined(Relief))
            throw CadMessage.Failure("Db.EdgeFlangeInvalidLengthAngle","An edge flange needs a positive length and an angle above 0° up to 180°.");
        if(!double.IsFinite(BendRadius)||BendRadius is < 0 or > 10000||!double.IsFinite(KFactor)||KFactor is < 0 or > 1)
            throw CadMessage.Failure("Db.EdgeFlangeBendRadiusKFactor","The bend radius or K-factor of the edge flange is out of range.");
        if(!double.IsFinite(StartOffset)||!double.IsFinite(EndOffset)||StartOffset is < 0 or > 100_000||EndOffset is < 0 or > 100_000||
            !double.IsFinite(ReliefWidth)||!double.IsFinite(ReliefDepth)||ReliefWidth is <= 1e-6 or > 10000||ReliefDepth is < 0 or > 10000||
            !double.IsFinite(MitreGap)||MitreGap is < 0 or > 1000)
            throw CadMessage.Failure("Db.EdgeFlangeOffsetsReliefs","The offsets, relief sizes or mitre gap of the edge flange are out of range.");
        if(AngleDegrees>=180-1e-9&&(Position!=EdgeFlangePosition.BendOutside||LengthMeasure!=EdgeFlangeLengthMeasure.Straight))
            throw CadMessage.Failure("Db.EdgeFlangeHemNoVirtualSharp","A 180° flange has no virtual sharp; measure its straight wall and put the bend outside.");
        foreach(var edge in Edges)
            if(edge.Length-StartOffset-EndOffset<=1e-6)throw CadMessage.Failure("Db.EdgeFlangeOffsetsLeaveNoEdge","The offsets leave none of an edge for its flange.");
    }
}

/// <summary>The numeric fields of an edge flange that parameters can drive, as <see cref="SheetMetalParameters"/> for the base flange. The angle is read and written in radians, as every angle parameter.</summary>
public static class SheetMetalEdgeFlangeParameters
{
    public static readonly ImmutableArray<string> Keys=["Length","Angle","BendRadius","KFactor","StartOffset","EndOffset","ReliefWidth","ReliefDepth","MitreGap"];
    public static bool Has(string property)=>Keys.Contains(property);
    public static double Read(SheetMetalEdgeFlangeRecipe r,string property)=>property switch
    {
        "Length"=>r.Length,"Angle"=>r.AngleRadians,"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,"StartOffset"=>r.StartOffset,"EndOffset"=>r.EndOffset,
        "ReliefWidth"=>r.ReliefWidth,"ReliefDepth"=>r.ReliefDepth,"MitreGap"=>r.MitreGap,
        _=>throw CadMessage.Failure("Db.EdgeFlangeUnknownParameter","The edge flange has no such value.")
    };
    public static SheetMetalEdgeFlangeRecipe Write(SheetMetalEdgeFlangeRecipe r,string property,double value)=>property switch
    {
        "Length"=>r with{Length=value},"Angle"=>r with{AngleDegrees=value*180/Math.PI},"BendRadius"=>r with{BendRadius=value},"KFactor"=>r with{KFactor=value},
        "StartOffset"=>r with{StartOffset=value},"EndOffset"=>r with{EndOffset=value},"ReliefWidth"=>r with{ReliefWidth=value},
        "ReliefDepth"=>r with{ReliefDepth=value},"MitreGap"=>r with{MitreGap=value},
        _=>throw CadMessage.Failure("Db.EdgeFlangeUnknownParameter","The edge flange has no such value.")
    };
}
