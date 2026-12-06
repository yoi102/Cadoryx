using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using CommunityToolkit.Mvvm.ComponentModel;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>A choice of what an extrusion or revolution does with its solid: a new body, added to or cut from a body.</summary>
public sealed record SketchFeatureResultChoice(string Key,string Label);

public partial class CadDocumentViewModel
{
    public IReadOnlyList<SketchFeatureResultChoice> SketchFeatureResults {get;}=
    [
        new("NewBody",Strings.ResourceManager.GetString("FeatureResultNewBody",Strings.Culture)??"New body"),
        new("Add",Strings.ResourceManager.GetString("FeatureResultAdd",Strings.Culture)??"Add to selected body"),
        new("Cut",Strings.ResourceManager.GetString("FeatureResultCut",Strings.Culture)??"Cut from selected body"),
    ];
    /// <summary>"NewBody", "Add" or "Cut" (boss / cut extrude and revolve, applied to the one selected body).</summary>
    [ObservableProperty] private string sketchFeatureResult="NewBody";
    partial void OnSketchFeatureResultChanged(string value)=>InvalidatePreview();

    /// <summary>Extrusion draft angle in degrees (0: none); the side faces taper from the sketch plane.</summary>
    [ObservableProperty] private double extrusionDraftDegrees;
    /// <summary>Thin extrusion wall thickness in millimetres (0: a solid extrusion).</summary>
    [ObservableProperty] private double extrusionThinWall;
    partial void OnExtrusionDraftDegreesChanged(double value)=>InvalidatePreview();
    partial void OnExtrusionThinWallChanged(double value)=>InvalidatePreview();

    /// <summary>Adds the extrusion's draft and thin-wall options as features right after it.</summary>
    private ICadDocumentCommand WithExtrusionOptions(ICadDocumentCommand command,GeometryRecipe recipe)
    {
        if(ToolKind!="Extrude"||recipe is not ExtrudeRecipe extrusion)return command;
        var plane=extrusion.Placement;
        if(Math.Abs(ExtrusionDraftDegrees)>1e-9)
        {
            double angle=ExtrusionDraftDegrees*Math.PI/180;
            command=new ChainedCommand(command,(before,after)=>BodyEditCommands.SideDraft(ChainedCommand.NewBody(before,after),plane,angle));
        }
        if(ExtrusionThinWall>0)
        {
            double thickness=ExtrusionThinWall;
            command=new ChainedCommand(command,(before,after)=>BodyEditCommands.ThinWall(ChainedCommand.NewBody(before,after),plane,thickness));
        }
        return command;
    }

    /// <summary>Wraps a new extrusion or revolution so it adds to or cuts from the selected body, when chosen.</summary>
    private ICadDocumentCommand WithSketchFeatureResult(ICadDocumentCommand command)
    {
        if(SketchFeatureResult=="NewBody"||!IsProfileTool)return command;var create=command;
        var bodies=Selection.Items.Select(i=>i.BodyId).Distinct().ToArray();
        // Nothing selected and one solid in the part the shape is made in: that one (2026-12-06: the cut failed, and the body
        // could not be selected while the tool was at work; Esc, select and start again was the way).
        // The part: the chosen one, or the document's only part (review of 2026-12-06: a sketch from the sketch editor, or a
        // document just opened, has no part chosen).
        var parts=Session.Snapshot.Definitions.Values.OfType<PartDefinition>().Select(p=>p.Id).Take(2).ToArray();
        if(bodies.Length==0&&(SelectedTargetPart??(parts.Length==1?parts[0]:null)) is {} part)
        {
            var only=Session.Snapshot.Bodies.Values.Where(b=>b.PartId==part&&b.Geometry.Kind==BodyKind.Solid).Select(b=>b.Id).Take(2).ToArray();
            if(only.Length==1)bodies=only;
        }
        if(bodies.Length!=1)throw new CadValidationException(Strings.ResourceManager.GetString("FeatureResultNeedsBody",Strings.Culture)??
            "Select the one body to add to or cut from.");
        return new SketchFeatureBooleanCommand(create,SketchFeatureResult=="Cut"?BooleanOperation.Cut:BooleanOperation.Fuse,bodies[0]);
    }
}
