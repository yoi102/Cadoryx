using Cadoryx.Lang.Strings;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>
    /// A new sketch on a datum plane (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): from the plane's row in the model tree. The
    /// sketch is bound to the plane, so it follows the plane as it moves with what it is built on.
    /// </summary>
    public async Task SketchOnDatumAsync(Guid plane)
    {
        if(ActiveDocument is not {} doc||doc.IsReadOnly||doc.IsDetached||RefuseWhileEditing())return;
        if(!doc.Session.Snapshot.Datums.Planes.TryGetValue(plane,out var datum))return;
        if(datum.IsStale){doc.ToolStatus=Strings.Stale;return;}
        var sketch=Cadoryx.Db.Sketches.CadSketch.Create(datum.PartId,Strings.Sketch+" "+(doc.Session.Snapshot.Sketches.Count+1),datum.Frame);
        await RunEditorAsync(async()=>{await using var editor=new SketchEditorViewModel(doc,kernel,sketchSolver,sketch,true,datum.Id,sketchDwgReader);await sketchEditor.ShowAsync(editor);});
    }
}
