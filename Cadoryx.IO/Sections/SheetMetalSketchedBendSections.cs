using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// A sketched bend in a recipe (kind "sheet-metal-sketched-bend", 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): its sketch, the
/// bend lines read from it, the fixed point and the bend's values; the sketch plane is the recipe's placement and the bent body its only
/// source. A file that carries one declares <see cref="SheetMetalSketchedBendCapability.Name"/> and is written as
/// <see cref="ExtendedModelingCapability.SheetMetalFeaturesVersion"/>, so an older reader refuses it instead of dropping the bend.
/// </summary>
[MessagePackObject]
public sealed record PackSheetMetalSketchedBend([property:Key(0)] Guid Sketch,[property:Key(1)] PackSheetMetalBendLine[] Lines,
    [property:Key(2)] double FixedX,[property:Key(3)] double FixedY,[property:Key(4)] double AngleDegrees,[property:Key(5)] int Direction,
    [property:Key(6)] int Position,[property:Key(7)] double BendRadius,[property:Key(8)] double KFactor);
[MessagePackObject]
public sealed record PackSheetMetalBendLine([property:Key(0)] Guid Line,[property:Key(1)] double StartX,[property:Key(2)] double StartY,
    [property:Key(3)] double EndX,[property:Key(4)] double EndY);

/// <summary>Reader capability for sketched bends (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
public static class SheetMetalSketchedBendCapability
{
    public const string Name="cadoryx.sheet-metal-sketched-bends.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalSketchedBendRecipe);
}

internal static partial class MessagePackSections
{
    private const string SketchedBendKind="sheet-metal-sketched-bend";
    private static PackRecipe PackSheetMetalSketchedBend(SheetMetalSketchedBendRecipe recipe)
    {
        recipe.Validate();
        return new(SketchedBendKind,[],T(recipe.Plane),[G(recipe.Source)],[],0,SketchedBend:new(recipe.Sketch.Value,
            [..recipe.Lines.Select(l=>new PackSheetMetalBendLine(l.Line.Value,l.Start.X,l.Start.Y,l.End.X,l.End.Y))],recipe.FixedPoint.X,recipe.FixedPoint.Y,
            recipe.AngleDegrees,(int)recipe.Direction,(int)recipe.Position,recipe.BendRadius,recipe.KFactor));
    }
    private static SheetMetalSketchedBendRecipe ReadSheetMetalSketchedBend(PackRecipe r)
    {
        if(r.Kind!=SketchedBendKind||r.Numbers is not {Length:0}||r.Placement is null||r.Sources is not {Length:1}||r.Profile is not {Length:0}||r.Operation!=0||
            r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||r.MixedHoles is not null||r.Islands is not null||
            r.SplineControls is not null||r.SplineHoles is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||
            r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||
            r.SplineKnots is not null||r.SplineHoleKnots is not null||r.ContourLocal is not null||r.FaceEdit is not null||r.PathSource is not null||
            r.FeaturePattern is not null||r.ThreadFeature is not null||r.PartBasics is not null||
            r.SketchedBend is not {Lines:not null} b||b.Lines.Any(l=>l is null)||b.Direction is not (0 or 1)||b.Position is <0 or >3)
            throw new CadMessage("IO.InvalidSheetMetalSketchedBend","Invalid sketched bend.").Corrupt();
        var recipe=new SheetMetalSketchedBendRecipe(G(r.Sources[0]),new SketchId(b.Sketch),T(r.Placement),
            [..b.Lines.Select(l=>new SheetMetalBendLine(new SketchEntityId(l.Line),new(l.StartX,l.StartY),new(l.EndX,l.EndY)))],
            new(b.FixedX,b.FixedY),b.AngleDegrees,(SheetMetalBendDirection)b.Direction,(SheetMetalBendPosition)b.Position,b.BendRadius,b.KFactor);
        try{recipe.Validate();}
        catch(CadValidationException error){throw new InvalidDataException(error.Message,error).Keeping(error);}
        return recipe;
    }
}
