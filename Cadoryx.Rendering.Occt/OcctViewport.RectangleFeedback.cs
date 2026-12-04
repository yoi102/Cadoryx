using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private Shape? selectionRectangleShape;
    private ViewerPresentation? selectionRectangle;
    private (int X,int Y)? selectionRectangleEnd;
    public bool HasSelectionRectangle=>selectionRectangle is not null;

    private bool ClearSelectionRectangle()
    {
        bool shown=HasSelectionRectangle;
        Exception? failure=null;
        DisposeOwnedResource(selectionRectangle,ref failure);selectionRectangle=null;
        DisposeOwnedResource(selectionRectangleShape,ref failure);selectionRectangleShape=null;
        selectionRectangleEnd=null;ThrowCleanupFailure(failure);
        return shown;
    }

    private void CancelSelectionRectangleGesture()
    {
        // Camera/scene changes invalidate screen coordinates for an ordinary
        // selection gesture. Handle and construction gestures keep their routes.
        if(selectionDragAllowed&&pressedButtons==1&&!constructing&&!cubeClick&&
            dragOccurrence is null&&draggingSolidHandle is null)
            CancelInput();
        else if(ClearSelectionRectangle())viewer.Redraw();
    }

    private void UpdateSelectionRectangle(int x,int y,int buttons)
    {
        if(!selectionDragAllowed||pressedButtons!=1||buttons!=1||constructing||cubeClick||selectionClick||
            dragOccurrence is not null||draggingSolidHandle is not null||Math.Abs(x-pressX)<=2||Math.Abs(y-pressY)<=2)
        {
            if(ClearSelectionRectangle())viewer.Redraw();
            return;
        }
        // Blue: dragged left to right, selects what lies wholly inside. Green: right to left, also what it crosses.
        ShowScreenRectangle(x,y,x<pressX?new(.15,.8,.3):new(.05,.65,.95));
    }

    /// <summary>The point of the plane through the camera's target that faces the eye, seen at a pixel of the view.</summary>
    private Vector3d PointOnTargetPlane(CadCamera camera,int sx,int sy)
    {
        var normal=(camera.Eye-camera.Target).Normalized();
        var ray=viewer.GetPickRay(sx,sy);
        var origin=new Vector3d(ray.Origin.X,ray.Origin.Y,ray.Origin.Z);
        var direction=new Vector3d(ray.Direction.X,ray.Direction.Y,ray.Direction.Z);
        double denominator=normal.Dot(direction);
        if(denominator==0)throw new InvalidOperationException("Selection outline ray is parallel to the camera plane.");
        double distance=normal.Dot(camera.Target-origin)/denominator;
        if(!double.IsFinite(distance)||distance<0)throw new InvalidOperationException("Selection outline is outside the camera plane.");
        return origin+direction*distance;
    }

    /// <summary>Draws the outline of the rectangle dragged from the press point to (x, y) over the scene, in one colour.</summary>
    private void ShowScreenRectangle(int x,int y,ViewerColor color)
    {
        if(selectionRectangleEnd==(x,y))return;
        var camera=CaptureCamera();
        // OCCT's integer pick coordinates address pixel boundaries; wire
        // rasterization uses pixel centers. Align the visible stroke with
        // the pointer rectangle, including the first/last client pixels.
        Vector3d At(int sx,int sy)=>PointOnTargetPlane(camera,sx+1,sy-1);
        Vector3d[] points=[At(pressX,pressY),At(x,pressY),At(x,y),At(pressX,y)];
        var edges=new List<Shape>();Shape? shape=null;ViewerPresentation? presentation=null;
        try
        {
            for(int index=0;index<4;index++)
            {
                var a=points[index];var b=points[(index+1)%4];
                using var edgeMaker=new global::OCCT.BRepBuilderAPI_MakeEdge(
                    new global::OCCT.gp_Pnt(a.X,a.Y,a.Z),new global::OCCT.gp_Pnt(b.X,b.Y,b.Z));
                edges.Add(edgeMaker.Edge());
            }
            IReadOnlyList<Shape> construction108_1Inputs=edges;
            ArgumentNullException.ThrowIfNull(construction108_1Inputs);
            if(construction108_1Inputs.Count==0)throw new ArgumentException("A compound requires at least one shape.","shapes");
            using var construction108_1Value=new global::OCCT.TopoDS_Compound();
            using var construction108_1Builder=new global::OCCT.TopoDS_Builder();
            construction108_1Builder.MakeCompound(construction108_1Value);
            using var construction108_1Alias=new global::OCCT.TopoDS_Shape(construction108_1Value);
            foreach(var construction108_1Child in construction108_1Inputs)
            {
                if(construction108_1Child is null)throw new ArgumentException("A shape collection contains null.","shapes");
                construction108_1Builder.Add(construction108_1Alias,construction108_1Child);
            }
            shape=new global::OCCT.TopoDS_Shape(construction108_1Value);
            construction108_1Alias?.Dispose();construction108_1Value?.Dispose();construction108_1Builder?.Dispose();
            presentation=viewer.Display(shape);
            presentation.SetDisplayMode(ViewerDisplayMode.Wireframe);
            presentation.SetColor(color);
            presentation.SetOverlay(true);
            // The compound contains edges only. Face selection creates no
            // sensitive entities, so the outline cannot become a model pick.
            presentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            ClearSelectionRectangle();selectionRectangleShape=shape;selectionRectangle=presentation;
            selectionRectangleEnd=(x,y);shape=null;presentation=null;viewer.Redraw();
        }
        finally{presentation?.Dispose();shape?.Dispose();foreach(var edge in edges)edge?.Dispose();}
    }
}
