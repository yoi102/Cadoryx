using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Features;

/// <summary>The relief cut where a wall runs on past the end of its bend (SOLIDWORKS' auto relief: rectangular, obround or tear).</summary>
public enum SheetMetalReliefKind { Rectangular=0, Obround=1, Tear=2 }
/// <summary>
/// Which wall runs to the corner at a rip: with <see cref="Overlap"/> the larger wall covers the smaller one's edge, with
/// <see cref="Underlap"/> the smaller covers the larger's (ties: the wall nearer the fixed face covers).
/// </summary>
public enum SheetMetalRipCorner { Overlap=0, Underlap=1 }

/// <summary>
/// The fixed face of a conversion, with where it was: a point of it (its centre) and its outward normal, in the coordinates of its part.
/// The face is found again by these when the solid changes.
/// </summary>
public sealed record SheetMetalConversionFace(ExactTopologySelection Face,Vector3d Point,Vector3d Normal);
/// <summary>
/// A bend edge of a conversion, with where it was: its ends and the outward normals of the two faces it joins, in the coordinates of its part.
/// The edge is found again by these when the solid changes.
/// </summary>
public sealed record SheetMetalConversionBend(ExactTopologySelection Edge,Vector3d Start,Vector3d End,Vector3d FirstNormal,Vector3d SecondNormal);

