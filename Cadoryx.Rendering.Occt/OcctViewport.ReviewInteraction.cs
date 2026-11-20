using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.Db.History;

namespace Cadoryx.Rendering.Occt;

public sealed partial class OcctViewport
{
    private SectionView currentSection=new();
    private bool reviewSectionInteraction,reviewMeasurementInteraction;
    private SectionDragProjection? sectionDrag;
    public event EventHandler<double>? SectionOffsetRequested;
    private bool highlightWhileHover=true;
    private CadSelectionLevel reviewSelectionLevel;
    public bool HighlightWhileHover=>highlightWhileHover;
    public CadSelectionLevel SelectionLevel=>reviewSelectionLevel;
    public event EventHandler<(CadSelectionLevel Level,int Count)>? GeometrySelectionChanged;
    public void SetHighlightWhileHover(bool enabled)
    {
        highlightWhileHover=enabled;if(!enabled){viewer.MoveTo(-1,-1);viewer.Redraw();}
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
        {CadSelectionLevel.Face=>global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,CadSelectionLevel.Edge=>global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,_=>null};
    private void ApplySelectionKinds()
    {
        viewer.SetPixelTolerance(EffectiveSelectionKind==global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE?8:2);
        foreach(var entry in entries.Values)entry.Presentation.SetSelectionKind(EffectiveSelectionKind);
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
    private bool TryStartReviewSection(int x,int y)
    {
        if(!currentSection.Enabled||sectionGripPoint is not {} center)return false;
        var grip=WorldToScreen(center);
        if(Math.Pow(x-grip.X,2)+Math.Pow(y-grip.Y,2)>14*14)return false;
        var normal=currentSection.Axis switch
        {SectionAxis.X=>new Vector3d(1,0,0),SectionAxis.Y=>new(0,1,0),_=>Vector3d.UnitZ};
        var origin=WorldToScreen(center);var tip=WorldToScreen(center+normal*10);
        double dx=(tip.X-origin.X)/10.0,dy=(tip.Y-origin.Y)/10.0;
        if(dx*dx+dy*dy<.04)
        {
            // A plane viewed head-on has no projected normal. Vertical dragging uses
            // the camera's world scale instead of an unstable division by zero.
            var up=WorldToScreen(center+CaptureCamera().Up.Normalized()*10);
            dx=0;dy=-Math.Max(.01,Math.Sqrt(Math.Pow(up.X-origin.X,2)+Math.Pow(up.Y-origin.Y,2))/10);
        }
        sectionDrag=new(x,y,currentSection.OffsetMm,dx,dy);return true;
    }
    private void MoveReviewSection(int x,int y)
    {
        if(sectionDrag is {} drag)SectionOffsetRequested?.Invoke(this,drag.OffsetAt(x,y));
    }
}
