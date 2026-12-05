using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

// Walking through the model (2026-12-05, as Blender's walk navigation). While it lasts the mouse turns the line of sight
// about the eye, the wheel sets the speed, the left button keeps the view and the right one gives it up; nothing is selected
// and nothing else is dragged. The one who started it moves the camera by the keys that are held (see the pane).
public sealed partial class OcctViewport
{
    /// <summary>How far the line of sight turns for one pixel the mouse moves, in degrees.</summary>
    public const double WalkLookDegreesPerPixel=0.2;
    public const double MinWalkSpeedFactor=0.05,MaxWalkSpeedFactor=50;
    private bool walking;
    private int walkX,walkY;
    // Whether the mouse has been seen since the walk began: its first place is where the turning counts from, wherever it was before.
    private bool walkBased;
    // After the mouse was put back into the middle: how many more moves from where it was before may still arrive and are let go.
    private int walkPutBack;

    public bool IsWalking=>walking;
    /// <summary>The speed chosen with the wheel since the walk began: 1 at its start, a quarter more or less for each notch.</summary>
    public double WalkSpeedFactor {get;private set;}=1;
    /// <summary>A button was pressed during the walk: the left one keeps the view (true), the right one gives it up.</summary>
    public event EventHandler<bool>? WalkFinished;

    /// <summary>Begins the walk: any drag in progress and any armed zoom window, lasso or circle ends.</summary>
    public void BeginWalk()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(walking)return;
        CancelInput();CancelZoomWindow();CancelShapedSelection();
        walking=true;walkBased=false;walkPutBack=0;WalkSpeedFactor=1;
    }

    /// <summary>Ends the walk where the camera is. The one who began it puts the camera back if the walk is given up.</summary>
    public void EndWalk()=>walking=false;

    /// <summary>The mouse was put at a pixel (back into the middle of the view): its next movement counts from there.</summary>
    public void RebaseWalk(int x,int y){walkX=x;walkY=y;lastX=x;lastY=y;walkBased=true;walkPutBack=3;}

    /// <summary>Turns the line of sight about the eye: to the right and upwards, in degrees.</summary>
    public void WalkLook(double yawDegrees,double pitchDegrees)
    {
        if(yawDegrees==0&&pitchDegrees==0)return;
        RestoreCamera(CadCameraMoves.Look(CaptureCamera(),yawDegrees,pitchDegrees));
    }

    /// <summary>Moves the eye and what it looks at: along the line of sight, sideways and up, in millimetres.</summary>
    public void WalkBy(double forward,double right,double up)
    {
        if(forward==0&&right==0&&up==0)return;
        RestoreCamera(CadCameraMoves.Walk(CaptureCamera(),forward,right,up));
    }

    private void WalkPointerMoved(int x,int y)
    {
        if(!walkBased){walkX=x;walkY=y;walkBased=true;return;}
        if(walkPutBack>0)
        {
            // A move that was under way when the mouse was put back still tells the old place: it is not a turn back by half the view.
            bool arrived=Math.Abs(x-walkX)<=8&&Math.Abs(y-walkY)<=8;
            walkPutBack=arrived?0:walkPutBack-1;
            if(arrived||walkPutBack==0){walkX=x;walkY=y;}
            return;
        }
        int dx=x-walkX,dy=y-walkY;walkX=x;walkY=y;
        // The mouse to the right looks to the right; the mouse up (y falls) looks up.
        WalkLook(dx*WalkLookDegreesPerPixel,-dy*WalkLookDegreesPerPixel);
    }
}
