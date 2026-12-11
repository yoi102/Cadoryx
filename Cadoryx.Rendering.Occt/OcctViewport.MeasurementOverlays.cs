using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private Vector3d[] measurementOverlayPoints=[];
    private readonly List<(Shape Shape,ViewerPresentation Presentation)> measurementOverlays=[];
    public int MeasurementPointVisualCount=>measurementOverlayPoints.Length;
    public void SetMeasurementOverlay(IEnumerable<Vector3d> points)
    {
        var copied=points.Take(4).ToArray();if(copied.Length>3)throw new ArgumentOutOfRangeException(nameof(points));
        foreach(var point in copied)point.Validate();measurementOverlayPoints=copied;RebuildMeasurementOverlays();viewer.Redraw();
    }
    private void ClearMeasurementOverlays()
    {
        Exception? failure=null;
        foreach(var (shape,presentation) in measurementOverlays)
        {DisposeOwnedResource(presentation,ref failure);DisposeOwnedResource(shape,ref failure);}
        measurementOverlays.Clear();ThrowCleanupFailure(failure);
    }
    private void RebuildMeasurementOverlays()
    {
        ClearMeasurementOverlays();
        try
        {
            foreach(var point in measurementOverlayPoints)
            {
                using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(point.X,point.Y,point.Z));
                using var sphereMaker=new global::OCCT.BRepPrimAPI_MakeSphere(Math.Clamp(6/PixelsPerMillimeter(point),.02,100));
                var sphere=sphereMaker.Shape();
                Add(sphere,global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID,transform,true);
            }
            for(int i=1;i<measurementOverlayPoints.Length;i++)
            {
                var a=measurementOverlayPoints[i-1];var b=measurementOverlayPoints[i];
                if((b-a).Length<1e-9)continue;
                using var overlayMaker=new global::OCCT.BRepBuilderAPI_MakePolygon();
                using(var pa=new global::OCCT.gp_Pnt(a.X,a.Y,a.Z))overlayMaker.Add(pa);
                using(var pb=new global::OCCT.gp_Pnt(b.X,b.Y,b.Z))overlayMaker.Add(pb);
                Add(overlayMaker.Wire(),global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID);
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearMeasurementOverlays,ref failure);
            throw;
        }
        void Add(Shape shape,global::OCCT.TopAbs_ShapeEnum unselectableKind,global::OCCT.gp_Trsf? transform=null,bool ball=false)
        {
            ViewerPresentation? presentation=null;
            try
            {
                presentation=viewer.Display(shape);presentation.SetColor(new(1,.72,.08));presentation.SetOverlay(true);
                if(ball)presentation.SetDisplayMode(ViewerDisplayMode.Shaded); // A ball, not the wireframe seam.
                presentation.SetSelectionKind(unselectableKind);if(transform is not null)presentation.SetTransform(transform);
                measurementOverlays.Add((shape,presentation));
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
    }
}
