using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// A move or a turn of the gizmo's target steered from the keyboard (2026-12-04, as Blender's G and R): the body or instance the
/// move gizmo stands on goes along one of the gizmo's axes by an amount in mm, or turns about it by an angle in degrees, shown
/// as the gizmo's own drag is and finished through the same event, so the document takes it exactly as it takes a drag.
/// </summary>
public sealed partial class OcctViewport
{
    private bool keyedTransform;
    private int keyedAxis=-1;
    private double keyedValue;
    private GizmoRay keyedFollowRay;
    private double keyedFollowBase;
    // The buttons pressed while a keyed transform was in progress; their releases belong to it, also after it has ended.
    private int keyedButtons;
    // A keyed move that stays in a plane (2026-12-04, Blender's Shift+axis and its free move): the plane's normal, the move shown
    // and the move the mouse's part is added to.
    private bool keyedPlane;
    private Vector3d keyedPlaneNormal,keyedPlaneDelta,keyedPlaneBase;

    /// <summary>A keyed move or turn is in progress.</summary>
    public bool IsKeyedTransform=>keyedTransform&&dragOccurrence is not null;
    /// <summary>The axis of the keyed transform in progress (0 X, 1 Y, 2 Z of the gizmo), or -1.</summary>
    public int KeyedTransformAxis=>IsKeyedTransform?keyedAxis:-1;
    /// <summary>The amount the keyed transform in progress shows: mm along the axis or degrees about it.</summary>
    public double KeyedTransformValue=>IsKeyedTransform?keyedValue:0;
    /// <summary>The keyed move in progress stays in a plane: across <see cref="KeyedTransformAxis"/>, or facing the eye when that is -1.</summary>
    public bool IsKeyedPlane=>IsKeyedTransform&&keyedPlane;
    /// <summary>The move a keyed plane move shows, in mm of the model's space.</summary>
    public Vector3d KeyedPlaneDelta=>IsKeyedPlane?keyedPlaneDelta:default;
    /// <summary>The gizmo's axes as they were when the keyed transform in progress began.</summary>
    public (Vector3d X,Vector3d Y,Vector3d Z)? KeyedTransformAxes=>IsKeyedTransform?(dragGizmoFrame.X,dragGizmoFrame.Y,dragGizmoFrame.Z):null;
    /// <summary>The move gizmo stands on something that can be moved now: no drag, no tool and no button is in the way, and no relation holds it (2026-12-09: a held part is dragged along what its relations leave free).</summary>
    public bool CanKeyTransform=>!disposed&&transformGizmo is not null&&handleOccurrence is not null&&occurrenceLimits is null&&!HandlesPaused&&dragOccurrence is null&&
        draggingSolidHandle is null&&pressedButtons==0&&!constructing&&!zoomWindow&&markupTool is null&&!reviewMeasurementInteraction;
    /// <summary>
    /// While a keyed transform has an axis, the mouse moved to this amount along it (mm) or about it (degrees), with these modifier
    /// keys held (1 Shift, 2 Ctrl, 4 Alt; Ctrl asks for steps, as in Blender). The owner decides
    /// whether it is the amount in force (it is not once an amount is typed) and sets it.
    /// </summary>
    public event EventHandler<(double Amount,int Modifiers)>? KeyedTransformFollowed;
    /// <summary>While a keyed move stays in a plane, the mouse moved to this place in it (the move from the start, mm), with these modifier keys held.</summary>
    public event EventHandler<(Vector3d Delta,int Modifiers)>? KeyedPlaneFollowed;
    /// <summary>The left button was pressed during a keyed transform: the owner confirms it.</summary>
    public event EventHandler? KeyedTransformClicked;
    /// <summary>A keyed transform ended, confirmed or not, by its owner or by something else (a new scene, a lost mouse).</summary>
    public event EventHandler? KeyedTransformEnded;