/// <summary>
/// A solid turned into sheet metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), as SOLIDWORKS' Convert to Sheet Metal:
/// the walls are the planar <see cref="FixedFace"/> and the planar faces reached from it across the <see cref="Bends"/>; the solid's other
/// faces are left open. Each wall becomes a plate of <see cref="Thickness"/> inside the solid (its outer size kept) or, with
/// <see cref="ReverseThickness"/>, outside it; each bend edge becomes a bend of inner radius <see cref="BendRadius"/>; an edge between two
/// walls that is not a bend becomes a rip, <see cref="RipGap"/> wide, one wall covering the other's edge as <see cref="Corner"/> says; where
/// a wall runs on past the end of its bend a relief of <see cref="Relief"/> kind, <see cref="ReliefRatio"/> times the thickness wide and deep,
/// is cut. The result is one sheet-metal body developed with <see cref="KFactor"/>; the solid is consumed.
/// </summary>
public sealed record SheetMetalConversionRecipe(GeometryAssetRef Source,SheetMetalConversionFace FixedFace,ImmutableArray<SheetMetalConversionBend> Bends,
    double Thickness,double BendRadius,double KFactor):GeometryRecipe,ISheetMetalFeatureRecipe
{
    /// <summary>The thickness of a new conversion (mm), as the base flange's.</summary>
    public const double DefaultThickness=2;
    /// <summary>The inner bend radius of a new conversion (mm), as the base flange's.</summary>
    public const double DefaultBendRadius=1;
    /// <summary>SOLIDWORKS' K-factor for a new sheet.</summary>
    public const double DefaultKFactor=.5;
    /// <summary>SOLIDWORKS' rip gap for a new conversion (mm).</summary>
    public const double DefaultRipGap=.1;
    /// <summary>SOLIDWORKS' relief ratio for a new sheet: the relief is half the thickness wide and deep.</summary>
    public const double DefaultReliefRatio=.5;
    public const int MaxBends=256;
    public bool ReverseThickness {get;init;}
    public double RipGap {get;init;}=DefaultRipGap;
    public SheetMetalReliefKind Relief {get;init;}
    public double ReliefRatio {get;init;}=DefaultReliefRatio;
    public SheetMetalRipCorner Corner {get;init;}
    public override IEnumerable<GeometryAssetRef> AssetInputs=>[Source];
    /// <summary>The faces and edges picked, fixed face first.</summary>
    public IEnumerable<ExactTopologySelection> Selections=>[FixedFace.Face,..Bends.Select(b=>b.Edge)];

    public override void Validate()
    {
        Source.Validate();
        if(Source.Kind!=BodyKind.Solid)throw CadMessage.Failure("Db.SheetMetalConversionNeedsSolid","Only a solid can be converted to sheet metal.");
        if(FixedFace is null||Bends.IsDefault||Bends.Length>MaxBends||Bends.Any(b=>b is null))
            throw CadMessage.Failure("Db.SheetMetalConversionNeedsFixedFace","Converting to sheet metal needs a fixed face and at most 256 bend edges.");
        var all=Selections.ToArray();
        foreach(var selection in all)
        {
            selection.Validate();
            if(selection.Asset!=Source.AssetId||selection.Revision!=Source.Revision||!SameSource(selection,all[0]))
                throw CadMessage.Failure("Db.SheetMetalConversionPicksOfSource","The fixed face and the bend edges must be of the solid as it is now.");
        }
        if(FixedFace.Face.Kind!=HistoryShapeKind.Face||Bends.Any(b=>b.Edge.Kind!=HistoryShapeKind.Edge))
            throw CadMessage.Failure("Db.SheetMetalConversionPickKinds","The fixed face must be a face and the bends edges.");
        if(Bends.Select(b=>b.Edge.FullTopologyIndex).Distinct().Count()!=Bends.Length)
            throw CadMessage.Failure("Db.SheetMetalConversionEdgeTwice","A bend edge is picked twice.");
        Anchor(FixedFace.Point);Direction(FixedFace.Normal);
        foreach(var bend in Bends)
        {
            Anchor(bend.Start);Anchor(bend.End);Direction(bend.FirstNormal);Direction(bend.SecondNormal);
            if((bend.End-bend.Start).Length<=1e-9)throw CadMessage.Failure("Db.SheetMetalConversionAnchor","Invalid position of a picked face or edge.");
        }
        if(!double.IsFinite(Thickness)||Thickness is <=0 or >100)
            throw CadMessage.Failure("Db.SheetMetalConversionThickness",$"The thickness must be more than 0 and at most 100 mm (it is {Text(Thickness)} mm).",Text(Thickness));
        if(!double.IsFinite(BendRadius)||BendRadius is <1e-3 or >1000)
            throw CadMessage.Failure("Db.SheetMetalConversionBendRadius",$"The bend radius must be from 0.001 to 1000 mm (it is {Text(BendRadius)} mm).",Text(BendRadius));
        if(!double.IsFinite(KFactor)||KFactor is <0 or >1)
            throw CadMessage.Failure("Db.SheetMetalConversionKFactor",$"The K-factor must be from 0 to 1 (it is {Text(KFactor)}).",Text(KFactor));
        if(!double.IsFinite(RipGap)||RipGap is <1e-3 or >100)
            throw CadMessage.Failure("Db.SheetMetalConversionRipGap",$"The rip gap must be from 0.001 to 100 mm (it is {Text(RipGap)} mm).",Text(RipGap));
        if(!Enum.IsDefined(Relief)||!Enum.IsDefined(Corner))throw CadMessage.Failure("Db.SheetMetalConversionOptions","Invalid relief or corner of a conversion to sheet metal.");
        if(!double.IsFinite(ReliefRatio)||ReliefRatio is <.05 or >2)
            throw CadMessage.Failure("Db.SheetMetalConversionReliefRatio",$"The relief ratio must be from 0.05 to 2 (it is {Text(ReliefRatio)}).",Text(ReliefRatio));
    }
    private static bool SameSource(ExactTopologySelection a,ExactTopologySelection b)=>a.DocumentId==b.DocumentId&&a.FeatureId==b.FeatureId&&a.Revision==b.Revision&&
        a.Asset==b.Asset&&a.Fingerprint==b.Fingerprint&&a.AdapterVersion==b.AdapterVersion;
    private static void Anchor(Vector3d point)
    {
        if(!double.IsFinite(point.X)||!double.IsFinite(point.Y)||!double.IsFinite(point.Z)||Math.Abs(point.X)>1e7||Math.Abs(point.Y)>1e7||Math.Abs(point.Z)>1e7)
            throw CadMessage.Failure("Db.SheetMetalConversionAnchor","Invalid position of a picked face or edge.");
    }
    private static void Direction(Vector3d direction)
    {
        Anchor(direction);
        if(Math.Abs(direction.Length-1)>1e-6)throw CadMessage.Failure("Db.SheetMetalConversionAnchor","Invalid position of a picked face or edge.");
    }
    private static string Text(double value)=>value.ToString("0.###",CultureInfo.InvariantCulture);
    /// <summary>Whether the conversion's picks are of the current result of its source feature in <paramref name="document"/>.</summary>
    public bool HasCurrentSource(DocumentSnapshot document)=>document.Id==FixedFace.Face.DocumentId&&
        document.Features.TryGetValue(FixedFace.Face.FeatureId,out var feature)&&!feature.IsStale&&!feature.IsSuppressed&&feature.Result==Source;
}

/// <summary>The values of a conversion to sheet metal that parameters can drive.</summary>
public static class SheetMetalConversionParameters
{
    public static readonly string[] Keys=["Thickness","BendRadius","KFactor","RipGap","ReliefRatio"];
    public static bool Has(string property)=>Keys.Contains(property);
    /// <summary>The K-factor and the relief ratio are ratios, the others lengths.</summary>
    public static bool IsScalar(string property)=>property is "KFactor" or "ReliefRatio";
    public static double Read(SheetMetalConversionRecipe r,string property)=>property switch
    {
        "Thickness"=>r.Thickness,"BendRadius"=>r.BendRadius,"KFactor"=>r.KFactor,"RipGap"=>r.RipGap,"ReliefRatio"=>r.ReliefRatio,
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
    public static SheetMetalConversionRecipe Write(SheetMetalConversionRecipe r,string property,double value)=>property switch
    {
        "Thickness"=>r with{Thickness=value},"BendRadius"=>r with{BendRadius=value},"KFactor"=>r with{KFactor=value},
        "RipGap"=>r with{RipGap=value},"ReliefRatio"=>r with{ReliefRatio=value},
        _=>throw CadMessage.Failure("Db.UnsupportedParameterFeatureField","Unsupported parameter feature field.")
    };
}
