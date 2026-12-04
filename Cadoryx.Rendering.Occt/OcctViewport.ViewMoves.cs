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

    /// <summary>
    /// Which buttons and modifier keys orbit, pan and zoom (2026-12-04). The viewer's own input orbits with its right button and
    /// pans with its middle one; a drag is handed to it as the button of its gesture, and a zoom drag zooms here.
    /// </summary>
    public CadNavigationStyle NavigationStyle {get;set;}
    // The navigation drag in progress: the button that started it and what it does. Its gesture is the one of the press.
    private (int Button,CadNavigationGesture Gesture)? navigation;
    private int zoomDragY;
    /// <summary>What the navigation drag in progress does, or None.</summary>
    public CadNavigationGesture ActiveNavigation=>navigation?.Gesture??CadNavigationGesture.None;

    private void StartNavigation(int button,int x,int y,int modifiers)
    {
        // A second navigation button pressed while one drags does not change the drag.
        if(navigation is not null)return;
        var gesture=CadNavigation.Gesture(NavigationStyle,button,modifiers);
        navigation=(button,gesture);zoomDragY=y;
        if(gesture==CadNavigationGesture.Orbit)viewer.Input.PointerPressed(ViewerPointerButton.Right,x,y);
        else if(gesture==CadNavigationGesture.Pan)viewer.Input.PointerPressed(ViewerPointerButton.Middle,x,y);
    }

    // The buttons the viewer's own input sees for the buttons held, and whether a zoom drag moved the camera.
    private (ViewerPointerButtons Buttons,bool Zoomed) NavigationButtons(int held,int y)
    {
        var logical=(held&1)!=0?ViewerPointerButtons.Left:ViewerPointerButtons.None;
        if(navigation is not {} drag||(held&(1<<drag.Button))==0)return (logical,false);
        switch(drag.Gesture)
        {
            case CadNavigationGesture.Orbit:return (logical|ViewerPointerButtons.Right,false);
            case CadNavigationGesture.Pan:return (logical|ViewerPointerButtons.Middle,false);
            case CadNavigationGesture.Zoom:
                if(y==zoomDragY)return (logical,false);
                // About the point the drag started on, as the wheel zooms about the pointer.
                viewer.ZoomAt(pressX,pressY,CadNavigation.DragZoomFactor(y-zoomDragY));zoomDragY=y;
                return (logical,true);
            default:return (logical,false);
        }
    }

    private void EndNavigation(int button,int x,int y)
    {
        if(navigation is not {} drag||drag.Button!=button)return;
        navigation=null;
        if(drag.Gesture is CadNavigationGesture.Orbit or CadNavigationGesture.Pan)
            viewer.Input.PointerReleased(drag.Gesture==CadNavigationGesture.Orbit?ViewerPointerButton.Right:ViewerPointerButton.Middle,x,y);
    }

    /// <summary>
    /// The bodies under a pixel of the view, the nearest first: what "Select other" offers when bodies lie behind one another
    /// (2026-12-04, as SolidWorks' Select Other and FreeCAD's pick list).
    /// </summary>
    public IReadOnlyList<SceneItem> BodiesAt(int x,int y)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        var result=new List<SceneItem>();
        foreach(var presentation in viewer.DetectAllAt(x,y))
            foreach(var entry in entries.Values)
                if(ReferenceEquals(entry.Presentation,presentation)){result.Add(entry.Item);break;}
        SuppressHover();
        return result;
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
