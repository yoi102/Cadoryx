using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The component Insert component places, shown under the pointer before the click places it (2026-12-09, follow-up of A1 of
/// docs/CAD_WORKFLOW_COMPARISON.md: the click placed it unseen). Its bodies are drawn see-through and cannot be picked, so a click
/// still picks the face under them, at the place a click there would put the component; the owner says what it is and moves it as
/// the pointer moves. Esc and the end of the command take it away, and nothing of it is left.
/// </summary>
public sealed partial class OcctViewport
{
    private readonly List<(SceneItem Item,Shape Shape,ViewerPresentation Presentation)> componentPreview=[];
    /// <summary>The pointer moved with no button down while a component preview is set: the owner places it at the point under the pointer.</summary>
    public event EventHandler<(int X,int Y)>? ComponentPreviewPointer;
    /// <summary>Where the component preview stands, or null while it is hidden or not set.</summary>
    public RigidTransform3d? ComponentPreviewPlacement {get;private set;}
    /// <summary>How many bodies the component preview has (shown or not).</summary>
    public int ComponentPreviewBodyCount=>componentPreview.Count;

    /// <summary>
    /// The bodies of the component to preview, each with its place in the component's coordinates (<see cref="SceneItem.WorldTransform"/>);
    /// null or none takes the preview away. It stays hidden until <see cref="MoveComponentPreview"/> places it.
    /// </summary>
    public void SetComponentPreview(IReadOnlyList<SceneItem>? items)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        bool had=componentPreview.Count>0;
        ClearComponentPreview();
        if(items is null||items.Count==0){if(had)viewer.Redraw();return;}
        try
        {
            foreach(var item in items)
            {
                var shape=OcctGeometryBridge.ReadShape(item.Geometry,assets);ViewerPresentation presentation;
                try{presentation=viewer.Display(shape);}
                catch{shape.Dispose();throw;}
                componentPreview.Add((item,shape,presentation));
                presentation.SetDisplayMode(ViewerDisplayMode.Shaded);presentation.SetColor(new(0.1,0.8,0.55));presentation.SetTransparency(0.5);
                presentation.SetUnselectable();presentation.Hide();
            }
        }
        catch(Exception failure){Exception? cleanup=null;RunCleanup(ClearComponentPreview,ref cleanup);PreserveGraphicsFailure(failure);throw;}
        viewer.Redraw();
    }
    /// <summary>Puts the component preview at <paramref name="placement"/> (the component's world placement), or hides it (null).</summary>
    public void MoveComponentPreview(RigidTransform3d? placement)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(componentPreview.Count==0){ComponentPreviewPlacement=null;return;}
        if(placement==ComponentPreviewPlacement)return;
        foreach(var (item,_,presentation) in componentPreview)
        {
            if(placement is not {} at){presentation.Hide();continue;}
            using var transform=OcctGeometryBridge.ToNative(at*item.WorldTransform);
            presentation.SetTransform(transform);
            // Displayed again after it was erased, OCCT activates its default selection again: it is taken away each time it is shown.
            if(!presentation.IsVisible){presentation.Show();presentation.SetUnselectable();}
        }
        ComponentPreviewPlacement=placement;
        viewer.Redraw();
    }
    private void ClearComponentPreview()
    {
        Exception? failure=null;
        foreach(var (_,shape,presentation) in componentPreview){DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        componentPreview.Clear();ComponentPreviewPlacement=null;
        ThrowCleanupFailure(failure);
    }
}
