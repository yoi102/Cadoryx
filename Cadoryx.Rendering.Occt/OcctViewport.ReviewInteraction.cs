using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.Db.History;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private SectionView currentSection=new();
    private bool reviewSectionInteraction,reviewMeasurementInteraction;
    private sealed record SectionGizmoDrag(TransformGizmoPart Part,GizmoRay Start,SectionPlaneRequest Initial,Vector3d Center,GizmoFrame Frame);
    private SectionGizmoDrag? sectionDrag;
    /// <summary>The active plane as its gizmo is dragged; on a cancelled drag, the plane it started from.</summary>
    public event EventHandler<SectionPlaneRequest>? SectionPlaneRequested;
    /// <summary>A press on the sheet of another section plane, which should become the active one.</summary>
    public event EventHandler<SectionAxis>? SectionPlanePicked;
    private bool highlightWhileHover=true;
    private CadSelectionLevel reviewSelectionLevel;
    public bool HighlightWhileHover=>highlightWhileHover;
    public CadSelectionLevel SelectionLevel=>reviewSelectionLevel;
    public event EventHandler<(CadSelectionLevel Level,int Count)>? GeometrySelectionChanged;
    public void SetHighlightWhileHover(bool enabled)
    {
        // What is lit goes out while the viewer still draws the highlight; from then on it finds without drawing.
        if(!enabled){viewer.MoveTo(-1,-1,true);viewer.Redraw();}
        highlightWhileHover=enabled;viewer.HighlightsDetected=enabled;
    }
    private void SuppressHover(){if(!highlightWhileHover)viewer.MoveTo(-1,-1);}
    public void SetReviewSelectionLevel(CadSelectionLevel level)
    {
        if(!Enum.IsDefined(level))throw new ArgumentOutOfRangeException(nameof(level));
        if(reviewSelectionLevel==level)return;
        CancelInput();reviewSelectionLevel=level;viewer.ClearSelection();ApplySelectionKinds();viewer.Redraw();
    }
    private global::OCCT.TopAbs_ShapeEnum? EffectiveSelectionKind=>assemblyDatumSelection is {} datum?
        datum==TopologyKind.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE:
        selectionKind is {} kind?kind==TopologyKind.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE:
        reviewMeasurementInteraction?pointMeasurementMode==ViewportMeasurementMode.Body?null:global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:reviewSelectionLevel switch
        {CadSelectionLevel.Face=>global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,CadSelectionLevel.Edge=>global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,
         CadSelectionLevel.Vertex=>global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX,_=>null};
    // Measuring an edge or a face (2026-12-04) picks either: both kinds are selectable at once, unless a tool's own pick is on.
    private bool MeasuresGeometry=>reviewMeasurementInteraction&&pointMeasurementMode==ViewportMeasurementMode.Geometry&&
        assemblyDatumSelection is null&&selectionKind is null;
    private static readonly global::OCCT.TopAbs_ShapeEnum[] FaceAndEdge=[global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE];
    private static readonly global::OCCT.TopAbs_ShapeEnum[] FaceEdgeAndVertex=[global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX];
    /// <summary>What a click on a presentation picks now: the whole body, one kind of subshape, or an edge or a face.</summary>
    // A face pick for an editor that takes edges too (2026-12-09, A5: a hole's wall or its rim).
    private bool PicksFaceOrEdge=>MeasuresGeometry||assemblyDatumEdgesToo&&assemblyDatumSelection is not null;
    private void ApplySelectionKind(ViewerPresentation presentation)
    {
        if(PicksFaceOrEdge)presentation.SetSelectionKinds(assemblyDatumVerticesToo&&assemblyDatumSelection is not null?FaceEdgeAndVertex:FaceAndEdge);
        else presentation.SetSelectionKind(EffectiveSelectionKind);
    }
    private void ApplySelectionKinds()
    {
        viewer.SetPixelTolerance(PicksFaceOrEdge?6:EffectiveSelectionKind switch{global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE=>8,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX=>10,_=>2});
        foreach(var entry in entries.Values)ApplySelectionKind(entry.Presentation);
    }
    public void SetReviewInteraction(bool section,bool measurement)
    {
        if(reviewSectionInteraction==section&&reviewMeasurementInteraction==measurement)return;
        bool wasBinding=UsesMeasurementBinding;
        CancelInput();reviewSectionInteraction=section;reviewMeasurementInteraction=measurement;
        if(wasBinding!=UsesMeasurementBinding)RefreshExactPresentations();
        ApplySelectionKinds();
    }
    private ViewportMeasurementMode pointMeasurementMode;
    private bool UsesMeasurementBinding=>reviewMeasurementInteraction&&pointMeasurementMode!=ViewportMeasurementMode.Body;
    public event EventHandler<ViewportMeasurementPick>? MeasurementPointPicked;
    public event EventHandler<string>? MeasurementPointRejected;
    public void SetPointMeasurementMode(ViewportMeasurementMode mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode));
        if(pointMeasurementMode==mode)return;
        bool wasBinding=UsesMeasurementBinding;
        ResetMeasurementCapture();pointMeasurementMode=mode;
        if(wasBinding!=UsesMeasurementBinding)RefreshExactPresentations();
        ApplySelectionKinds();viewer.ClearSelection();
    }
    private GizmoRay SectionRay(int x,int y)
    {
        var ray=viewer.GetPickRay(x,y);
        return new(new(ray.Origin.X,ray.Origin.Y,ray.Origin.Z),new(ray.Direction.X,ray.Direction.Y,ray.Direction.Z));
    }
    /// <summary>
    /// A press on the active plane's gizmo starts moving or turning the plane; a press on another plane's sheet makes that plane active.
    /// A press on the active plane's own sheet goes on to the model, so bodies can still be picked through it.
    /// </summary>
    private bool TryStartReviewSection(int x,int y)
    {
        if(currentSection.Enabled&&sectionGizmo is {} gizmo&&gizmo.Hit(x,y) is {} part)
        {
            gizmo.SetHovered(part);viewer.Redraw();
            var center=new Vector3d(gizmo.Center.X,gizmo.Center.Y,gizmo.Center.Z);
            sectionDrag=new(part,SectionRay(x,y),new(currentSection.Axis,currentSection.UnitNormal,currentSection.OffsetMm),center,gizmo.Frame);
            return true;
        }
        if(PickSectionSheet(x,y) is {} axis&&axis!=currentSection.Axis){SectionPlanePicked?.Invoke(this,axis);return true;}
        return false;
    }
    /// <summary>The arrow and the ball move the plane along its normal; an arc turns it about that in-plane axis through the gizmo's center.</summary>
    private void MoveReviewSection(int x,int y)
    {
        if(sectionDrag is not {} drag)return;
        var ray=SectionRay(x,y);
        SectionPlaneRequest next;
        if(drag.Part.Mode==ViewerManipulatorMode.Rotation)
        {
            var axis=drag.Frame.Axis(drag.Part.Axis);
            var (normal,offset)=SectionPlaneGeometry.Turn(drag.Initial.Normal,drag.Center,axis,TransformGizmoMath.RotationAngle(drag.Center,axis,drag.Start,ray));
            next=drag.Initial with{Normal=normal,OffsetMm=offset};
        }
        else
        {
            var n=drag.Initial.Normal;
            next=drag.Initial with{OffsetMm=drag.Initial.OffsetMm+TransformGizmoMath.AxisTranslation(drag.Center,n,drag.Start,ray).Dot(n)};
        }
        SectionPlaneRequested?.Invoke(this,next);
    }
    private bool UpdateSectionGizmoHover(int x,int y)
    {
        if(sectionGizmo is not {} gizmo||sectionDrag is not null)return false;
        var part=gizmo.Hit(x,y);if(gizmo.Hovered==part)return false;
        gizmo.SetHovered(part);return true;
    }
}