    /// <summary>Starts a keyed move (<see cref="ViewerManipulatorMode.Translation"/>) or turn (<see cref="ViewerManipulatorMode.Rotation"/>). False when nothing can be moved now.</summary>
    public bool BeginKeyedTransform(ViewerManipulatorMode mode)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(mode is not (ViewerManipulatorMode.Translation or ViewerManipulatorMode.Rotation))throw new ArgumentOutOfRangeException(nameof(mode));
        if(!CanKeyTransform||transformGizmo is not {} gizmo||handleOccurrence is not {} path)return false;
        dragOccurrence=path;dragManipulatorMode=mode;dragGizmoPart=null;
        try
        {
            CaptureOccurrenceStartTransforms(path);
            dragGizmoCenter=new(gizmo.Center.X,gizmo.Center.Y,gizmo.Center.Z);dragGizmoFrame=gizmo.Frame;occurrenceWorldMatrix=null;
            keyedTransform=true;keyedAxis=-1;keyedValue=0;keyedPlane=false;keyedPlaneDelta=keyedPlaneBase=default;
            return true;
        }
        catch{AbandonOccurrenceDrag();throw;}
    }

    /// <summary>
    /// Shows the keyed transform at an amount along (mm) or about (degrees, counter-clockwise seen against the axis) one of the
    /// gizmo's axes. Choosing another axis starts the mouse's amount there from the amount given.
    /// </summary>
    public void SetKeyedTransform(int axis,double value)
    {
        if(!IsKeyedTransform||transformGizmo is not {} gizmo)return;
        if(axis is <0 or >2)throw new ArgumentOutOfRangeException(nameof(axis));
        if(!double.IsFinite(value)||Math.Abs(value)>KeyedTransformInput.Limit)throw new ArgumentOutOfRangeException(nameof(value));
        bool turn=dragManipulatorMode==ViewerManipulatorMode.Rotation;
        if(keyedPlane||axis!=keyedAxis)
        {
            keyedPlane=false;keyedPlaneDelta=default;
            keyedAxis=axis;dragGizmoPart=new(dragManipulatorMode,axis);gizmo.SetHovered(dragGizmoPart);
            var ray=viewer.GetPickRay(lastX,lastY);
            keyedFollowRay=new(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));keyedFollowBase=value;
        }
        keyedValue=value;
        var direction=dragGizmoFrame.Axis(axis);
        var matrix=turn?TransformGizmoMath.RotationMatrix(dragGizmoCenter,direction,value*Math.PI/180):TransformGizmoMath.TranslationMatrix(direction*value);
        using var world=ToTrsf(matrix);
        foreach(var (presentation,original) in occurrenceStartTransforms)
        {
            using var moved=world.Multiplied(original);
            presentation.SetTransform(moved);
        }
        // As in a drag: a move carries the gizmo along, a turn turns it in place.
        var carried=turn?dragGizmoCenter:dragGizmoCenter+direction*value;
        gizmo.SetCenter(new(carried.X,carried.Y,carried.Z));
        gizmo.SetFrame(turn?dragGizmoFrame.Rotated(matrix):dragGizmoFrame);
        occurrenceWorldMatrix=value==0?null:matrix;
        viewer.Redraw();
    }

    /// <summary>
    /// Shows the keyed move at a place in the plane across one of the gizmo's axes (0 X, 1 Y, 2 Z), or, with -1, in the plane
    /// that faces the eye where the mouse stands when it is chosen. What of <paramref name="delta"/> leaves the plane is dropped.
    /// Choosing another plane starts the mouse's part there from the move given.
    /// </summary>
    public void SetKeyedPlane(int across,Vector3d delta)
    {
        if(!IsKeyedTransform||transformGizmo is not {} gizmo)return;
        if(dragManipulatorMode!=ViewerManipulatorMode.Translation)throw new InvalidOperationException("Only a move stays in a plane.");
        if(across is < -1 or >2)throw new ArgumentOutOfRangeException(nameof(across));
        if(!double.IsFinite(delta.X+delta.Y+delta.Z)||delta.Length>KeyedTransformInput.Limit)throw new ArgumentOutOfRangeException(nameof(delta));
        if(!keyedPlane||across!=keyedAxis)
        {
            // The gizmo has no part for a plane: none is lit, and the drag state only says that a move is under way.
            keyedPlane=true;keyedAxis=across;keyedValue=0;dragGizmoPart=new(ViewerManipulatorMode.TranslationPlane,across);gizmo.SetHovered(null);
            var ray=viewer.GetPickRay(lastX,lastY);
            keyedFollowRay=new(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
            keyedPlaneNormal=(across<0?keyedFollowRay.Direction:dragGizmoFrame.Axis(across)).Normalized();
            keyedPlaneBase=delta-keyedPlaneNormal*keyedPlaneNormal.Dot(delta);
        }
        delta-=keyedPlaneNormal*keyedPlaneNormal.Dot(delta);
        keyedPlaneDelta=delta;
        var matrix=TransformGizmoMath.TranslationMatrix(delta);
        using var world=ToTrsf(matrix);
        foreach(var (presentation,original) in occurrenceStartTransforms)
        {
            using var moved=world.Multiplied(original);
            presentation.SetTransform(moved);
        }
        var carried=dragGizmoCenter+delta;
        gizmo.SetCenter(new(carried.X,carried.Y,carried.Z));gizmo.SetFrame(dragGizmoFrame);
        occurrenceWorldMatrix=delta.Length<=1e-12?null:matrix;
        viewer.Redraw();
    }

    /// <summary>
    /// Ends the keyed transform. Confirmed with an amount that is not zero it is reported as a finished drag of the gizmo
    /// (<see cref="OccurrenceGizmoFinished"/>); otherwise the target goes back to where it was.
    /// </summary>
    public void FinishKeyedTransform(bool commit)
    {
        if(!IsKeyedTransform){keyedTransform=false;return;}
        FinishOccurrenceHandle(commit&&occurrenceWorldMatrix is not null);
    }

    // Called when the gizmo's drag state is cleared for any reason, so that a keyed transform never outlives it.
    private void EndKeyedTransform()
    {
        if(!keyedTransform)return;
        keyedTransform=false;keyedAxis=-1;keyedValue=0;keyedPlane=false;keyedPlaneDelta=keyedPlaneBase=default;
        if(!disposed)transformGizmo?.SetHovered(null);
        KeyedTransformEnded?.Invoke(this,EventArgs.Empty);
    }

    // The camera moved under the mouse (the wheel zooms during a keyed transform): the mouse's amount goes on from the amount
    // shown, measured from where the mouse is in the new view, so that the next mouse move does not jump.
    private void RebaseKeyedFollow()
    {
        if(!IsKeyedTransform||keyedAxis<0&&!keyedPlane)return;
        var ray=viewer.GetPickRay(lastX,lastY);
        keyedFollowRay=new(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
        keyedFollowBase=keyedValue;keyedPlaneBase=keyedPlaneDelta;
    }

    // The mouse along the chosen axis: the amount it stands at, measured from where it was when the axis was chosen.
    private void FollowKeyedTransform(int x,int y,int modifiers)
    {
        if(!IsKeyedTransform||keyedAxis<0&&!keyedPlane)return;
        var ray=viewer.GetPickRay(x,y);
        var current=new GizmoRay(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
        if(keyedPlane)
        {
            // In the plane through the gizmo's centre: where the mouse's ray meets it now, from where it met it when the plane was chosen.
            var place=keyedPlaneBase+TransformGizmoMath.PlaneTranslation(dragGizmoCenter,keyedPlaneNormal,keyedFollowRay,current);
            if(double.IsFinite(place.X+place.Y+place.Z)&&place.Length<=KeyedTransformInput.Limit)KeyedPlaneFollowed?.Invoke(this,(place,modifiers));
            return;
        }
        var direction=dragGizmoFrame.Axis(keyedAxis);
        double amount=dragManipulatorMode==ViewerManipulatorMode.Rotation
            ?TransformGizmoMath.RotationAngle(dragGizmoCenter,direction,keyedFollowRay,current)*180/Math.PI
            :TransformGizmoMath.AxisTranslation(dragGizmoCenter,direction,keyedFollowRay,current).Dot(direction);
        if(double.IsFinite(amount))KeyedTransformFollowed?.Invoke(this,(Math.Clamp(keyedFollowBase+amount,-KeyedTransformInput.Limit,KeyedTransformInput.Limit),modifiers));
    }
}
