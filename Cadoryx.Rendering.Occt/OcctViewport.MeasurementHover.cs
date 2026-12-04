using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private Shape? measurementHoverShape;
    private ViewerPresentation? measurementHoverPresentation;
    private double measurementHoverRadius;
    public Vector3d? MeasurementHoverPoint {get;private set;}
    private void ClearMeasurementHover()
    {
        Exception? failure=null;
        DisposeOwnedResource(measurementHoverPresentation,ref failure);measurementHoverPresentation=null;
        DisposeOwnedResource(measurementHoverShape,ref failure);measurementHoverShape=null;
        MeasurementHoverPoint=null;ThrowCleanupFailure(failure);
    }
    private void ResetMeasurementCapture()
    {
        try{ClearMeasurementHover();}finally{ClearMeasurementFace();}
    }
    private void UpdateMeasurementHover(int x,int y)
    {
        // Measuring an edge or a face shows the one under the mouse by the viewer's own highlight, also when ordinary hover
        // highlighting is off; there is no point to snap to.
        if(pointMeasurementMode==ViewportMeasurementMode.Geometry)
        {
            if(MeasurementHoverPoint is not null)ResetMeasurementCapture();
            if(!highlightWhileHover){viewer.MoveTo(x,y,true);viewer.Redraw();}
            return;
        }
        ViewerDetectionItem? detected=null;
        try
        {
            // Measurement detection remains active even when ordinary hover highlighting is off.
            viewer.MoveTo(x,y);
            detected=viewer.GetDetectedItem();
            var entry=detected is null?null:entries.Values.FirstOrDefault(item=>ReferenceEquals(item.Presentation,detected.Presentation));
            if(entry is null){ResetMeasurementCapture();return;}
            var pick=ResolveMeasurementPoint(entry,detected!.Shape,x,y);
            measurementDetection?.Dispose();measurementDetection=detected;detected=null;
            double radius=Math.Clamp(4/PixelsPerMillimeter(pick.Point),.02,100);
            if(measurementHoverPresentation is null||Math.Abs(radius-measurementHoverRadius)>measurementHoverRadius*.05)
            {
                ClearMeasurementHover();measurementHoverRadius=radius;
                using var hoverMaker=new global::OCCT.BRepPrimAPI_MakeSphere(radius);
                measurementHoverShape=hoverMaker.Shape();
                measurementHoverPresentation=viewer.Display(measurementHoverShape);
                measurementHoverPresentation.SetColor(new(.1,1,.45));
                measurementHoverPresentation.SetOverlay(true);
                measurementHoverPresentation.SetDisplayMode(ViewerDisplayMode.Shaded); // A ball, not the wireframe seam.
                // A simple sphere contains no CompSolid; overlay Z order alone does not disable picking.
                measurementHoverPresentation.SetSelectionKind(global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID);
            }
            using var transform=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(pick.Point.X,pick.Point.Y,pick.Point.Z));
            measurementHoverPresentation.SetTransform(transform);MeasurementHoverPoint=pick.Point;
        }
        catch(Exception error) when(error is CadValidationException or ArgumentException or NotSupportedException or GeometryInspectionException || error.Data["OCCT.Native.StandardFailure"] is true)
        {
            // No valid surface point at this pixel: clear the preview without flooding the status bar.
            ResetMeasurementCapture();
        }
        finally{detected?.Dispose();SuppressHover();viewer.Redraw();}
    }
}
