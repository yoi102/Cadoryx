using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using OcctSharp;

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
                using var sphereMaker=OcctSharp.OwnedValues.BRepPrimAPIMakeSphere.Create(Math.Clamp(6/PixelsPerMillimeter(point),.02,100));
                var sphere=sphereMaker.Shape();
                Add(sphere,ShapeKind.CompSolid,transform);
            }
            for(int i=1;i<measurementOverlayPoints.Length;i++)
            {
                var a=measurementOverlayPoints[i-1];var b=measurementOverlayPoints[i];
                if((b-a).Length<1e-9)continue;
                using var overlayMaker=OcctSharp.OwnedValues.BRepBuilderAPIMakePolygon.Create();
                overlayMaker.Add(new OcctSharp.Point3d(a.X,a.Y,a.Z));
                overlayMaker.Add(new OcctSharp.Point3d(b.X,b.Y,b.Z));
                Add(overlayMaker.Wire(),ShapeKind.CompSolid);
            }
        }
        catch(Exception error)
        {
            Exception? failure=error;
            RunCleanup(()=>PreserveGraphicsFailure(error),ref failure);
            RunCleanup(ClearMeasurementOverlays,ref failure);
            throw;
        }
        void Add(Shape shape,ShapeKind unselectableKind,GpTrsf? transform=null)
        {
            ViewerPresentation? presentation=null;
            try
            {
                presentation=viewer.Display(shape);presentation.SetColor(new(1,.72,.08));presentation.SetOverlay(true);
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
