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
    /// <summary>
    /// Chosen for a new extrusion or revolution; in one being edited, an addition and a cut can become each other (P11, 2026-12-09), and one
    /// that makes its own body keeps doing so.
    /// </summary>
    public bool CanChooseSketchFeatureResult=>EditingFeature is not {} id||Session.Snapshot.Features.TryGetValue(id,out var feature)&&
        feature.Recipe is ExtrudeRecipe {Options.Operation:not ExtrusionOperation.NewBody} or RevolveRecipe {Operation:not ExtrusionOperation.NewBody};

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
        if(SketchFeatureResult=="NewBody"||!IsProfileTool)return command;
        return new SketchFeatureBooleanCommand(command,SketchFeatureResult=="Cut"?BooleanOperation.Cut:BooleanOperation.Fuse,ResultTargetBody());
    }

    /// <summary>
    /// A revolution added to or cut from a body is one feature (P11 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09), as an extrusion is; null
    /// for a revolution that makes a body of its own.
    /// </summary>
    private ICadDocumentCommand? SingleRevolutionCommand(RevolveRecipe recipe)
    {
        if(SketchFeatureResult=="NewBody")return null;
        return new AddRevolutionCommand(recipe,SketchFeatureResult=="Cut"?ExtrusionOperation.Cut:ExtrusionOperation.Fuse,ObjectName,ResultTargetBody(),
            UseLinkedSketch?CurrentSketchSource():null);
    }

    /// <summary>
    /// The revolution being edited: one added to or cut from a body takes the form's choice of the two and its input's current result
    /// (P11: which it does is changed in the feature). Between that and a body of its own it cannot change: the inputs differ.
    /// </summary>
    private RevolveRecipe EditedRevolution(RevolveRecipe recipe)
    {
        if(EditingFeature is not {} id||!Session.Snapshot.Features.TryGetValue(id,out var feature)||feature.Recipe is not RevolveRecipe old)return recipe;
        bool joined=old.Operation!=ExtrusionOperation.NewBody;
        if(joined!=(SketchFeatureResult!="NewBody"))
            throw CadMessage.Failure("Commands.ChangingRevolutionOperationRequires","A revolution that makes its own body and one added to or cut from a body are different features: delete it and make the other.");
        return joined?recipe with{Operation=SketchFeatureResult=="Cut"?ExtrusionOperation.Cut:ExtrusionOperation.Fuse,Source=Session.Snapshot.Features[feature.Inputs.Single()].Result}:recipe;
    }
}
