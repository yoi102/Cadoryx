using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// A solid converted to sheet metal (kind "sheet-metal-conversion", 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the fixed face
/// and the bend edges as exact picks with where they were (point and normal of the face; ends and the two face normals of each edge), the
/// thickness side, the relief and the rip corner. The recipe's numbers are [thickness, bend radius, K-factor, rip gap, relief ratio].
/// </summary>
[MessagePackObject]
public sealed record PackSheetMetalConversion([property:Key(0)] PackExactTopologySelection FixedFace,[property:Key(1)] double[] FixedAnchor,
    [property:Key(2)] PackExactTopologySelection[] Bends,[property:Key(3)] double[][] BendAnchors,[property:Key(4)] bool ReverseThickness,
    [property:Key(5)] int Relief,[property:Key(6)] int Corner);

/// <summary>
/// Reader capability for conversions to sheet metal. A file that has one declares <see cref="Name"/> and is written as
/// <see cref="ExtendedModelingCapability.SheetMetalFeaturesVersion"/>, so an older reader refuses it instead of dropping what it does not know.
/// </summary>
public static class SheetMetalConversionCapability
{
    public const string Name="cadoryx.sheet-metal-conversion.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalConversionRecipe);
}

internal static partial class MessagePackSections
{
    private const string SheetMetalConversionKind="sheet-metal-conversion";
    private static double[] Triple(Vector3d v)=>[v.X,v.Y,v.Z];
    private static Vector3d Triple(double[] values,int at)=>new(values[at],values[at+1],values[at+2]);

    private static PackRecipe PackSheetMetalConversion(SheetMetalConversionRecipe recipe)
    {
        recipe.Validate();
        return new(SheetMetalConversionKind,[recipe.Thickness,recipe.BendRadius,recipe.KFactor,recipe.RipGap,recipe.ReliefRatio],null,[G(recipe.Source)],[],0,
            SheetMetalConversion:new(PackExact(recipe.FixedFace.Face),[..Triple(recipe.FixedFace.Point),..Triple(recipe.FixedFace.Normal)],
                [..recipe.Bends.Select(b=>PackExact(b.Edge))],[..recipe.Bends.Select(b=>(double[])[..Triple(b.Start),..Triple(b.End),..Triple(b.FirstNormal),..Triple(b.SecondNormal)])],
                recipe.ReverseThickness,(int)recipe.Relief,(int)recipe.Corner));
    }

    private static SheetMetalConversionRecipe ReadSheetMetalConversion(PackRecipe r)
    {
        var c=r.SheetMetalConversion;
        if(c is null||r.Numbers is not {Length:5}||r.Placement is not null||r.Sources is not {Length:1}||r.Profile is not {Length:0}||r.Operation!=0||
            r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||r.MixedHoles is not null||r.Islands is not null||r.SplineControls is not null||
            r.SplineHoles is not null||r.SplineKnots is not null||r.SplineHoleKnots is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||
            r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||r.ContourLocal is not null||
            r.FaceEdit is not null||r.PathSource is not null||r.FeaturePattern is not null||r.ThreadFeature is not null||r.PartBasics is not null||
            c.FixedFace is null||c.FixedAnchor is not {Length:6}||c.Bends is null||c.BendAnchors is null||c.Bends.Length!=c.BendAnchors.Length||
            c.Bends.Length>SheetMetalConversionRecipe.MaxBends||c.Bends.Any(b=>b is null)||c.BendAnchors.Any(a=>a is not {Length:12})||
            c.Relief is < 0 or > 2||c.Corner is < 0 or > 1)
            throw new CadMessage("IO.InvalidSheetMetalConversion","Invalid conversion to sheet metal.").Corrupt();
        var n=r.Numbers;
        var recipe=new SheetMetalConversionRecipe(G(r.Sources[0]),new(UnpackExact(c.FixedFace),Triple(c.FixedAnchor,0),Triple(c.FixedAnchor,3)),
            [..c.Bends.Select((b,i)=>new SheetMetalConversionBend(UnpackExact(b),Triple(c.BendAnchors[i],0),Triple(c.BendAnchors[i],3),Triple(c.BendAnchors[i],6),Triple(c.BendAnchors[i],9)))],
            n[0],n[1],n[2])
        {
            ReverseThickness=c.ReverseThickness,RipGap=n[3],ReliefRatio=n[4],Relief=(SheetMetalReliefKind)c.Relief,Corner=(SheetMetalRipCorner)c.Corner
        };
        try{recipe.Validate();}catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
}
