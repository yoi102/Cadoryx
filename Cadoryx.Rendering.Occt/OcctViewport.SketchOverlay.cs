using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;

namespace Cadoryx.Rendering.Occt;

/// <summary>The lines, arcs and shapes of a sketch being drawn in the viewport, shown over the model until it is kept or dropped.</summary>
public sealed partial class OcctViewport
{
    private const int MaxSketchOverlayPoints=20000;
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> sketchOverlays=[];
    public int SketchOverlayCount=>sketchOverlays.Count;

    /// <summary>Shows each polyline as a wire; a single point shows as a small marker. An empty list clears the overlay.</summary>
    public void SetSketchOverlay(IReadOnlyList<IReadOnlyList<Vector3d>> polylines)=>SetSketchOverlay(polylines,null);
    /// <summary>
    /// As <see cref="SetSketchOverlay(IReadOnlyList{IReadOnlyList{Vector3d}})"/>; the lines marked in <paramref name="emphasized"/> are
    /// orange (2026-12-09: the sketch region an extrusion or revolution takes, and the line a revolve turns about).
    /// </summary>
    public void SetSketchOverlay(IReadOnlyList<IReadOnlyList<Vector3d>> polylines,IReadOnlyList<bool>? emphasized)
    {
        ArgumentNullException.ThrowIfNull(polylines);
        if(emphasized is not null&&emphasized.Count!=polylines.Count)throw new ArgumentException(null,nameof(emphasized));
        if(polylines.Sum(p=>p.Count)>MaxSketchOverlayPoints)throw new ArgumentOutOfRangeException(nameof(polylines));
        foreach(var line in polylines)foreach(var point in line)point.Validate();
        ClearSketchOverlays();
        try
        {
            for(int index=0;index<polylines.Count;index++)
            {
                var line=polylines[index];bool orange=emphasized?[index]==true;
                var points=new List<Vector3d>();
                foreach(var point in line)if(points.Count==0||(point-points[^1]).Length>1e-9)points.Add(point);
                if(points.Count==0)continue;
                if(points.Count==1)
                {
                    var at=points[0];
                    using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(at.X,at.Y,at.Z));
                    using var sphereMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(4/PixelsPerMillimeter(at),.02,100));
                    AddSketchOverlay(sphereMaker.Shape(),global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID,transform,true);
                    continue;
                }
                using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
                foreach(var point in points){using var native=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);polygon.Add(native);}
                AddSketchOverlay(polygon.Wire(),global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID,orange:orange);
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearSketchOverlays,ref failure);
            throw;
        }
        viewer.Redraw();
    }

    private void AddSketchOverlay(Shape shape,global::OCCT.TopAbs_ShapeEnum unselectableKind,global::OCCT.gp_Trsf? transform=null,bool ball=false,bool orange=false)
    {
        ViewerPresentation? presentation=null;
        try
        {
            presentation=viewer.Display(shape);presentation.SetColor(orange?new(1,.45,.05):new(.15,.55,1));presentation.SetOverlay(true);
            if(ball)presentation.SetDisplayMode(ViewerDisplayMode.Shaded); // A ball, not the wireframe seam.
            presentation.SetSelectionKind(unselectableKind);if(transform is not null)presentation.SetTransform(transform);
            sketchOverlays.Add((shape,presentation));
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            DisposeOwnedResource(presentation,ref failure);
            DisposeOwnedResource(shape,ref failure);
            throw;
        }
    }

    private void ClearSketchOverlays()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in sketchOverlays)
        {DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        sketchOverlays.Clear();ThrowCleanupFailure(failure);
    }
}
