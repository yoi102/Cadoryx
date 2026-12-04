using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

// View commands that move the camera without a standard direction: zoom in and out, zoom to a dragged window, turn by a step.
// Each gives the camera to move to; the pane animates to it as it does to a standard view.
public sealed partial class OcctViewport
{
    private bool zoomWindow,zoomWindowDrag;

    /// <summary>The next left drag frames what it surrounds instead of selecting (see <see cref="BeginZoomWindow"/>).</summary>
    public bool IsZoomWindowPending=>zoomWindow;
    /// <summary>The window was dragged: the camera that fills the view with it. The gesture is over.</summary>
    public event EventHandler<CadCamera>? ZoomWindowCompleted;

    /// <summary>
    /// Arms the zoom window: the next left drag draws a rectangle and, released, reports the camera that fills the view with
    /// it. A click without a drag keeps it armed; navigation and the view cube work meanwhile. <see cref="CancelZoomWindow"/> ends it.
    /// </summary>
    public void BeginZoomWindow()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(pressedButtons!=0)CancelInput();
        zoomWindow=true;zoomWindowDrag=false;
    }

    /// <summary>Ends an armed zoom window without zooming. True when one was armed.</summary>
    public bool CancelZoomWindow()
    {
        bool armed=zoomWindow;
        zoomWindow=false;
        if(zoomWindowDrag){zoomWindowDrag=false;if(!disposed&&ClearSelectionRectangle())viewer.Redraw();}
        return armed;
    }

    // Shown in the colour of neither selection rectangle, so the drag reads as a zoom.
    private void UpdateZoomRectangle(int x,int y)
    {
        if(Math.Abs(x-pressX)<=2||Math.Abs(y-pressY)<=2){if(ClearSelectionRectangle())viewer.Redraw();return;}
        ShowScreenRectangle(x,y,ViewerColor.FromSrgb(1,0.78,0.2));
    }

    /// <summary>The camera that fills the view with the screen rectangle between two pixels, keeping the direction of view.</summary>
    public CadCamera CaptureWindowTarget(int x0,int y0,int x1,int y1)
    {
        var camera=CaptureCamera();var (width,height)=viewer.ViewSize;
        double w=Math.Abs(x1-x0),h=Math.Abs(y1-y0);
        if(w<1||h<1||width<1||height<1)return camera;
        var center=PointOnTargetPlane(camera,(x0+x1)/2,(y0+y1)/2);
        return CadCameraMoves.Frame(camera,center,Math.Min(width/w,height/h));
    }

    /// <summary>The camera zoomed about the view's centre; a factor above 1 comes closer.</summary>
    public CadCamera CaptureZoomTarget(double factor)=>CadCameraMoves.Zoom(CaptureCamera(),factor);

    /// <summary>The camera turned about its target by a step: about the vertical, then about the view's horizontal (degrees).</summary>
    public CadCamera CaptureOrbitTarget(double yawDegrees,double pitchDegrees)=>CadCameraMoves.Orbit(CaptureCamera(),yawDegrees,pitchDegrees);
}
