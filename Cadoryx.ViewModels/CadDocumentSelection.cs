using Cadoryx.Db;
using Cadoryx.Editor;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>The feature that made the one selected body, for "Edit feature" in the viewport menu; null for none or several.</summary>
    public FeatureId? SelectedBodyFeature
    {
        get
        {
            var bodies=Selection.Items.Select(i=>i.BodyId).Distinct().ToArray();
            return bodies.Length==1&&Session.Snapshot.Bodies.TryGetValue(bodies[0],out var body)&&body.Producer is {} id&&
                Session.Snapshot.Features.ContainsKey(id)?id:null;
        }
    }

    /// <summary>Ctrl+A: selects every visible body in every instance of the document.</summary>
    public void SelectAllBodies()=>Selection.Replace(VisibleBodyTargets());
    /// <summary>
    /// Ctrl+I (2026-12-04, Blender's "Invert"): selects every visible body that is not selected and lets go of those that are.
    /// With nothing selected it selects all; with all selected, nothing.
    /// </summary>
    public void InvertBodySelection()
    {
        var selected=Selection.Items.Select(item=>(item.Path,item.BodyId)).ToHashSet();
        Selection.Replace(VisibleBodyTargets().Where(target=>!selected.Contains((target.Path,target.BodyId))));
    }
    // Every visible body in every instance of the document: visible in the document and not hidden in the views (2026-12-04,
    // FreeCAD's "Select visible objects"; "Select all" selected the bodies the views hide too).
    private IEnumerable<SelectionTarget> VisibleBodyTargets()
    {
        var snapshot=Session.Snapshot;
        return snapshot.EnumerateOccurrences()
            .Where(o=>snapshot.Definitions[o.DefinitionId] is PartDefinition)
            .SelectMany(o=>((PartDefinition)snapshot.Definitions[o.DefinitionId]).Bodies
                .Select(id=>snapshot.Bodies[id]).Where(b=>b.IsVisible&&Review.Shows(o.Path,b.Id))
                .Select(b=>new SelectionTarget(o.Path,b.Id,b.Geometry.Revision)));
    }
}

public partial class CadDocumentViewModel
{
    /// <summary>Volume, centre of mass and inertia (unit density) of a body from the kernel, or null when it cannot measure.</summary>
    public async Task<Cadoryx.Kernel.Abstractions.BodyMassProperties?> MeasureMassAsync(CadBody body,CancellationToken token=default)=>
        kernel is Cadoryx.Kernel.Abstractions.IMassPropertiesProvider provider?await provider.MeasureMassPropertiesAsync(body.Geometry,Session.Assets,token):null;
}
