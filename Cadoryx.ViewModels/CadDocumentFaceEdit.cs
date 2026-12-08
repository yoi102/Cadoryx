using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// P10 (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md): double-clicking a face of the model edits the feature that made that face (the
/// extrusion of a side wall, the fillet of a round, the cut of a hole), as in other CAD programs; before, it was always the last feature
/// of the body.
/// </summary>
public partial class CadDocumentViewModel
{
    /// <summary>The point is on the body, in the body's own coordinates; with no face found there, the body's own feature is edited.</summary>
    public async Task EditFeatureAtAsync(BodyId body,Vector3d localPoint)
    {
        var snapshot=Session.Snapshot;
        if(!snapshot.Bodies.TryGetValue(body,out var found)||found.Producer is not {} last)return;
        FeatureId? target=null;
        if(kernel is IFaceOriginResolver resolver)
        {
            try{target=await resolver.FindFaceOriginAsync(snapshot,body,localPoint,Session.Assets);}
            catch(Exception failure)when(failure is not OutOfMemoryException)
            {System.Diagnostics.Trace.WriteLine($"The feature of the face could not be found: {failure.Message}");}
        }
        if(IsDetached||IsReadOnly||IsClosingRequested||EditingFeature is not null||IsViewportConstructing||Session.Snapshot.StateId!=snapshot.StateId)return;
        var id=target is {} origin&&snapshot.Features.ContainsKey(origin)?origin:last;
        EditFeature(id);
        if(id!=last)ToolStatus=string.Format(Strings.EditFaceFeature,snapshot.Features[id].Name);
    }
}
