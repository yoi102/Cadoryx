using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): one instance of a forming tool on a developed blank, in the blank's own
/// millimetres. A form is not flattened: the blank keeps its outline under it (an extruded hole leaves the hole pierced before forming
/// as a hole of the blank). The view draws the footprint's <see cref="Outline"/> and the centre <see cref="Mark"/> as phantom lines and
/// the <see cref="Cuts"/> made before forming (a louver's or a lanced bridge's slits) as visible lines; the flat DXF puts the cuts on
/// its OUTLINE layer and the outline and mark on FORMS.
/// </summary>
public sealed record FlatPatternForm(SheetMetalFormTool Tool,Point2d Centre,ImmutableArray<FlatPatternCurve> Outline,ImmutableArray<FlatPatternCurve> Cuts,
    ImmutableArray<FlatPatternCurve> Mark)
{
    public const int MaximumForms=4096,MaximumCurves=16;

    public FlatPatternForm Transformed(FlatPatternOrientation orientation)=>orientation.IsIdentity?this:this with
    {
        Centre=orientation.Apply(Centre),Outline=[..Outline.Select(c=>c.Transformed(orientation))],Cuts=[..Cuts.Select(c=>c.Transformed(orientation))],
        Mark=[..Mark.Select(c=>c.Transformed(orientation))]
    };

    public void Validate()
    {
        if(!Enum.IsDefined(Tool)||!double.IsFinite(Centre.X)||!double.IsFinite(Centre.Y)||Math.Abs(Centre.X)>1e9||Math.Abs(Centre.Y)>1e9||
           Outline.IsDefaultOrEmpty||Cuts.IsDefault||Mark.IsDefault||Outline.Length>MaximumCurves||Cuts.Length>MaximumCurves||Mark.Length>MaximumCurves)
            throw CadMessage.Failure("Db.InvalidFlatPatternForm","Invalid form on a flat pattern.");
        foreach(var curve in Outline.Concat(Cuts).Concat(Mark))(curve??throw CadMessage.Failure("Db.InvalidFlatPatternForm","Invalid form on a flat pattern.")).Validate();
    }
}
