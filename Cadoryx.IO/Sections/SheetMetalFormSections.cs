using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (forming tools): a <see cref="SheetMetalFormRecipe"/> is the recipe kind
/// "sheet-metal-form" with its face's plane as the placement, its source as the one input and its tool, points and values in
/// <see cref="PackRecipe"/> key 35; a developed blank keeps its forms in <see cref="PackFlatPattern"/> key 4. A file that carries either,
/// or a flat-pattern view that draws form outlines, declares <see cref="SheetMetalFormCapability.Name"/> and is written as
/// <see cref="ExtendedModelingCapability.SheetMetalFeaturesVersion"/>, so an older reader refuses it instead of losing it.
/// </summary>
[MessagePackObject] public sealed record PackSheetMetalForm([property:Key(0)] int Tool,[property:Key(1)] int Direction,[property:Key(2)] double[] Points,
    [property:Key(3)] double Angle,[property:Key(4)] double Diameter,[property:Key(5)] double Height,[property:Key(6)] double DraftAngle,
    [property:Key(7)] double DieRadius,[property:Key(8)] double PunchRadius,[property:Key(9)] double Length,[property:Key(10)] double Width,
    [property:Key(11)] double BendRadius,[property:Key(12)] double KFactor);
/// <summary>A form on a developed blank: its tool, centre, outline, cuts and centre mark.</summary>
[MessagePackObject] public sealed record PackFlatForm([property:Key(0)] int Tool,[property:Key(1)] double[] Centre,[property:Key(2)] PackFlatCurve[] Outline,
    [property:Key(3)] PackFlatCurve[] Cuts,[property:Key(4)] PackFlatCurve[] Mark);

/// <summary>Reader capability for forming tools (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5).</summary>
public static class SheetMetalFormCapability
{
    public const string Name="cadoryx.sheet-metal-forming-tools.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalFormRecipe)||
        snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>v.FlatPattern is {Forms.IsDefaultOrEmpty:false}||
            !v.Strokes.IsDefault&&v.Strokes.Any(stroke=>stroke.Kind==DrawingLineKind.FormOutline)));
}

internal static partial class MessagePackSections
{
    private static PackRecipe PackSheetMetalForm(SheetMetalFormRecipe r)=>new("sheet-metal-form",[],T(r.Plane),[G(r.Source)],[],0,
        SheetMetalForm:new((int)r.Tool,(int)r.Direction,[..r.Points.SelectMany(p=>new[]{p.X,p.Y})],r.AngleRadians,r.Diameter,r.Height,r.DraftAngleRadians,
            r.DieRadius,r.PunchRadius,r.Length,r.Width,r.BendRadius,r.KFactor));

    private static SheetMetalFormRecipe ReadSheetMetalForm(PackRecipe r)
    {
        static InvalidDataException Invalid()=>new CadMessage("IO.InvalidSheetMetalForm","Invalid forming tool feature.").Corrupt();
        if(r.Numbers is not {Length:0}||r.Placement is null||r.Sources is not {Length:1}||r.Profile is not {Length:0}||r.Operation!=0||
            r.Holes is not null||r.PolygonHoles is not null||r.MixedCurves is not null||r.MixedHoles is not null||r.Islands is not null||
            r.SplineControls is not null||r.SplineHoles is not null||r.Repetition is not null||r.Hole is not null||r.Extrusion is not null||
            r.Guided is not null||r.FaceFeature is not null||r.RevolveAxis is not null||r.HolePattern is not null||r.ExtrusionPattern is not null||
            r.SplineKnots is not null||r.SplineHoleKnots is not null||r.ContourLocal is not null||r.FaceEdit is not null||r.PathSource is not null||
            r.FeaturePattern is not null||r.ThreadFeature is not null||r.PartBasics is not null||
            r.SheetMetalForm is not {Points:{Length:>=2 and <=2*SheetMetalFormRecipe.MaximumPoints} points} form||points.Length%2!=0)
            throw Invalid();
        try
        {
            var result=new SheetMetalFormRecipe(G(r.Sources[0]),T(r.Placement),[..Enumerable.Range(0,points.Length/2).Select(i=>new Point2d(points[2*i],points[2*i+1]))],
                (SheetMetalFormTool)form.Tool,(SheetMetalBendDirection)form.Direction,form.Angle,form.Diameter,form.Height,form.DraftAngle,form.DieRadius,form.PunchRadius,
                form.Length,form.Width,form.BendRadius,form.KFactor);
            result.Validate();return result;
        }
        catch(CadValidationException error){throw new CadMessage("IO.InvalidSheetMetalForm","Invalid forming tool feature.").Corrupt(error);}
    }

    private static PackFlatForm[]? PackFlatForms(SheetMetalFlatPattern blank)=>blank.Forms.IsDefaultOrEmpty?null:
        [..blank.Forms.Select(f=>new PackFlatForm((int)f.Tool,FlatPoints(f.Centre),[..f.Outline.Select(PackFlat)],[..f.Cuts.Select(PackFlat)],[..f.Mark.Select(PackFlat)]))];
    private static ImmutableArray<FlatPatternForm> FlatForms(PackFlatForm[]? forms)
    {
        if(forms is null)return [];
        if(forms.Length>FlatPatternForm.MaximumForms)throw MalformedFlat();
        return [..forms.Select(f=>f?.Centre is not {Length:2}||f.Outline is null||f.Cuts is null||f.Mark is null||
            f.Outline.Length+f.Cuts.Length+f.Mark.Length>3*FlatPatternForm.MaximumCurves?throw MalformedFlat():
            new FlatPatternForm((SheetMetalFormTool)f.Tool,new(f.Centre[0],f.Centre[1]),[..f.Outline.Select(Flat)],[..f.Cuts.Select(Flat)],[..f.Mark.Select(Flat)]))];
    }
}
