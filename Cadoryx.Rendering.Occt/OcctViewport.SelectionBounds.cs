using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The bounding box of the selection (2026-12-04, FreeCAD's "Bounding box" of the selection): a box drawn around what is
/// highlighted, along the model's axes, so that its overall size can be read.
/// </summary>
public sealed partial class OcctViewport
{
    private bool selectionBoundsVisible;
    private ViewerPresentation? selectionBoundsBox;
    private Shape? selectionBoundsShape;

    /// <summary>The box around what is highlighted, in the model's space; null while nothing is. It is measured whether it is drawn or not.</summary>
    public Bounds3d? SelectionBounds=>SceneEnvelope.Measure(entries.Where(entry=>highlighted.Contains(entry.Key)).Select(entry=>entry.Value.Item));
    /// <summary>The box is drawn now.</summary>
    public bool SelectionBoundsDrawn=>selectionBoundsBox is not null;

    public void SetSelectionBoundsVisible(bool visible)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(selectionBoundsVisible==visible)return;
        selectionBoundsVisible=visible;RebuildSelectionBounds();viewer.Redraw();
    }

    private void ClearSelectionBounds()
    {
        Exception? failure=null;
        DisposeOwnedResource(selectionBoundsBox,ref failure);selectionBoundsBox=null;
        DisposeOwnedResource(selectionBoundsShape,ref failure);selectionBoundsShape=null;
        ThrowCleanupFailure(failure);
    }

    // The box follows what is highlighted and what is shown. The caller redraws.
    private void RebuildSelectionBounds()
    {
        ClearSelectionBounds();
        if(!selectionBoundsVisible||SelectionBounds is not {} bounds)return;
        var a=bounds.Min;var b=bounds.Max;
        if(!double.IsFinite(a.X+a.Y+a.Z+b.X+b.Y+b.Z))return;
        Vector3d Corner(int index)=>new((index&1)==0?a.X:b.X,(index&2)==0?a.Y:b.Y,(index&4)==0?a.Z:b.Z);
        var edges=new List<Shape>();Shape? shape=null;ViewerPresentation? presentation=null;
        try
        {
            // The twelve edges: from each corner along each axis it has not gone along yet. A flat or thin box has fewer.
            for(int corner=0;corner<8;corner++)
                foreach(int bit in new[]{1,2,4})
                {
                    if((corner&bit)!=0)continue;
                    var from=Corner(corner);var to=Corner(corner|bit);
                    if((to-from).Length<1e-9)continue;
                    using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(new global::OCCT.gp_Pnt(from.X,from.Y,from.Z),new global::OCCT.gp_Pnt(to.X,to.Y,to.Z));
                    edges.Add(maker.Edge());
                }
            if(edges.Count==0)return;
            using var compound=new global::OCCT.TopoDS_Compound();
            using var builder=new global::OCCT.TopoDS_Builder();
            builder.MakeCompound(compound);
            using var alias=new global::OCCT.TopoDS_Shape(compound);
            foreach(var edge in edges)builder.Add(alias,edge);
            shape=new global::OCCT.TopoDS_Shape(compound);
            presentation=viewer.Display(shape);
            presentation.SetColor(new(1,0.55,0.1));presentation.SetDisplayMode(ViewerDisplayMode.Wireframe);
            // Edges only, so a face-only selection keeps it out of picking; drawn over the model, so the far edges show too.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);presentation.SetOverlay(true);
            selectionBoundsBox=presentation;selectionBoundsShape=shape;
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            DisposeOwnedResource(presentation,ref failure);
            DisposeOwnedResource(shape,ref failure);
            throw;
        }
        finally{foreach(var edge in edges)edge?.Dispose();}
    }
}
