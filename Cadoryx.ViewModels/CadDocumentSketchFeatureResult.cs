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

    /// <summary>Wraps a new extrusion or revolution so it adds to or cuts from the selected body, when chosen.</summary>
    private ICadDocumentCommand WithSketchFeatureResult(ICadDocumentCommand command)
    {
        if(command is not AddBodyCommand create||SketchFeatureResult=="NewBody"||!IsProfileTool)return command;
        var bodies=Selection.Items.Select(i=>i.BodyId).Distinct().ToArray();
        if(bodies.Length!=1)throw new CadValidationException(Strings.ResourceManager.GetString("FeatureResultNeedsBody",Strings.Culture)??
            "Select the one body to add to or cut from.");
        return new SketchFeatureBooleanCommand(create,SketchFeatureResult=="Cut"?BooleanOperation.Cut:BooleanOperation.Fuse,bodies[0]);
    }
}
