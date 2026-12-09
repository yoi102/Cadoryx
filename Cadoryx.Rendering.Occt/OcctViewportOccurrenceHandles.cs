using Cadoryx.Db;
using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

/// <summary>Move shows the combined move/rotate gizmo; Scale shows the OCCT scaling manipulator (primitives only).</summary>
public enum OccurrenceGizmoMode { Move,Scale }

/// <summary>
/// How the gizmo drags an instance held by assembly relations (2026-12-09, A4: it had no gizmo). <see cref="Allows"/> says whether a
/// slide along a world axis (no point) or a turn about the axis through a point is left free, and only those handles are shown (the
/// ball too when an arrow is); <see cref="Drag"/> takes the world motion asked of the instance since the press and answers the world
/// motion of each instance of <see cref="Moved"/> (the dragged one and those its relations carry), which the view shows them at;
/// <see cref="Begin"/> is called at each press. Esc puts every one of them back.
/// </summary>
public sealed record OccurrenceDragLimits(IReadOnlyCollection<OccurrencePath> Moved,Func<Vector3d,Vector3d?,bool> Allows,Action Begin,
    Func<RigidTransform3d,IReadOnlyDictionary<OccurrencePath,RigidTransform3d>> Drag);

public sealed partial class OcctViewport
{
    private OccurrencePath? handleOccurrence,dragOccurrence;
    private ViewerManipulator? occurrenceManipulator;
    private ViewerTransformGizmo? transformGizmo;
    private ViewerPresentation? occurrenceGizmoPresentation;
    private ViewerManipulatorMode dragManipulatorMode;
    private TransformGizmoPart? dragGizmoPart;
    private GizmoRay dragStartRay;
    private Vector3d dragGizmoCenter;
    private GizmoFrame dragGizmoFrame=GizmoFrame.Identity;
    private readonly Dictionary<ViewerPresentation,global::OCCT.gp_Trsf> occurrenceStartTransforms=[];
    // Where the bodies of the last committed drag were before it, until the document has the move or the caller puts them back.
    private readonly Dictionary<(OccurrencePath,BodyId),(ViewerPresentation Presentation,global::OCCT.gp_Trsf Original)> draggedPoses=[];
    private double[]? occurrenceWorldMatrix;
    private BodyId? occurrenceFocusBody;
    private bool occurrenceAllowScale;
    private bool occurrenceBodyOnly;
    private Quaterniond? occurrenceOrientation;
    private OccurrenceDragLimits? occurrenceLimits;
    // The moved instance whose motion each presentation of a limited drag follows (the deepest one it lies in).
    private readonly Dictionary<ViewerPresentation,OccurrencePath> occurrenceStartPaths=[];
    /// <summary>The parts the move gizmo shows, or null without one (for tests and diagnostics).</summary>
    public TransformGizmoParts? OccurrenceGizmoParts=>transformGizmo?.Parts;
    public event EventHandler<(OccurrencePath Path,BodyId? FocusBody,ViewerManipulatorMode Mode,double[] WorldMatrix,bool Commit)>? OccurrenceGizmoFinished;
    public ViewerManipulatorState? OccurrenceGizmoState=>transformGizmo is {} gizmo?
        new(true,gizmo.Hovered?.Mode??ViewerManipulatorMode.None,gizmo.Hovered?.Axis??-1,dragGizmoPart is not null,true,true,
            ViewerManipulatorSkin.Shaded,TransformGizmoMath.ArrowLength*gizmo.Scale,0,
            new ViewerAxis2(gizmo.Center,new(gizmo.Frame.Z.X,gizmo.Frame.Z.Y,gizmo.Frame.Z.Z),new(gizmo.Frame.X.X,gizmo.Frame.X.Y,gizmo.Frame.X.Z))):
        occurrenceManipulator?.State;
    /// <summary>The move/rotate gizmo part under the screen point, or null (also null in scale mode).</summary>
    public TransformGizmoPart? HitTransformGizmo(int x,int y)=>HandleAt(x,y).Part;
    public bool CanScaleOccurrence=>handleOccurrence is not null&&occurrenceAllowScale;
    public OccurrenceGizmoMode GizmoMode {get;private set;}=OccurrenceGizmoMode.Move;
    public void SetOccurrenceGizmoMode(OccurrenceGizmoMode mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode));
        if(mode==OccurrenceGizmoMode.Scale&&handleOccurrence is not null&&!occurrenceAllowScale)
            throw new CadMessage("Ui.OccurrenceNoScaling","This occurrence does not support scaling.").On(new InvalidOperationException("This occurrence does not support scaling."));
        GizmoMode=mode;
        if(handleOccurrence is {} path)SetOccurrenceHandles(path,occurrenceFocusBody,occurrenceAllowScale,occurrenceBodyOnly,occurrenceOrientation,occurrenceLimits);
    }
    /// <summary>The gizmo mode a press at the point would start; None where a size ball takes the press (see <see cref="HandleAt"/>).</summary>
    public ViewerManipulatorMode HitOccurrenceGizmo(int x,int y)
    {
        if(transformGizmo is not null)return HandleAt(x,y).Part?.Mode??ViewerManipulatorMode.None;
        if(occurrenceManipulator is not {} manipulator||SolidHandleAt(x,y,true)>=0)return ViewerManipulatorMode.None;
        // The manipulator learns which of its parts is under the pointer when that part is lit.
        viewer.MoveTo(x,y,true);return manipulator.State.ActiveMode;
    }

    /// <summary>
    /// Brightens the handle a press at an idle pointer would grab, a gizmo part or a size ball (see
    /// <see cref="HandleAt"/>); returns true when the highlight changed.
    /// </summary>
    private bool UpdateHandleHover(int x,int y)
    {
        if(HandlesPaused||dragOccurrence is not null||draggingSolidHandle is not null)return false;
        var (ball,part)=HandleAt(x,y);
        bool changed=SetSolidHandleHover(ball);
        if(transformGizmo is {} gizmo&&gizmo.Hovered!=part){gizmo.SetHovered(part);changed=true;}
        return changed;
    }

    /// <summary>
    /// What a press at the point grabs. The size balls sit on the face centers, which lie on the gizmo's axes, so they
    /// often overlap an arrow: a ball wins where the ball itself is drawn, the gizmo wherever one of its parts is, and
    /// the ball's wider catch area comes last. A press therefore grabs what is visibly under the mouse.
    /// </summary>
    private (int Ball,TransformGizmoPart? Part) HandleAt(int x,int y)
    {
        int ball=SolidHandleAt(x,y,true);
        if(ball>=0)return (ball,null);
        if(transformGizmo?.Hit(x,y) is {} part)return (-1,part);
        return (SolidHandleAt(x,y,false),null);
    }

    /// <param name="orientation">The gizmo's axes in world coordinates; when null, the focus presentation's world rotation.
    /// A body moved on its own keeps its turn in its recipe, so the caller passes that orientation.</param>
    /// <param name="limits">The relations an instance is held by (2026-12-09): only its free handles are shown, and a drag moves it and the
    /// instances they carry within them.</param>
    /// <remarks>
    /// The old handles go and the new ones come in one frame (a frame without them made the gizmo blink on every refresh,
    /// and a commit refreshes it several times), and a move gizmo for the same target is kept and only placed and turned
    /// anew (2026-12-02).
    /// </remarks>
    public void SetOccurrenceHandles(OccurrencePath? path,BodyId? focusBody=null,bool allowScale=false,bool bodyOnly=false,Quaterniond? orientation=null,
        OccurrenceDragLimits? limits=null)
    {
        if(dragOccurrence is not null)FinishOccurrenceHandle(false);
        var kept=transformGizmo is not null&&GizmoMode==OccurrenceGizmoMode.Move&&path is not null&&path.Equals(handleOccurrence)&&
            focusBody==occurrenceFocusBody&&allowScale==occurrenceAllowScale&&bodyOnly==occurrenceBodyOnly&&transformGizmo.Scale==HandleScale?transformGizmo:null;
        bool had=transformGizmo is not null||occurrenceManipulator is not null;
        if(kept is not null)transformGizmo=null; // Not disposed with the rest; placed below or disposed if it has no target.
        try{ClearOccurrenceHandles(redraw:false);}
        catch{kept?.Dispose();throw;}
        occurrenceFocusBody=focusBody;occurrenceAllowScale=allowScale&&limits is null;occurrenceBodyOnly=bodyOnly;occurrenceOrientation=orientation;occurrenceLimits=limits;
        if(!occurrenceAllowScale&&GizmoMode==OccurrenceGizmoMode.Scale)GizmoMode=OccurrenceGizmoMode.Move;
        void Gone(){kept?.Dispose();if(had)viewer.Redraw();}
        if(path is null||constructing||assemblyDatumSelection is not null||selectionKind is not null){Gone();return;}
        var selected=entries.Values.Where(e=>bodyOnly?e.Item.Path.Equals(path)&&e.Item.BodyId==focusBody:
            OccurrenceDrag.Contains(path,e.Item.Path)).Select(e=>e.Item).ToArray();
        if(selected.Length==0){Gone();return;}
        var finite=selected.Where(i=>SceneEnvelope.PresentationBounds(i) is not null).ToArray();
        if(finite.Length==0){Gone();return;}
        var focus=finite.FirstOrDefault(i=>i.BodyId==focusBody)??
            finite.OrderByDescending(i=>{var b=SceneEnvelope.PresentationBounds(i)!.Value;return (b.Max-b.Min).Length;}).First();
        var bounds=SceneEnvelope.Measure([focus])!.Value;
        var center=(bounds.Min+bounds.Max)/2;
        try
        {
            occurrenceGizmoPresentation=entries[(focus.Path,focus.BodyId)].Presentation;
            // The gizmo takes the orientation of the occurrence it moves, so it stays on the part's own axes.
            var frame=GizmoFrame.From(orientation??focus.WorldTransform.Rotation);
            var parts=limits is null?TransformGizmoParts.All:FreeParts(limits,frame,center);
            if(kept is not null&&kept.Parts!=parts){kept.Dispose();kept=null;}
            if(kept is not null)
            {
                transformGizmo=kept;kept=null;
                transformGizmo.SetCenter(new(center.X,center.Y,center.Z));transformGizmo.SetFrame(frame);transformGizmo.SetHovered(null);
            }
            else if(GizmoMode==OccurrenceGizmoMode.Move)
            {transformGizmo=new ViewerTransformGizmo(viewer,new(center.X,center.Y,center.Z),frame,HandleScale,parts);TransformGizmosBuilt++;}
            else
            {
                occurrenceManipulator=occurrenceGizmoPresentation.CreateManipulator(new()
                {
                    AdjustPosition=false,AdjustSize=false,ActivationOnDetection=true,
                    ZoomPersistence=true,Skin=ViewerManipulatorSkin.Shaded,
                    EnabledModes=ViewerManipulatorModes.Scaling,
                    Size=70*HandleScale,Gap=8*HandleScale,
                    Position=new ViewerAxis2(new(center.X,center.Y,center.Z),new(0,0,1),new(1,0,0))
                });
                // EnabledModes controls selection only. OCCT still draws all parts until
                // each hidden mode is explicitly switched off on every axis.
                foreach(var axis in Enum.GetValues<ViewerManipulatorAxis>())
                    foreach(var part in new[]{ViewerManipulatorMode.Translation,ViewerManipulatorMode.Rotation,
                        ViewerManipulatorMode.Scaling,ViewerManipulatorMode.TranslationPlane})
                        occurrenceManipulator.SetPart(axis,part,part==ViewerManipulatorMode.Scaling);
            }
            handleOccurrence=path;viewer.Redraw();
        }
        catch{kept?.Dispose();ClearOccurrenceHandles();throw;}
    }

    /// <summary>The handles of the motions the relations leave free: an arrow, a slide along its axis; an arc, a turn about its axis through the gizmo's center; the ball with any arrow (the ball alone when none is free, a drag of it taken along what is).</summary>
    private static TransformGizmoParts FreeParts(OccurrenceDragLimits limits,GizmoFrame frame,Vector3d center)
    {
        var parts=TransformGizmoParts.None;
        for(int axis=0;axis<3;axis++)
        {
            if(limits.Allows(frame.Axis(axis),null))parts|=TransformGizmoMath.Arrow(axis);
            if(limits.Allows(frame.Axis(axis),center))parts|=TransformGizmoMath.Arc(axis);
        }
        return (parts&TransformGizmoParts.Arrows)!=0||parts==TransformGizmoParts.None?parts|TransformGizmoParts.Center:parts;
    }

    private void ClearOccurrenceHandles(bool redraw=true)
    {
        bool hadHandles=occurrenceManipulator is not null||transformGizmo is not null;
        Exception? failure=null;
        foreach(var original in occurrenceStartTransforms.Values)DisposeOwnedResource(original,ref failure);
        occurrenceStartTransforms.Clear();occurrenceStartPaths.Clear();occurrenceWorldMatrix=null;dragManipulatorMode=ViewerManipulatorMode.None;dragGizmoPart=null;
        DisposeOwnedResource(occurrenceManipulator,ref failure);occurrenceManipulator=null;
        DisposeOwnedResource(transformGizmo,ref failure);transformGizmo=null;occurrenceGizmoPresentation=null;
        handleOccurrence=null;occurrenceFocusBody=null;occurrenceOrientation=null;occurrenceLimits=null;
        if(redraw&&hadHandles&&!disposed){HandleClearRedraws++;RunCleanup(viewer.Redraw,ref failure);}
        ThrowCleanupFailure(failure);
    }

    private void CaptureOccurrenceStartTransforms(OccurrencePath path)
    {
        occurrenceStartPaths.Clear();
        // A held instance's drag moves the instances its relations carry too, each presentation with the deepest of them it lies in.
        if(occurrenceLimits is {} limits&&GizmoMode==OccurrenceGizmoMode.Move&&!occurrenceBodyOnly)
        {
            foreach(var entry in entries.Values)
                if(limits.Moved.Where(m=>OccurrenceDrag.Contains(m,entry.Item.Path)).MaxBy(m=>m.Slots.Length) is {} owner)
                {occurrenceStartTransforms.Add(entry.Presentation,entry.Presentation.GetTransform());occurrenceStartPaths.Add(entry.Presentation,owner);}
            return;
        }
        foreach(var entry in entries.Values.Where(e=>OccurrenceDrag.Contains(path,e.Item.Path)&&
            (!occurrenceBodyOnly||e.Item.Path.Equals(path)&&e.Item.BodyId==occurrenceFocusBody)&&
            (GizmoMode!=OccurrenceGizmoMode.Scale||ReferenceEquals(e.Presentation,occurrenceGizmoPresentation))))
            occurrenceStartTransforms.Add(entry.Presentation,entry.Presentation.GetTransform());
    }

    private bool TryStartOccurrenceHandle(int x,int y)
    {
        if(HandlesPaused||handleOccurrence is not {} path)return false;
        if(transformGizmo is {} transform)
        {
            if(transform.Hit(x,y) is not {} part)return false;
            dragOccurrence=path;dragManipulatorMode=part.Mode;dragGizmoPart=part;
            try
            {
                CaptureOccurrenceStartTransforms(path);
                occurrenceLimits?.Begin();
                var ray=viewer.GetPickRay(x,y);
                dragStartRay=new(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
                dragGizmoCenter=new(transform.Center.X,transform.Center.Y,transform.Center.Z);
                dragGizmoFrame=transform.Frame;
                transform.SetHovered(part);
                occurrenceWorldMatrix=null;
                return true;
            }
            catch{AbandonOccurrenceDrag();throw;}
        }
        if(occurrenceManipulator is {} gizmo)
        {
            var mode=HitOccurrenceGizmo(x,y);
            if(mode!=ViewerManipulatorMode.None)
            {
                dragOccurrence=path;dragManipulatorMode=mode;
                try
                {
                    CaptureOccurrenceStartTransforms(path);
                    gizmo.Start(x,y);
                    occurrenceWorldMatrix=null;
                    return true;
                }
                catch{AbandonOccurrenceDrag();throw;}
            }
        }
        return false;
    }

    private void AbandonOccurrenceDrag()
    {
        foreach(var original in occurrenceStartTransforms.Values)original?.Dispose();
        occurrenceStartTransforms.Clear();occurrenceStartPaths.Clear();dragOccurrence=null;dragManipulatorMode=ViewerManipulatorMode.None;dragGizmoPart=null;
    }

    private void MoveOccurrenceHandle(int x,int y)
    {
        if(dragOccurrence is null)return;
        if(dragGizmoPart is {} part&&transformGizmo is {} transform)
        {
            var ray=viewer.GetPickRay(x,y);
            var current=new GizmoRay(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
            var matrix=TransformGizmoMath.DragMatrix(part,dragGizmoCenter,current.Direction,dragStartRay,current,dragGizmoFrame);
            if(occurrenceLimits is {} limits&&occurrenceStartPaths.Count>0){MoveHeldOccurrences(limits,transform,matrix);return;}
            using var world=ToTrsf(matrix);
            foreach(var (presentation,original) in occurrenceStartTransforms)
            {
                using var moved=world.Multiplied(original);
                presentation.SetTransform(moved);
            }
            // Rotation keeps the gizmo where it is and turns it with the occurrence; translations carry it along.
            var carried=part.Mode==ViewerManipulatorMode.Rotation?dragGizmoCenter:dragGizmoCenter+new Vector3d(matrix[3],matrix[7],matrix[11]);
            transform.SetCenter(new(carried.X,carried.Y,carried.Z));
            if(part.Mode==ViewerManipulatorMode.Rotation)transform.SetFrame(dragGizmoFrame.Rotated(matrix));
            occurrenceWorldMatrix=matrix;
            viewer.Redraw();return;
        }
        if(dragManipulatorMode!=ViewerManipulatorMode.None&&occurrenceManipulator is {} gizmo)
        {
            using var local=gizmo.Transform(x,y);
            var focus=occurrenceStartTransforms[occurrenceGizmoPresentation!];
            using var inverse=focus.Inverted();
            using var composed=focus.Multiplied(local);
            using var world=composed.Multiplied(inverse);
            gizmo.Preview(local);
            foreach(var (presentation,original) in occurrenceStartTransforms)
            {
                if(ReferenceEquals(presentation,occurrenceGizmoPresentation))continue;
                using var moved=world.Multiplied(original);
                presentation.SetTransform(moved);
            }
            occurrenceWorldMatrix=[world.Value(1,1),world.Value(1,2),world.Value(1,3),world.Value(1,4),
                world.Value(2,1),world.Value(2,2),world.Value(2,3),world.Value(2,4),
                world.Value(3,1),world.Value(3,2),world.Value(3,3),world.Value(3,4)];
            viewer.Redraw();return;
        }
    }

    /// <summary>
    /// A held instance's drag (2026-12-09): the motion the gizmo asks is taken as far as the relations let it, every instance they carry
    /// shown where it goes, and the gizmo carried by the dragged instance's own motion.
    /// </summary>
    private void MoveHeldOccurrences(OccurrenceDragLimits limits,ViewerTransformGizmo transform,double[] asked)
    {
        var moved=limits.Drag(OccurrenceGizmoMath.Decompose(asked).Rigid);
        foreach(var (presentation,original) in occurrenceStartTransforms)
        {
            if(!occurrenceStartPaths.TryGetValue(presentation,out var owner)||!moved.TryGetValue(owner,out var delta)){presentation.SetTransform(original);continue;}
            using var world=ToTrsf(OccurrenceGizmoMath.Matrix(delta));using var placed=world.Multiplied(original);
            presentation.SetTransform(placed);
        }
        var own=dragOccurrence is {} path&&moved.TryGetValue(path,out var mine)?mine:RigidTransform3d.Identity;
        var matrix=OccurrenceGizmoMath.Matrix(own);var carried=own.Apply(dragGizmoCenter);
        transform.SetCenter(new(carried.X,carried.Y,carried.Z));transform.SetFrame(dragGizmoFrame.Rotated(matrix));
        occurrenceWorldMatrix=matrix;
        viewer.Redraw();
    }

    private static global::OCCT.gp_Trsf ToTrsf(double[] m)
    {
        var trsf=new global::OCCT.gp_Trsf();
        try{trsf.SetValues(m[0],m[1],m[2],m[3],m[4],m[5],m[6],m[7],m[8],m[9],m[10],m[11]);return trsf;}
        catch{trsf.Dispose();throw;}
    }

    private void FinishOccurrenceHandle(bool commit)
    {
        if(dragOccurrence is not {} path)return;
        // A keyed transform that has no axis yet moved nothing and has no gizmo part to end by.
        if(keyedTransform&&dragGizmoPart is null)
        {
            AbandonOccurrenceDrag();EndKeyedTransform();
            if(!disposed)viewer.Redraw();
            return;
        }
        var mode=dragManipulatorMode;
        var matrix=occurrenceWorldMatrix;
        if(dragGizmoPart is not null&&transformGizmo is {} transform)
        {
            if(!commit||matrix is null)
            {
                transform.SetCenter(new(dragGizmoCenter.X,dragGizmoCenter.Y,dragGizmoCenter.Z));
                transform.SetFrame(dragGizmoFrame);
            }
        }
        else if(dragManipulatorMode!=ViewerManipulatorMode.None&&occurrenceManipulator is {} gizmo)
            gizmo.Stop(commit&&matrix is not null);
        else return;
        if(!commit||matrix is null)
        {
            foreach(var (presentation,original) in occurrenceStartTransforms)
                presentation.SetTransform(original);
            viewer.Redraw();
        }
        else
        {
            // The bodies stay where the drag left them while the document takes the move. A new scene replaces the ones it
            // moved; the ones it did not move (the move was refused, failed, or the grid rounded it away) still have their
            // old scene items, so the scene alone kept them at the dragged pose (2026-12-02). RestoreDraggedPoses puts them back.
            foreach(var (key,entry) in entries)
                if(occurrenceStartTransforms.Remove(entry.Presentation,out var original))
                {
                    if(draggedPoses.ContainsKey(key))original.Dispose(); // An earlier drag not yet settled has the older pose.
                    else draggedPoses.Add(key,(entry.Presentation,original));
                }
        }
        foreach(var original in occurrenceStartTransforms.Values)original?.Dispose();
        occurrenceStartTransforms.Clear();occurrenceStartPaths.Clear();dragOccurrence=null;dragManipulatorMode=ViewerManipulatorMode.None;dragGizmoPart=null;
        occurrenceWorldMatrix=null;
        // A keyed transform is over before its result is reported, so its owner is free when the document takes the move.
        EndKeyedTransform();
        if(matrix is not null)OccurrenceGizmoFinished?.Invoke(this,(path,occurrenceFocusBody,mode,matrix,commit));
    }

    /// <summary>
    /// Puts the bodies a committed drag moved, and that are still shown by the same presentations, back where they were
    /// before the drag; the caller calls it once the document has answered the move, and <see cref="SetScene"/> before it
    /// keeps a scene's unchanged items. Returns true when a body went back; the caller redraws.
    /// </summary>
    public bool RestoreDraggedPoses()
    {
        if(draggedPoses.Count==0)return false;
        bool restored=false;Exception? failure=null;
        foreach(var (key,(presentation,original)) in draggedPoses)
        {
            if(!disposed&&entries.TryGetValue(key,out var entry)&&ReferenceEquals(entry.Presentation,presentation))
            {RunCleanup(()=>presentation.SetTransform(original),ref failure);restored=true;}
            DisposeOwnedResource(original,ref failure);
        }
        draggedPoses.Clear();
        ThrowCleanupFailure(failure);
        return restored;
    }
    /// <summary>The 3×4 row-major placement the body is drawn with now, or null when it is not shown (for tests and diagnostics).</summary>
    public double[]? DisplayedPlacement(OccurrencePath path,BodyId body)
    {
        if(!entries.TryGetValue((path,body),out var entry))return null;
        using var t=entry.Presentation.GetTransform();
        return [t.Value(1,1),t.Value(1,2),t.Value(1,3),t.Value(1,4),t.Value(2,1),t.Value(2,2),t.Value(2,3),t.Value(2,4),
            t.Value(3,1),t.Value(3,2),t.Value(3,3),t.Value(3,4)];
    }
}
