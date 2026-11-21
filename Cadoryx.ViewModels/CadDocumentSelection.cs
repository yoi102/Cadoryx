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
    public void SelectAllBodies()
    {
        var snapshot=Session.Snapshot;
        Selection.Replace(snapshot.EnumerateOccurrences()
            .Where(o=>snapshot.Definitions[o.DefinitionId] is PartDefinition)
            .SelectMany(o=>((PartDefinition)snapshot.Definitions[o.DefinitionId]).Bodies
                .Select(id=>snapshot.Bodies[id]).Where(b=>b.IsVisible)
                .Select(b=>new SelectionTarget(o.Path,b.Id,b.Geometry.Revision))));
    }
}

public partial class CadDocumentViewModel
{
    /// <summary>Volume, centre of mass and inertia (unit density) of a body from the kernel, or null when it cannot measure.</summary>
    public async Task<Cadoryx.Kernel.Abstractions.BodyMassProperties?> MeasureMassAsync(CadBody body,CancellationToken token=default)=>
        kernel is Cadoryx.Kernel.Abstractions.IMassPropertiesProvider provider?await provider.MeasureMassPropertiesAsync(body.Geometry,Session.Assets,token):null;
}
