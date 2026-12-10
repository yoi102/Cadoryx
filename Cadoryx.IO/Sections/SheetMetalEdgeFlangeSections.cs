using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): an edge flange (kind "sheet-metal-edge-flange", <see cref="PackRecipe"/> key 32).
/// <see cref="Values"/> are the length, angle in degrees, inner bend radius, K-factor, start and end offsets, relief width and depth and the
/// mitre gap. A file that carries one declares <see cref="SheetMetalEdgeFlangeCapability.Name"/> and is written as
/// <see cref="ExtendedModelingCapability.SheetMetalFeaturesVersion"/>, so an older reader refuses it instead of dropping what it does not know.
/// </summary>
[MessagePackObject]
public sealed record PackSheetMetalEdgeFlange([property:Key(0)] PackSheetMetalFlangeEdge[] Edges,[property:Key(1)] double[] Values,
    [property:Key(2)] int LengthMeasure,[property:Key(3)] int Position,[property:Key(4)] bool Flip,[property:Key(5)] int Relief);
/// <summary>One edge of an edge flange: the picked edge, its ends and the outward normal of the face it lies on, in body coordinates.</summary>
[MessagePackObject]
public sealed record PackSheetMetalFlangeEdge([property:Key(0)] PackExactTopologySelection Edge,[property:Key(1)] double[] Start,
    [property:Key(2)] double[] End,[property:Key(3)] double[] Normal);

/// <summary>Reader capability for edge flanges (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
public static class SheetMetalEdgeFlangeCapability
{
    public const string Name="cadoryx.sheet-metal-edge-flanges.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>Uses(f.Recipe));
    public static bool Uses(GeometryRecipe recipe)=>recipe is SheetMetalEdgeFlangeRecipe;
}

internal static partial class MessagePackSections
{
    private const string EdgeFlangeKind="sheet-metal-edge-flange";
    private static double[] EdgeFlangeVector(Vector3d v)=>[v.X,v.Y,v.Z];
    private static Vector3d EdgeFlangeVector(double[]? v)=>v is {Length:3}?new(v[0],v[1],v[2]):throw InvalidEdgeFlange();
    private static Exception InvalidEdgeFlange()=>new CadMessage("IO.InvalidSheetMetalEdgeFlange","Invalid sheet-metal edge flange.").Corrupt();

    private static PackRecipe PackSheetMetalEdgeFlange(SheetMetalEdgeFlangeRecipe recipe)
    {
        recipe.Validate();
        return new(EdgeFlangeKind,[],null,[G(recipe.Source)],[],0,EdgeFlange:new(
            [..recipe.Edges.Select(e=>new PackSheetMetalFlangeEdge(PackExact(e.Edge),EdgeFlangeVector(e.Start),EdgeFlangeVector(e.End),EdgeFlangeVector(e.Normal)))],
            [recipe.Length,recipe.AngleDegrees,recipe.BendRadius,recipe.KFactor,recipe.StartOffset,recipe.EndOffset,recipe.ReliefWidth,recipe.ReliefDepth,recipe.MitreGap],
            (int)recipe.LengthMeasure,(int)recipe.Position,recipe.Flip,(int)recipe.Relief));
    }

    private static SheetMetalEdgeFlangeRecipe ReadSheetMetalEdgeFlange(PackRecipe r)
    {
        if(r.Kind!=EdgeFlangeKind||r.EdgeFlange is not {} p||r.Numbers is not {Length:0}||r.Placement is not null||r.Sources is not {Length:1}||
            r.Profile is not {Length:0}||r.Operation!=0||r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||r.MixedHoles is not null||
            r.Islands is not null||r.SplineControls is not null||r.SplineHoles is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||
            r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||
            r.SplineKnots is not null||r.SplineHoleKnots is not null||r.ContourLocal is not null||r.FaceEdit is not null||r.PathSource is not null||
            r.FeaturePattern is not null||r.ThreadFeature is not null||r.PartBasics is not null||
            p.Edges is not {Length:>0 and <=SheetMetalEdgeFlangeRecipe.MaxEdges}||p.Values is not {Length:9}||p.Edges.Any(e=>e?.Edge is null)||
            !Enum.IsDefined((EdgeFlangeLengthMeasure)p.LengthMeasure)||!Enum.IsDefined((EdgeFlangePosition)p.Position)||!Enum.IsDefined((EdgeFlangeRelief)p.Relief))
            throw InvalidEdgeFlange();
        var v=p.Values;
        var result=new SheetMetalEdgeFlangeRecipe(G(r.Sources[0]),
            [..p.Edges.Select(e=>new SheetMetalFlangeEdge(UnpackExact(e.Edge),EdgeFlangeVector(e.Start),EdgeFlangeVector(e.End),EdgeFlangeVector(e.Normal)))],
            v[0],v[1],v[2],v[3])
        {
            StartOffset=v[4],EndOffset=v[5],ReliefWidth=v[6],ReliefDepth=v[7],MitreGap=v[8],
            LengthMeasure=(EdgeFlangeLengthMeasure)p.LengthMeasure,Position=(EdgeFlangePosition)p.Position,Flip=p.Flip,Relief=(EdgeFlangeRelief)p.Relief
        };
        result.Validate();return result;
    }
}
