using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang;
using Cadoryx.Sketching;
using Strings = Cadoryx.Lang.Strings.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Editor.Sketches;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Sketches;

namespace Cadoryx.ViewModels;

public interface ISketchEditorHost { Task ShowAsync(SketchEditorViewModel editor); }
public sealed record SketchEntityItem(SketchEntityId Id,string Label);
/// <summary>A row of the relation list; its label starts with a mark when the last solve has something to say about it.</summary>
public sealed partial class SketchConstraintItem(SketchConstraintId id,string text):ObservableObject
{
    public SketchConstraintId Id=>id;
    /// <summary>"!" proved conflict, "?" not solved together with others, "≈" redundant, "~" part of a redundancy, "" nothing.</summary>
    [ObservableProperty][NotifyPropertyChangedFor(nameof(Label))] private string mark="";
    public string Label=>Mark==""?text:Mark+" "+text;
}
public sealed record SketchOption(string Key,string Label);
/// <summary>A sketch tool as a button above the canvas: pressed while it is the editor's tool, and a press makes it the tool.</summary>
public sealed partial class SketchToolButton(SketchEditorViewModel editor,SketchOption option,string icon):ObservableObject
{
    public string Key=>option.Key;
    public string Label=>option.Label;
    /// <summary>A Material Design icon name.</summary>
    public string Icon=>icon;
    public bool IsSelected{get=>editor.Tool==option.Key;set{if(value&&editor.Tool!=option.Key)editor.Tool=option.Key;OnPropertyChanged();}}
    internal void Refresh()=>OnPropertyChanged(nameof(IsSelected));
}
public sealed record SketchOffsetJoinOption(SketchOffsetJoin Key,string Label);
public sealed record CircularContactOption(CircularContactBranch Key,string Label);
public sealed record SketchProjectionChoice(SketchId Sketch,SketchEntityId Entity,string Label);
public partial class SketchFeatureUpdateChoice(FeatureId id,string label):ObservableObject
{
    public FeatureId Id=>id;
    public string Label=>label;
    [ObservableProperty] private bool isSelected;
}

public partial class SketchEditorViewModel : ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly ISketchConstraintSolver solver;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private readonly string? newPartName;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private bool committing;
    private bool refreshingSelection;
    private bool loadingInputs;
    private bool pendingDimension;
    private bool pendingCoordinates;
    private bool pendingContactBranch;
    private bool disposed;
    private Task? disposal;
    public SketchDraft Draft {get;}
    public CadSketch Sketch=>Draft.Value;
    public ObservableCollection<SketchEntityItem> Entities {get;}=[];
    public ObservableCollection<SketchConstraintItem> Constraints {get;}=[];
    public ObservableCollection<SketchEntityId> SelectedEntities {get;}=[];
    public IReadOnlyList<SketchOption> Tools {get;}=new[]{"Select","Dimension","Point","Line","Rectangle","CenterRectangle","ThreePointRectangle","Polygon","Slot","Circle","ThreePointCircle","Ellipse","ArcSegment","CenterArc","TangentArc","BezierSegment","SplineRegion","TrimLine","ExtendLine","TrimCurve","ExtendCurve","OffsetCurve","OffsetLoop","OffsetRegions","Fillet","Chamfer","FilletCorners","ChamferCorners","Mirror","MoveEntities","RotateEntities","ScaleEntities","LinearPattern","CircularPattern","Split","Text","ProjectEdge"}.Select(k=>new SketchOption(k,ToolLabel(k))).ToArray();
    public IReadOnlyList<SketchProjectionChoice> ProjectionSources {get;}
    [ObservableProperty] private SketchProjectionChoice? selectedProjectionSource;
    [ObservableProperty] private double offsetDistance=2;
    [ObservableProperty] private SketchOffsetJoin offsetJoin=SketchOffsetJoin.Miter;
    public IReadOnlyList<SketchOffsetJoinOption> OffsetJoins {get;}=
        [new(SketchOffsetJoin.Miter,Strings.OffsetJoinMiter),new(SketchOffsetJoin.Round,Strings.OffsetJoinRound),new(SketchOffsetJoin.Bevel,Strings.OffsetJoinBevel)];
    partial void OnOffsetJoinChanged(SketchOffsetJoin value)=>Invalidate();
    partial void OnOffsetDistanceChanged(double value)=>Invalidate();
    [ObservableProperty] private double filletRadius=2;
    [ObservableProperty] private bool constrainFilletRadius=true;
    [ObservableProperty] private double chamferDistanceA=2;
    [ObservableProperty] private double chamferDistanceB=2;
    public IReadOnlyList<SketchFeatureUpdateChoice> FeatureProfileUpdates {get;}
    public string CornerSelectionSummary=>string.Format(Strings.CornerSelectionSummary,SelectedEntities.Count,Draft.CornerReplacements.Length,FeatureProfileUpdates.Count(f=>f.IsSelected));
    public string LineEditingHint=>Tool switch{"TrimLine"=>Strings.TrimLineHint,"ExtendLine"=>Strings.ExtendLineHint,
        "TrimCurve"=>Strings.TrimCurveHint,"ExtendCurve"=>Strings.ExtendCurveHint,"OffsetCurve"=>Strings.OffsetCurveHint,"OffsetLoop"=>Strings.OffsetLoopHint,"OffsetRegions"=>Strings.OffsetRegionsHint,
        "Fillet"=>Strings.FilletHint,"Chamfer"=>Strings.ChamferHint,"FilletCorners" or "ChamferCorners"=>Strings.BatchCornersHint,
        "ThreePointCircle"=>Strings.SketchThreePointCircleHint,"Ellipse"=>Strings.SketchEllipseToolHint,"MoveEntities"=>Strings.SketchMoveEntitiesHint,
        "RotateEntities"=>Strings.SketchRotateEntitiesHint,"ScaleEntities"=>Strings.SketchScaleEntitiesHint,
        "ProjectEdge"=>Strings.SketchProjectEdgeHint,_=>Strings.SketchHint};
    partial void OnToolChanged(string value){dimensionPicks.Clear();OnPropertyChanged(nameof(LineEditingHint));if(quickTools is not null)foreach(var button in quickTools)button.Refresh();}
    private static readonly (string Key,string Icon)[] QuickToolKeys=[("Select","CursorDefaultOutline"),("Dimension","RulerSquare"),("Point","CircleSmall"),("Line","VectorLine"),
        ("Rectangle","VectorRectangle"),("Circle","VectorCircle"),("ArcSegment","VectorCurve"),("TrimCurve","ContentCut"),("Fillet","VectorRadius"),("Mirror","FlipHorizontal"),("ProjectEdge","VectorPolyline")];
    private SketchToolButton[]? quickTools;
    /// <summary>The tools used most, as buttons above the canvas (2026-12-01: all 31 were only in a drop-down); the drop-down still has every tool.</summary>
    public IReadOnlyList<SketchToolButton> QuickTools=>quickTools??=QuickToolKeys.Select(t=>new SketchToolButton(this,Tools.Single(o=>o.Key==t.Key),t.Icon)).ToArray();
    public IReadOnlyList<SketchOption> ConstraintKinds {get;}=new[]{"FixPoint","Coincident","Horizontal","Vertical","Distance","OffsetX","OffsetY","Length","Parallel","Perpendicular","EqualLength","Radius","EqualRadius","Tangent","Angle","Midpoint","Symmetry","EndpointTangent","EndpointCurvature","CircularContact","FiniteParametricContact","Concentric","Diameter","PointOnCurve","PointLineDistance","Collinear","CurveSymmetry","EqualArcLength","EllipseMajorAxis","EllipseMinorAxis","EndpointCurvatureRate"}.Select(k=>new SketchOption(k,ConstraintLabel(k))).ToArray();
    public string ConstraintSelectionHint=>ConstraintKind switch{"Midpoint"=>Strings.MidpointHint,"Symmetry"=>Strings.SymmetryHint,"EndpointTangent"=>Strings.EndpointTangentHint,"EndpointCurvature"=>CurvatureText("EndpointCurvatureHint"),"CircularContact"=>Strings.CircularContactHint,"FiniteParametricContact"=>Strings.FiniteContactHint,"Radius" or "EqualRadius"=>Strings.ArcRadiusHint,
        "PointOnCurve"=>Text("SketchPointOnCurveHint","Select a point and a curve. Lines, circles, arcs and ellipses count as whole; on a Bezier, spline or freeform curve the point stays inside it."),
        "PointLineDistance"=>Text("SketchPointLineDistanceHint","Select a point and a line. The point keeps its side."),
        "Concentric"=>Text("SketchConcentricHint","Select two circles or arcs, or a point and an arc."),
        "Collinear"=>Text("SketchCollinearHint","Select two lines."),
        "CurveSymmetry"=>Text("SketchCurveSymmetryHint","Select two curves of the same kind, then the axis line."),
        "EqualArcLength"=>Text("SketchEqualArcLengthHint","Select two arcs, or an arc and a line."),
        "EllipseMajorAxis" or "EllipseMinorAxis"=>Text("SketchEllipseAxisHint","Select an ellipse. The value is the semi-axis."),
        "EndpointCurvatureRate"=>Text("SketchCurvatureRateHint","Select two curves that share an end, at least one a Bezier or spline."),_=>""};
    partial void OnConstraintKindChanged(string value){OnPropertyChanged(nameof(ConstraintSelectionHint));OnPropertyChanged(nameof(ShowContactBranch));OnPropertyChanged(nameof(ShowFiniteContact));}
    public IReadOnlyList<CircularContactOption> ContactBranches {get;}=Enum.GetValues<CircularContactBranch>().Select(b=>new CircularContactOption(b,ContactBranchLabel(b))).ToArray();
    public bool ShowContactBranch=>ConstraintKind=="CircularContact"||Sketch.Constraints.Any(c=>c.Id==SelectedConstraint?.Id&&c is CircularContactConstraint);
    [ObservableProperty] private CircularContactBranch contactBranch=CircularContactBranch.External;
    partial void OnContactBranchChanged(CircularContactBranch value)
    {if(!loadingInputs&&Sketch.Constraints.Any(c=>c.Id==SelectedConstraint?.Id&&c is CircularContactConstraint)){pendingContactBranch=true;Invalidate();}}
    /// <summary>The choice for the work plane of the document, in the language of the window.</summary>
    public static string DocumentPlane=>Strings.SketchPlaneDocument;
    public IReadOnlyList<string> Planes=>CanChangePlane?[DocumentPlane,"XY","XZ","YZ",Strings.ExistingSketchPlane]:[Plane];
    public bool CanChangePlane {get;}
    public bool CanEdit=>!IsWorking&&!IsStale&&!disposed;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    private bool CanEditSelectedConstraint=>CanEdit&&SelectedConstraint is not null;
    private bool CanApplyDimension=>CanEdit&&Sketch.Constraints.Any(c=>c.Id==SelectedConstraint?.Id&&!c.IsReference&&SketchConstraintEditing.Value(c) is not null);
    private bool CanApplyContactBranch=>CanEdit&&Sketch.Constraints.Any(c=>c.Id==SelectedConstraint?.Id&&c is CircularContactConstraint);
    private bool CanDeleteEntities=>CanEdit&&SelectedEntities.Count>0;
    public bool HasSelectedPoint=>SelectedEntities.Count==1&&Sketch.Points.Any(p=>p.Id==SelectedEntities[0]);
    public bool HasSelectedCircle=>SelectedEntities.Count==1&&Sketch.Circles.Any(c=>c.Id==SelectedEntities[0]);
    public SketchSolveReport? Report {get;private set;}
    public event EventHandler? DrawingChanged;
    public event EventHandler? CloseRequested;
    [ObservableProperty] private string tool="Select";
    [ObservableProperty] private string constraintKind="Horizontal";
    [ObservableProperty] private bool construction;
    [ObservableProperty] private bool snap=true;
    [ObservableProperty] private double gridStep=1;
    [ObservableProperty] private int splineControlCount=5;
    [ObservableProperty] private string name;
    [ObservableProperty] private string plane="XY";
    [ObservableProperty] private double originX;
    [ObservableProperty] private double originY;
    [ObservableProperty] private double originZ;
    [ObservableProperty] private string status;
    [ObservableProperty] private bool isWorking;
    [ObservableProperty] private bool isStale;
    [ObservableProperty] private SketchConstraintItem? selectedConstraint;
    [ObservableProperty] private double dimensionValue=10;
    [ObservableProperty] private double dimensionY;
    [ObservableProperty] private double pointX;
    [ObservableProperty] private double pointY;
    [ObservableProperty] private double circleRadius=5;

    private readonly Guid? datum;
    private readonly ISketchDwgReader? dwgReader;
    private CancellationTokenSource? underlayLoad;
    // The plane the underlay was last read for (or is being read for), and whether that read failed; a projection in progress (2026-12-14).
    private RigidTransform3d? underlayPlane;
    private bool underlayFailed,projecting;
    public ImmutableArray<SketchUnderlayEdge> UnderlayEdges {get;private set;}=[];
    /// <summary>A task that completes when the underlay being read is there (or failed); for tests.</summary>
    internal Task UnderlayLoad {get;private set;}=Task.CompletedTask;
    /// <summary>Whether a model edge is being projected: the canvas's further clicks are ignored until it is in the sketch.</summary>
    public bool IsProjectingEdge=>projecting;
    [ObservableProperty] private bool showUnderlay=true;
    partial void OnShowUnderlayChanged(bool value)
    {
        // Shown again after a failed read: read again, the model may be readable now.
        if(value&&underlayFailed)ReloadUnderlay(true);
        DrawingChanged?.Invoke(this,EventArgs.Empty);
    }
    public SketchEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,ISketchConstraintSolver solver,CadSketch sketch,bool isNew,Guid? datum=null,ISketchDwgReader? dwgReader=null)
    {
        this.document=document;this.kernel=kernel;this.solver=solver;this.dwgReader=dwgReader;baseline=document.Session.Capture();generation=document.Session.Generation;
        this.datum=datum;Draft=new(sketch,kernel as IExactSketchExpressionRegions);name=sketch.Name;status="";CanChangePlane=isNew&&datum is null;
        ProjectionSources=baseline.Snapshot.Sketches.Values.Where(s=>s.Id!=sketch.Id&&s.PartId==sketch.PartId).OrderBy(s=>s.Name)
            .SelectMany(s=>SketchProjectionGeometry.Entities(s).Select((id,index)=>new SketchProjectionChoice(s.Id,id,$"{s.Name} · {index+1} · "+
                (s.Lines.Any(l=>l.Id==id)?Strings.Line:s.Circles.Any(c=>c.Id==id)?Strings.Circle:s.Ellipses.Any(e=>e.Id==id)?Strings.ExactEllipse:s.Freeforms.Any(e=>e.Id==id)?Strings.ExactFreeform:Strings.ThreePointArc)))).ToArray();
        selectedProjectionSource=ProjectionSources.FirstOrDefault();
        FeatureProfileUpdates=baseline.Snapshot.Features.Values.Where(f=>f.SketchSource?.SketchId==sketch.Id&&f.Recipe is ExtrudeRecipe or RevolveRecipe)
            .OrderBy(f=>f.Name).Select(f=>new SketchFeatureUpdateChoice(f.Id,f.Name)).ToArray();
        foreach(var choice in FeatureProfileUpdates)choice.PropertyChanged+=(_,_)=>{Invalidate();OnPropertyChanged(nameof(CornerSelectionSummary));};
        plane=isNew&&sketch.Plane.Rotation==document.WorkPlaneSettings.Rotation?DocumentPlane:
            sketch.Plane.Rotation==Quaterniond.Identity?"XY":sketch.Plane.Rotation==Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2)?"XZ":
            sketch.Plane.Rotation==Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/2)?"YZ":Strings.ExistingSketchPlane;
        originX=sketch.Plane.Translation.X;originY=sketch.Plane.Translation.Y;originZ=sketch.Plane.Translation.Z;
        newPartName=baseline.Snapshot.Definitions.ContainsKey(sketch.PartId)?null:Cadoryx.Lang.Strings.Strings.Part;
        document.InvalidatePreview();document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;
        SelectedEntities.CollectionChanged+=(_,_)=>{UpdateCoordinates();OnPropertyChanged(nameof(CornerSelectionSummary));DeleteEntitiesCommand.NotifyCanExecuteChanged();RefreshRelationChoices();DrawingChanged?.Invoke(this,EventArgs.Empty);};Refresh();ScheduleLiveSolve();
        ReloadUnderlay();
    }
    /// <summary>
    /// Reads the edges of the model under the sketch in the plane the inputs say (2026-12-14: before, they were read once, in the plane the
    /// sketch was opened with, and a failure left the canvas without them and without a word). The edges of another plane are not kept while the
    /// new ones are read; a failed read says why, and showing the underlay again reads it again.
    /// </summary>
    private void ReloadUnderlay(bool force=false)
    {
        if(disposed||kernel is not ISketchEdgeProjector projector)return;
        RigidTransform3d planeTransform;
        // An origin being typed may not be a number yet: the underlay waits for one.
        try{planeTransform=InputPlane();planeTransform.Validate();}catch(Exception e) when(e is CadValidationException or ArgumentException){return;}
        if(!force&&underlayPlane==planeTransform)return;
        underlayLoad?.Cancel();
        var cancel=new CancellationTokenSource();underlayLoad=cancel;underlayPlane=planeTransform;underlayFailed=false;
        if(!UnderlayEdges.IsEmpty){UnderlayEdges=[];DrawingChanged?.Invoke(this,EventArgs.Empty);}
        UnderlayLoad=LoadUnderlayCoreAsync(projector,baseline.Snapshot,Sketch.PartId,planeTransform,cancel);
    }
    private async Task LoadUnderlayCoreAsync(ISketchEdgeProjector projector,DocumentSnapshot doc,DefinitionId part,RigidTransform3d planeTransform,CancellationTokenSource cancel)
    {
        try
        {
            var edges=await projector.ReadUnderlayEdgesAsync(doc,part,planeTransform,document.Session.Assets,cancel.Token);
            if(disposed||cancel.IsCancellationRequested)return;
            UnderlayEdges=edges;
            DrawingChanged?.Invoke(this,EventArgs.Empty);
        }
        catch(OperationCanceledException){}
        catch(Exception error)
        {
            if(disposed||cancel.IsCancellationRequested)return;
            underlayFailed=true;UnderlayEdges=[];
            Status=string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.SketchUnderlayFailedFormat,ErrorMessage(error));
            DrawingChanged?.Invoke(this,EventArgs.Empty);
        }
        finally{if(ReferenceEquals(underlayLoad,cancel))underlayLoad=null;cancel.Dispose();}
    }
    /// <summary>
    /// Projects a model underlay edge directly on the 2D sketch canvas as an associative native projection, onto the plane the inputs say.
    /// One projection at a time: a click while one is in progress is ignored, so that a double click does not project the edge twice.
    /// </summary>
    public Task ProjectUnderlayEdgeAsync(Cadoryx.Db.History.ExactTopologySelection selection)
    {
        if(!CanEdit||projecting||kernel is not ISketchEdgeProjector projector)return Task.CompletedTask;
        projecting=true;
        // Kept so that closing the editor waits for it before the document data it reads is let go.
        return projection=ProjectUnderlayEdgeCoreAsync(projector,selection);
    }
    private Task projection=Task.CompletedTask;
    private async Task ProjectUnderlayEdgeCoreAsync(ISketchEdgeProjector projector,Cadoryx.Db.History.ExactTopologySelection selection)
    {
        try
        {
            // The projection is made for the sketch's own plane, which follows the inputs only when they are applied.
            ApplyMetadata();
            var evidence=await projector.ProjectEdgeAsync(baseline.Snapshot,Sketch.PartId,selection,Sketch.Plane,document.Session.Assets);
            if(disposed||IsStale)return;
            SketchEntityId projected=default;
            Mutate(d=>projected=d.ProjectNative(evidence,linked:true));
            if(projected!=default)
            {
                Select(projected);
                Status=string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.SketchProjectedEdgeFormat,selection.FullTopologyIndex);
            }
        }
        catch(Exception ex){if(!disposed)Status=ErrorMessage(ex);}
        finally{projecting=false;}
    }
    partial void OnIsWorkingChanged(bool value)=>NotifyState();
    partial void OnIsStaleChanged(bool value)=>NotifyState();
    partial void OnNameChanged(string value)=>Invalidate();
    // A change of the plane also reads the model underlay again, in the new plane.
    partial void OnPlaneChanged(string value){Invalidate();ReloadUnderlay();}
    partial void OnOriginXChanged(double value){Invalidate();ReloadUnderlay();}
    partial void OnOriginYChanged(double value){Invalidate();ReloadUnderlay();}
    partial void OnOriginZChanged(double value){Invalidate();ReloadUnderlay();}
    partial void OnDimensionValueChanged(double value){if(!loadingInputs)DimensionLink.ValueChanged();DimensionInputChanged();}
    partial void OnDimensionYChanged(double value)=>DimensionInputChanged();
    partial void OnPointXChanged(double value)=>CoordinateInputChanged();
    partial void OnPointYChanged(double value)=>CoordinateInputChanged();
    partial void OnCircleRadiusChanged(double value)=>CoordinateInputChanged();
    private void DimensionInputChanged(){if(!loadingInputs&&SelectedConstraint is not null&&!SelectedIsReference){pendingDimension=true;Invalidate();}}
    private void CoordinateInputChanged(){if(!loadingInputs&&SelectedEntities.Count==1){pendingCoordinates=true;Invalidate();}}
    private void NotifyState(){OnPropertyChanged(nameof(CanEdit));OnPropertyChanged(nameof(CanConfirm));OnPropertyChanged(nameof(CanEditExpressionDistance));ApplyExpressionDistanceCommand.NotifyCanExecuteChanged();PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();NotifyRegionSourceState();NotifyConstraintCommands();DeleteEntitiesCommand.NotifyCanExecuteChanged();}
    private void NotifyConstraintCommands(){DeleteConstraintCommand.NotifyCanExecuteChanged();ToggleConstraintCommand.NotifyCanExecuteChanged();ApplyDimensionCommand.NotifyCanExecuteChanged();ApplyContactBranchCommand.NotifyCanExecuteChanged();ToggleReferenceCommand.NotifyCanExecuteChanged();}
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public void Select(SketchEntityId? id,bool extend=false)
    {
        SelectedConstraint=null;pendingDimension=false;
        if(!extend)SelectedEntities.Clear();
        if(id is {} value){if(SelectedEntities.Contains(value)&&extend)SelectedEntities.Remove(value);else if(!SelectedEntities.Contains(value))SelectedEntities.Add(value);}
    }
    partial void OnSelectedConstraintChanged(SketchConstraintItem? value)
    {
        if(!refreshingSelection)LoadFiniteContactInputs();
        OnPropertyChanged(nameof(ShowContactBranch));pendingContactBranch=false;NotifyConstraintCommands();
        if(value is null&&!refreshingSelection)LoadDimensionLink(null);
        // The list of the window lets go of its row while the rows are made again; the row taken again says again what drives it.
        if(value is not null&&refreshingSelection)LoadDimensionLink(Sketch.Constraints.FirstOrDefault(c=>c.Id==value.Id));
        if(value is null||refreshingSelection)return;var constraint=Sketch.Constraints.FirstOrDefault(c=>c.Id==value.Id);if(constraint is null)return;
        loadingInputs=true;DimensionValue=SketchConstraintEditing.Value(SketchReferenceDimensions.Current(Sketch,constraint))??0;DimensionY=constraint is FixPointConstraint f?f.Position.Y:0;
        if(constraint is CircularContactConstraint contact)ContactBranch=contact.Branch;loadingInputs=false;pendingDimension=false;
        LoadDimensionLink(constraint);
        SelectedEntities.Clear();foreach(var target in SketchConstraintEditing.Targets(constraint))SelectedEntities.Add(target);
    }
    private void UpdateCoordinates()
    {
        OnPropertyChanged(nameof(HasSelectedPoint));OnPropertyChanged(nameof(HasSelectedCircle));
        UpdateSplineInputs();
        UpdateEllipseInputs();
        UpdateFreeformInputs();
        UpdateExpressionInputs();
        pendingCoordinates=false;if(SelectedEntities.Count!=1)return;var id=SelectedEntities[0];loadingInputs=true;
        if(Sketch.Points.FirstOrDefault(p=>p.Id==id) is {} point){PointX=point.Position.X;PointY=point.Position.Y;}
        if(Sketch.Circles.FirstOrDefault(c=>c.Id==id) is {} circle)CircleRadius=circle.Radius;
        loadingInputs=false;
    }
    public void Mutate(Action<SketchDraft> action)
    {
        if(!CanEdit)return;
        try{action(Draft);Invalidate();Refresh();Status=Strings.DraftChanged;ScheduleLiveSolve();}catch(Exception ex){Status=ErrorMessage(ex);}
    }
    private static string ErrorMessage(Exception ex)=>ex.Data["SketchCorner.Message"] is string key?
        string.Format(Strings.ResourceManager.GetString(key,Strings.Culture)??ex.Message,ex.Data["SketchCorner.Argument"]):
        ex.Data["SketchCurve.Message"] is string curveKey?Strings.ResourceManager.GetString(curveKey,Strings.Culture)??ex.Message:
        ex.Data["SketchContact.Message"] is string contactKey?Strings.ResourceManager.GetString(contactKey,Strings.Culture)??ex.Message:CadMessageText.Of(ex);
    public void MovePoint(SketchEntityId point,Point2d position)=>Mutate(d=>d.MovePoint(point,position));
    /// <summary>
    /// The sketch solved with <paramref name="point"/> dragged to <paramref name="position"/>: the point is held there while the
    /// rest follows its relations, as in other sketchers. Solved freely, the point was moved back as much as its neighbours
    /// moved forward, so a rectangle corner dragged 10 mm ended 5 mm away (2026-11-30). A point its relations do not let go
    /// there is solved freely instead. A drag shows this while the mouse moves and the release keeps it. Null when it does not solve.
    /// </summary>
    public async Task<CadSketch?> SolveDragAsync(SketchEntityId point,Point2d position,CancellationToken token)
    {
        var moved=Sketch with{Points=Sketch.Points.Select(p=>p.Id==point?p with{Position=position}:p).ToImmutableArray()};
        try
        {
            var held=moved with{Constraints=moved.Constraints.Add(new FixPointConstraint(SketchConstraintId.New(),point,position))};
            var report=await solver.SolveAsync(held,null,token);
            if(report.Succeeded&&report.Solution is {} solution)return solution with{Constraints=moved.Constraints};
            report=await solver.SolveAsync(moved,null,token);
            return report.Succeeded?report.Solution:null;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception){return null;}
    }
    /// <summary>Ends a drag of <paramref name="point"/> at <paramref name="position"/> with the geometry the drag showed, then previews.</summary>
    public async Task DragPointAsync(SketchEntityId point,Point2d position)
    {
        if(!CanEdit)return;
        var solved=await SolveDragAsync(point,position,CancellationToken.None);
        if(solved is not null)Mutate(d=>d.UseDragged(solved));else MovePoint(point,position);
        await PreviewCommand.ExecuteAsync(null);
    }
    [RelayCommand] private void ApplyFillet()
    {
        var before=Sketch;
        Mutate(d=>
        {
            if(Tool=="FilletCorners")d.EditCorners(SelectedEntities.ToArray(),true,FilletRadius,0,0,ConstrainFilletRadius);
            else
            {
                if(SelectedEntities.Count!=2)throw new CadValidationException(Strings.FilletHint);
                d.Fillet(SelectedEntities[0],SelectedEntities[1],FilletRadius,ConstrainFilletRadius);
            }
        });
        if(!ReferenceEquals(before,Sketch))Status=string.Format(Strings.CornerEditResult,before.Constraints.Count(c=>!Sketch.Constraints.Any(n=>n.Id==c.Id)),Draft.CornerReplacements.Length);
    }
    [RelayCommand] private void ApplyChamfer()
    {
        var before=Sketch;
        Mutate(d=>
        {
            if(Tool=="ChamferCorners")d.EditCorners(SelectedEntities.ToArray(),false,0,ChamferDistanceA,ChamferDistanceB);
            else
            {
                if(SelectedEntities.Count!=2)throw new CadValidationException(Strings.ChamferHint);
                d.Chamfer(SelectedEntities[0],SelectedEntities[1],ChamferDistanceA,ChamferDistanceB);
            }
        });
        if(!ReferenceEquals(before,Sketch))Status=string.Format(Strings.CornerEditResult,before.Constraints.Count(c=>!Sketch.Constraints.Any(n=>n.Id==c.Id)),Draft.CornerReplacements.Length);
    }
    public void EditLine(SketchEntityId? id,Point2d click)
    {
        if(id is null){Status=Strings.SelectStraightLine;return;}
        var before=Sketch;
        Mutate(d=>{if(Tool=="TrimLine")d.TrimLine(id.Value,click);else if(Tool=="ExtendLine")d.ExtendLine(id.Value,click);});
        if(!ReferenceEquals(before,Sketch))Status=string.Format(Strings.LineEditResult,before.Constraints.Length-Sketch.Constraints.Length);
    }
    public void EditCurve(SketchEntityId? id,Point2d click)
    {
        if(id is null){Status=Strings.SelectAnalyticalCurve;return;}
        var before=Sketch;SketchLoopOffset.CreatedBoundary? offset=null;Guid? regionGroup=null;
        Mutate(d=>
        {
            if(Sketch.ExpressionCurves.Any(c=>c.Id==id.Value)&&Tool is "TrimCurve" or "ExtendCurve")
            {
                var exact=kernel as IExactSketchGeometry??throw new CadValidationException(Strings.ExactSplineUnavailable);
                var expressions=kernel as IExactSketchExpressionGeometry??throw new CadValidationException(Strings.ExactSplineUnavailable);
                if(Tool=="TrimCurve")d.TrimExpressionAt(id.Value,click,exact,expressions);else d.ExtendExpressionAt(id.Value,click,exact,expressions);
            }
            else if(Tool=="OffsetCurve"&&(Sketch.ExpressionCurves.Any(c=>c.Id==id.Value)||Sketch.Ellipses.Any(c=>c.Id==id.Value)||
                Sketch.Freeforms.Any(c=>c.Id==id.Value)||Sketch.Beziers.Any(c=>c.Id==id.Value)||Sketch.Splines.Any(c=>c.Id==id.Value)))
                d.OffsetExactCurve(id.Value,OffsetDistance,kernel as IExactSketchExpressionGeometry??throw new CadValidationException(Strings.ExactSplineUnavailable));
            else if(Sketch.Splines.Any(c=>c.Id==id.Value)&&Tool is "TrimCurve" or "ExtendCurve")
            {
                var exact=kernel as IExactSketchGeometry??throw new CadValidationException(Strings.ExactSplineUnavailable);
                if(Tool=="TrimCurve")d.TrimSplineAt(id.Value,click,exact);else d.ExtendSplineAt(id.Value,click,exact);
            }
            else if(Sketch.Beziers.Any(c=>c.Id==id.Value)&&Tool is "TrimCurve" or "ExtendCurve")
            {
                var exact=kernel as IExactSketchGeometry??throw new CadValidationException(Strings.ExactSplineUnavailable);
                if(Tool=="TrimCurve")d.TrimBezierAt(id.Value,click,exact);else d.ExtendBezierAt(id.Value,click,exact);
            }
            else if(Tool=="TrimCurve")d.TrimCurve(id.Value,click);
            else if(Tool=="ExtendCurve")d.ExtendCurve(id.Value,click);
            else if(Tool=="OffsetCurve")d.OffsetCurve(id.Value,OffsetDistance);
            else if(Tool=="OffsetLoop")
            {
                if(NeedsExpressionRegion([id.Value]))regionGroup=d.OffsetExpressionRegions([id.Value],OffsetDistance,(SketchRegionAuthorJoin)OffsetJoin,
                    kernel as IExactSketchExpressionRegions??throw new CadValidationException(Strings.ExactSplineUnavailable),RegionCorners());
                else offset=d.OffsetLoop(id.Value,OffsetDistance,OffsetJoin,AnalyticCorners());
            }
        });
        if(!ReferenceEquals(before,Sketch)&&offset is not null)
        {
            SelectedEntities.Clear();SelectedEntities.Add(offset.Reference.CircleId??(!offset.Reference.MixedCurveIds.IsEmpty?
                offset.Reference.MixedCurveIds[0]:offset.Reference.PolygonLineIds[0]));
        }
        if(!ReferenceEquals(before,Sketch)&&regionGroup is {} group)SelectRegionRoots(group);
        if(!ReferenceEquals(before,Sketch)&&Tool=="OffsetLoop")ClearCornerJoins();
        if(!ReferenceEquals(before,Sketch))Status=Tool is "OffsetCurve" or "OffsetLoop"?Strings.OffsetCreated:string.Format(Strings.CurveEditResult,before.Constraints.Length-Sketch.Constraints.Length);
    }
    [RelayCommand] private void ApplyRegionOffset()
    {
        var before=Sketch;SketchRegionOffset.Result? result=null;Guid? regionGroup=null;
        Mutate(d=>
        {
            var seeds=SelectedEntities.ToArray();
            if(NeedsExpressionRegion(seeds))regionGroup=d.OffsetExpressionRegions(seeds,OffsetDistance,(SketchRegionAuthorJoin)OffsetJoin,
                kernel as IExactSketchExpressionRegions??throw new CadValidationException(Strings.ExactSplineUnavailable),RegionCorners());
            else result=d.OffsetRegions(seeds,OffsetDistance,OffsetJoin,AnalyticCorners());
        });
        if(!ReferenceEquals(before,Sketch)&&result is not null)
        {
            SelectedEntities.Clear();
            foreach(var boundary in result.Boundaries)
                SelectedEntities.Add(boundary.Created.CircleId??(!boundary.Created.MixedCurveIds.IsEmpty?
                    boundary.Created.MixedCurveIds[0]:boundary.Created.PolygonLineIds[0]));
            ClearCornerJoins();
            Status=string.Format(Strings.RegionOffsetCreated,result.Boundaries.Length,result.Roots.Length);
        }
        if(!ReferenceEquals(before,Sketch)&&regionGroup is {} group)
        {
            SelectRegionRoots(group);ClearCornerJoins();var g=Sketch.RegionOffsets.Single(g=>g.Id==group);
            Status=string.Format(Strings.RegionOffsetCreated,g.Loops.Length,g.Loops.Count(l=>l.Parent is null));
        }
    }
    private bool NeedsExpressionRegion(IEnumerable<SketchEntityId> seeds)=>SketchExpressionRegionSelection.Select(Sketch,seeds)
        .SelectMany(l=>l).Any(s=>!Sketch.Lines.Any(c=>c.Id==s.Id)&&!Sketch.Arcs.Any(c=>c.Id==s.Id)&&!Sketch.Circles.Any(c=>c.Id==s.Id));
    private void SelectRegionRoots(Guid group)
    {
        var ids=Sketch.RegionOffsets.Single(g=>g.Id==group).Loops.Select(l=>l.Outputs[0].Curve).ToArray();
        SelectedEntities.Clear();foreach(var id in ids)SelectedEntities.Add(id);
    }
    [RelayCommand] private void ProjectGeometry()=>Mutate(d=>
    {
        var source=SelectedProjectionSource??throw new CadValidationException(Strings.SelectProjectionSource);
        d.Project(baseline.Snapshot.Sketches[source.Sketch],source.Entity);
    });
    [RelayCommand] private void DetachProjection()=>Mutate(d=>
    {
        if(SelectedEntities.Count!=1)throw new CadValidationException(Strings.SelectAnalyticalCurve);
        d.DetachProjection(SelectedEntities[0]);
    });
    public void ResizeCircle(SketchEntityId circle,double radius)=>Mutate(d=>d.Change(s=>s with
    {
        Circles=s.Circles.Select(c=>c.Id==circle?c with{Radius=radius}:c).ToImmutableArray(),
        Constraints=s.Constraints.Select(c=>c is RadiusConstraint r&&r.Circle==circle?r with{Radius=radius}:c).ToImmutableArray()
    }));
    [RelayCommand] private void ApplyCoordinates()=>Mutate(ApplyCoordinatesCore);
    private void ApplyCoordinatesCore(SketchDraft d)
    {
        if(SelectedEntities.Count!=1)throw new CadValidationException(string.Format(Strings.SketchTargets,1));var id=SelectedEntities[0];
        if(Sketch.Points.Any(p=>p.Id==id))d.MovePoint(id,new(PointX,PointY));
        else if(Sketch.Circles.Any(c=>c.Id==id))d.Change(s=>s with{
            Circles=s.Circles.Select(c=>c.Id==id?c with{Radius=CircleRadius}:c).ToImmutableArray(),
            Constraints=s.Constraints.Select(c=>c is RadiusConstraint radius&&radius.Circle==id?radius with{Radius=CircleRadius}:c).ToImmutableArray()});
        pendingCoordinates=false;
    }
    /// <summary>The plane the plane and origin inputs say: the one <see cref="ApplyMetadata"/> gives the sketch.</summary>
    private RigidTransform3d InputPlane()=>CanChangePlane?new(new(OriginX,OriginY,OriginZ),Plane==DocumentPlane?document.WorkPlaneSettings.Rotation:Plane switch
        {"XY"=>Quaterniond.Identity,"XZ"=>Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2),"YZ"=>Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/2),_=>Sketch.Plane.Rotation}):Sketch.Plane;
    private void ApplyMetadata()
    {
        var next=Sketch with{Name=Name,Plane=InputPlane()};
        next.Validate();if(next!=Sketch)Draft.Change(_=>next);
    }
    [RelayCommand] private void Undo(){if(!CanEdit)return;Draft.Undo();RestoreMetadata();Invalidate();Refresh();ScheduleLiveSolve();}
    [RelayCommand] private void Redo(){if(!CanEdit)return;Draft.Redo();RestoreMetadata();Invalidate();Refresh();ScheduleLiveSolve();}
    private void RestoreMetadata(){Name=Sketch.Name;OriginX=Sketch.Plane.Translation.X;OriginY=Sketch.Plane.Translation.Y;OriginZ=Sketch.Plane.Translation.Z;
        if(CanChangePlane)Plane=Sketch.Plane.Rotation==document.WorkPlaneSettings.Rotation?DocumentPlane:
            Sketch.Plane.Rotation==Quaterniond.Identity?"XY":Sketch.Plane.Rotation==Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2)?"XZ":
            Sketch.Plane.Rotation==Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/2)?"YZ":Strings.ExistingSketchPlane;
        pendingDimension=false;pendingCoordinates=false;pendingContactBranch=false;LoadFiniteContactInputs();
        if(Sketch.Constraints.FirstOrDefault(c=>c.Id==SelectedConstraint?.Id) is CircularContactConstraint contact)
        {loadingInputs=true;ContactBranch=contact.Branch;loadingInputs=false;}}
    /// <summary>Adds the exact geometry of a DXF or DWG file to the sketch and says what was left out.</summary>
    public void ImportDxf(string path)
    {
        if(!CanEdit)return;
        try
        {
            var content=ReadDxfOrDwg(path);
            ApplyImportedDxf(content);
        }
        catch(Exception error) when(error is CadValidationException or IOException or UnauthorizedAccessException){Status=CadMessageText.Of(error);}
    }
    /// <summary>Reads a DXF or DWG file off the UI thread and applies its geometry to the sketch.</summary>
    public async Task ImportDxfAsync(string path)
    {
        if(!CanEdit)return;
        try
        {
            var content=await Task.Run(()=>ReadDxfOrDwg(path));
            if(!CanEdit)return;
            ApplyImportedDxf(content);
        }
        catch(Exception error) when(error is CadValidationException or IOException or UnauthorizedAccessException){Status=CadMessageText.Of(error);}
    }
    private SketchDxfContent ReadDxfOrDwg(string path)
    {
        bool dwg=Path.GetExtension(path).Equals(".dwg",StringComparison.OrdinalIgnoreCase);
        if(!dwg&&new FileInfo(path).Length>256L*1024*1024)throw CadMessage.Failure("Ui.DxfFileTooLarge","The DXF file is too large.");
        if(!dwg)return SketchDxfImport.Read(File.ReadAllText(path));
        if(dwgReader is null)throw CadMessage.Failure("IO.DwgNotRead","The DWG file could not be read: DWG reader unavailable.","DWG reader unavailable.");
        return dwgReader.Read(path);
    }
    private void ApplyImportedDxf(SketchDxfContent content)
    {
        int added=0;
        Mutate(d=>added=SketchDxfImport.Apply(d,content));
        if(added>0)Status=string.Format(Strings.ResourceManager.GetString("SketchDxfImported",Strings.Culture)??"Imported {0} entities ({1}).",added,content.Unit)+
            (content.Skipped.IsEmpty?"":" "+string.Format(Strings.ResourceManager.GetString("SketchDxfSkipped",Strings.Culture)??"Left out: {0}.",content.SkippedText));
    }
    [RelayCommand(CanExecute=nameof(CanDeleteEntities))] private void DeleteEntities()=>Mutate(d=>d.RemoveEntities(SelectedEntities.ToArray()));
    [RelayCommand] private void ToggleConstruction()
    {
        var ids=SelectedEntities.ToArray();
        bool allConstruction=ids.Length>0&&ids.All(id=>Sketch.Points.Any(p=>p.Id==id&&p.IsConstruction)||
            Sketch.Lines.Any(l=>l.Id==id&&l.IsConstruction)||Sketch.Circles.Any(c=>c.Id==id&&c.IsConstruction)||
            Sketch.Arcs.Any(a=>a.Id==id&&a.IsConstruction)||Sketch.Beziers.Any(b=>b.Id==id&&b.IsConstruction)||
            Sketch.Splines.Any(b=>b.Id==id&&b.IsConstruction)||Sketch.Ellipses.Any(e=>e.Id==id&&e.IsConstruction)||Sketch.Freeforms.Any(e=>e.Id==id&&e.IsConstruction)||Sketch.ExpressionCurves.Any(e=>e.Id==id&&e.IsConstruction));
        Mutate(d=>d.SetConstruction(ids,!allConstruction));
    }
    [RelayCommand(CanExecute=nameof(CanEditSelectedConstraint))] private void DeleteConstraint()=>Mutate(d=>d.Change(s=>s with{Constraints=s.Constraints.Where(c=>c.Id!=SelectedConstraint?.Id).ToImmutableArray()}));
    [RelayCommand(CanExecute=nameof(CanEditSelectedConstraint))] private void ToggleConstraint()=>Mutate(d=>d.Change(s=>s with{Constraints=s.Constraints.Select(c=>c.Id==SelectedConstraint?.Id?c.IsReference?SketchReferenceDimensions.SetReference(s,c,false):c with{IsEnabled=!c.IsEnabled}:c).ToImmutableArray()}));
    [RelayCommand(CanExecute=nameof(CanApplyDimension))] private void ApplyDimension()=>Mutate(ApplyDimensionCore);
    [RelayCommand(CanExecute=nameof(CanApplyContactBranch))] private void ApplyContactBranch()=>Mutate(ApplyContactBranchCore);
    private void ApplyContactBranchCore(SketchDraft d)
    {d.Change(s=>s with{Constraints=s.Constraints.Select(c=>c.Id==SelectedConstraint?.Id&&c is CircularContactConstraint contact?
        contact with{Branch=ContactBranch}:c).ToImmutableArray()});pendingContactBranch=false;}
    private void ApplyDimensionCore(SketchDraft d)
    {d.Change(s=>s with{Constraints=s.Constraints.Select(c=>c.Id==SelectedConstraint?.Id&&!c.IsReference?SketchConstraintEditing.SetValue(c,DimensionValue,DimensionY):c).ToImmutableArray()});
        if(SelectedConstraint is {} kept)KeepDimensionLink(kept.Id);pendingDimension=false;}
    [RelayCommand] private void AddConstraint()
    {
        var before=Sketch.Constraints.Select(c=>c.Id).ToHashSet();
        Mutate(AddConstraintCore);
        // A dimension that would over-define the sketch becomes a reference dimension (2026-12-09).
        if(Sketch.Constraints.FirstOrDefault(c=>!before.Contains(c.Id)) is {} added&&SketchReferenceDimensions.Applies(added))ReferenceCheck=ReferenceIfOverDefiningAsync(added.Id);
    }
    private void AddConstraintCore(SketchDraft d)
    {
        var ids=SelectedEntities.ToArray();int count=ConstraintKind=="Symmetry"?3:ConstraintKind is "FixPoint" or "Horizontal" or "Vertical" or "Length" or "Radius" or "Diameter"?1:2;
        if(SketchRelationAuthoring.Kinds.Contains(ConstraintKind))
        {
            int targets=SketchRelationAuthoring.Targets(ConstraintKind);
            if(ids.Length!=targets)throw new CadValidationException(string.Format(Strings.SketchTargets,targets));
            var relation=SketchRelationAuthoring.Create(Sketch,ConstraintKind,ids,SketchRelationAuthoring.HasValue(ConstraintKind)?DimensionValue:null);
            d.Change(s=>s with{Constraints=s.Constraints.Add(relation)});pendingDimension=false;return;
        }
        if(ids.Length!=count)throw new CadValidationException(string.Format(Strings.SketchTargets,count));
        var id=SketchConstraintId.New();var a=ids[0];var b=count==2?ids[1]:default;
        SketchConstraint BasicRelation()
        {
            var line=ids.Where(id=>Sketch.Lines.Any(l=>l.Id==id)).ToArray();var points=ids.Where(id=>Sketch.Points.Any(p=>p.Id==id)).ToArray();
            if(line.Length!=1||points.Length!=count-1)throw new CadValidationException(ConstraintSelectionHint);
            return ConstraintKind=="Midpoint"?new MidpointConstraint(id,points[0],line[0]):new SymmetryConstraint(id,points[0],points[1],line[0]);
        }
        SketchConstraint c=ConstraintKind switch
        {
            "FixPoint"=>new FixPointConstraint(id,a,Sketch.Points.Single(p=>p.Id==a).Position),"Coincident"=>new CoincidentConstraint(id,a,b),
            "Horizontal"=>new HorizontalConstraint(id,a),"Vertical"=>new VerticalConstraint(id,a),"Distance"=>new DistanceConstraint(id,a,b,DimensionValue),
            "OffsetX"=>new OffsetXConstraint(id,a,b,DimensionValue),"OffsetY"=>new OffsetYConstraint(id,a,b,DimensionValue),"Length"=>new LengthConstraint(id,a,DimensionValue),
            "Parallel"=>new ParallelConstraint(id,a,b),"Perpendicular"=>new PerpendicularConstraint(id,a,b),"EqualLength"=>new EqualLengthConstraint(id,a,b),
            "Radius"=>new RadiusConstraint(id,a,DimensionValue),"Diameter"=>new RadiusConstraint(id,a,DimensionValue/2),"EqualRadius"=>new EqualRadiusConstraint(id,a,b),
            "Tangent"=>Sketch.Lines.Any(l=>l.Id==a)&&Sketch.Circles.Any(c=>c.Id==b)?new TangentConstraint(id,a,b):
                Sketch.Lines.Any(l=>l.Id==b)&&Sketch.Circles.Any(c=>c.Id==a)?new TangentConstraint(id,b,a):
                throw CadMessage.Failure("Ui.TangencyNeedsLineAndCircle","Tangency requires one line and one circle."),
            "EndpointTangent"=>new EndpointTangentConstraint(id,a,b,SketchEndpointTangency.CommonEndpoint(Sketch,a,b)),
            "EndpointCurvature"=>SelectedEntities.Count==2?new EndpointCurvatureConstraint(id,a,b,SketchEndpointCurvature.CommonEndpoint(Sketch,a,b)):throw new CadValidationException(CurvatureText("EndpointCurvatureHint")),
            "CircularContact"=>SelectedEntities.Count==2?new CircularContactConstraint(id,a,b,ContactBranch):throw new CadValidationException(Strings.ContactInvalidTargets),
            "FiniteParametricContact"=>SelectedEntities.Count==2?ContactIntent(new FiniteParametricContactConstraint(id,a,b,ContactParameterA,ContactParameterB,FiniteContactBranch)):throw new CadValidationException(Strings.FiniteContactHint),
            "Angle"=>new AngleConstraint(id,a,b,DimensionValue*Math.PI/180),"Midpoint" or "Symmetry"=>BasicRelation(),_=>throw new NotSupportedException()
        };
        d.Change(s=>s with{Constraints=s.Constraints.Add(c)});
        pendingDimension=false;
    }
    private void Refresh()
    {
        var selected=SelectedConstraint?.Id;Entities.Clear();int i=0;
        foreach(var p in Sketch.Points)Entities.Add(new(p.Id,$"P{++i} ({Display(p.Position.X)}, {Display(p.Position.Y)})"));i=0;
        foreach(var l in Sketch.Lines)Entities.Add(new(l.Id,$"L{++i}"+(l.IsConstruction?" · "+Strings.ConstructionGeometry:"")));i=0;
        foreach(var c in Sketch.Circles)Entities.Add(new(c.Id,$"C{++i} · R {c.Radius:G6}"+(c.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var arc in Sketch.Arcs)Entities.Add(new(arc.Id,$"A{++i} · "+(Strings.ResourceManager.GetString("ThreePointArc",Strings.Culture)??"Three-point arc")+
            (arc.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var bezier in Sketch.Beziers)Entities.Add(new(bezier.Id,$"B{++i} · "+(Strings.ResourceManager.GetString("QuadraticBezier",Strings.Culture)??"Quadratic Bezier")+
            (bezier.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var spline in Sketch.Splines)Entities.Add(new(spline.Id,$"S{++i} · "+
            (Strings.ResourceManager.GetString("CubicSpline",Strings.Culture)??"Cubic B-spline")+
            $" ({spline.Controls.Length})"+(spline.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var ellipse in Sketch.Ellipses)Entities.Add(new(ellipse.Id,$"E{++i} · "+Strings.ExactEllipse+
            (ellipse.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var freeform in Sketch.Freeforms)Entities.Add(new(freeform.Id,$"F{++i} · "+Strings.ExactFreeform+
            $" ({freeform.Geometry.Degree}, {freeform.Geometry.Poles.Length})"+(freeform.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        i=0;foreach(var expression in Sketch.ExpressionCurves)Entities.Add(new(expression.Id,$"X{++i} · "+Strings.ExactAssociatedOffset+
            (expression.IsConstruction?" · "+Strings.ConstructionGeometry:"")));
        foreach(var projection in Sketch.NativeProjections)
        {
            var item=Entities.Single(e=>e.Id==projection.TargetEntity);var suffix=SketchNativeProjectionGeometry.IsCurrent(baseline.Snapshot,Sketch,projection)?
                baseline.Snapshot.Features[projection.Selection.FeatureId].Name:Strings.NativeProjectionFrozen;
            Entities[Entities.IndexOf(item)]=item with{Label=item.Label+" · "+suffix};
        }
        var labels=Entities.ToDictionary(e=>e.Id,e=>e.Label.Split(' ')[0]);Constraints.Clear();i=0;
        foreach(var c in Sketch.Constraints)
        {
            string kind=c is EllipseAxisConstraint axis?axis.Axis==EllipseAxis.Major?"EllipseMajorAxis":"EllipseMinorAxis":c.GetType().Name.Replace("Constraint","");string targets=string.Join(", ",SketchConstraintEditing.Targets(c).Select(t=>labels[t]));
            Constraints.Add(new(c.Id,$"{++i}. {ConstraintLabel(kind)} ({targets})"+(c is CircularContactConstraint contact?" · "+ContactBranchLabel(contact.Branch):"")+
                (c is FiniteParametricContactConstraint finite?$" · {finite.ParameterA:G6}/{finite.ParameterB:G6} · {FiniteContactBranchLabel(finite.Branch)} · {FiniteContactContinuityLabel(finite.Continuity)} · {FiniteContactParameterModeLabel(finite.ParameterMode)}":"")+(SketchConstraintEditing.Value(SketchReferenceDimensions.Current(Sketch,c)) is {} v?(c.IsReference?$" = ({v:G6})":$" = {v:G6}"):"")+(c.IsReference?" · "+Strings.SketchReferenceDimension:c.IsEnabled?"":" [—]")));
        }
        MarkConstraints();DropMissingCorners();
        // Refreshing diagnostic rows must not replace the user's canvas selection.
        refreshingSelection=true;SelectedConstraint=Constraints.FirstOrDefault(c=>c.Id==selected);refreshingSelection=false;
        foreach(var id in SelectedEntities.Where(id=>!Entities.Any(e=>e.Id==id)).ToArray())SelectedEntities.Remove(id);
        OnPropertyChanged(nameof(Sketch));OnPropertyChanged(nameof(CornerSelectionSummary));UpdateCoordinates();RefreshRelationChoices();DrawingChanged?.Invoke(this,EventArgs.Empty);NotifyState();
    }
    private static string ToolLabel(string key)=>key switch
    {
        "CenterRectangle"=>Text("SketchToolCenterRectangle","Center rectangle"),"ThreePointRectangle"=>Text("SketchToolThreePointRectangle","3-point rectangle"),
        "Polygon"=>Text("SketchToolPolygon","Polygon"),"Slot"=>Text("SketchToolSlot","Slot"),"CenterArc"=>Text("SketchToolCenterArc","Centre-point arc"),
        "TangentArc"=>Text("SketchToolTangentArc","Tangent arc"),"Mirror"=>Text("SketchToolMirror","Mirror"),"LinearPattern"=>Text("SketchToolLinearPattern","Linear pattern"),
        "CircularPattern"=>Text("SketchToolCircularPattern","Circular pattern"),"Split"=>Text("SketchToolSplit","Split line"),"Text"=>Text("SketchToolText","Text"),
        "ThreePointCircle"=>Strings.SketchToolThreePointCircle,"Ellipse"=>Strings.SketchToolEllipse,"MoveEntities"=>Strings.SketchToolMoveEntities,
        "RotateEntities"=>Strings.SketchToolRotateEntities,"ScaleEntities"=>Strings.SketchToolScaleEntities,
        "Select"=>Strings.SelectOrDrag,
        "Point"=>Strings.Point,
        "Dimension"=>Strings.ResourceManager.GetString("SketchDimensionTool",Strings.Culture)??"Smart dimension",
        "Line"=>Strings.Line,
        "Rectangle"=>Strings.Rectangle,
        "Circle"=>Strings.Circle,
        "ArcSegment"=>Strings.ResourceManager.GetString("ThreePointArc",Strings.Culture)??"Three-point arc",
        "BezierSegment"=>Strings.ResourceManager.GetString("QuadraticBezier",Strings.Culture)??"Quadratic Bezier",
        "SplineRegion"=>Strings.ResourceManager.GetString("CubicSpline",Strings.Culture)??"Cubic B-spline region",
        "TrimLine"=>Strings.TrimLine,
        "ExtendLine"=>Strings.ExtendLine,
        "TrimCurve"=>Strings.TrimCurve,
        "ExtendCurve"=>Strings.ExtendCurve,
        "OffsetCurve"=>Strings.OffsetCurve,
        "OffsetLoop"=>Strings.OffsetLoop,
        "OffsetRegions"=>Strings.OffsetRegions,
        "Fillet"=>Strings.SketchFillet,
        "Chamfer"=>Strings.SketchChamfer,
        "FilletCorners"=>Strings.BatchFillet,
        "ChamferCorners"=>Strings.BatchChamfer,
        "ProjectEdge"=>Strings.SketchProjectEdgeTool,
        _=>key
    };
    private static string ConstraintLabel(string key)=>key switch
    {
        "Concentric"=>Text("SketchConcentric","Concentric"),"Diameter"=>Text("SketchDiameter","Diameter"),
        "PointOnCurve"=>Text("SketchPointOnCurve","Point on curve"),"PointLineDistance"=>Text("SketchPointLineDistance","Point to line distance"),
        "Collinear"=>Text("SketchCollinear","Collinear lines"),"CurveSymmetry"=>Text("SketchCurveSymmetry","Symmetric curves"),
        "EqualArcLength"=>Text("SketchEqualArcLength","Equal arc lengths"),"EllipseMajorAxis"=>Text("SketchEllipseMajorAxis","Ellipse major semi-axis"),
        "EllipseMinorAxis"=>Text("SketchEllipseMinorAxis","Ellipse minor semi-axis"),"EndpointCurvatureRate"=>Text("SketchCurvatureRate","Endpoint G3 (curvature rate)"),
        "FixPoint"=>Strings.FixPoint,
        "Coincident"=>Strings.CoincidentPoints,
        "Horizontal"=>Strings.HorizontalLine,
        "Vertical"=>Strings.VerticalLine,
        "Distance"=>Strings.PointDistance,
        "OffsetX"=>Strings.XOffset,
        "OffsetY"=>Strings.YOffset,
        "Length"=>Strings.LineLength,
        "Parallel"=>Strings.ParallelLines,
        "Perpendicular"=>Strings.PerpendicularLines,
        "EqualLength"=>Strings.EqualLengths,
        "Radius"=>Strings.CircularRadiusDimension,
        "EqualRadius"=>Strings.EqualCircularRadii,
        "Tangent"=>Strings.ResourceManager.GetString("TangentLineCircle",Strings.Culture)??"Line-circle tangent",
        "Angle"=>Strings.ResourceManager.GetString("AngleBetweenLines",Strings.Culture)??"Angle between lines",
        "Midpoint"=>Strings.MidpointRelation,
        "Symmetry"=>Strings.SymmetryRelation,
        "EndpointTangent"=>Strings.EndpointTangentRelation,
        "EndpointCurvature"=>CurvatureText("EndpointCurvatureRelation"),
        "FiniteParametricContact"=>Strings.FiniteContactRelation,
        "CircularContact"=>Strings.CircularContact,
        _=>key
    };
    private static string CurvatureText(string key)=>Strings.ResourceManager.GetString(key,Strings.Culture)??key;
    private static string ContactBranchLabel(CircularContactBranch branch)=>branch switch
    {CircularContactBranch.LineLeft=>Strings.ContactLineLeft,CircularContactBranch.LineRight=>Strings.ContactLineRight,
        CircularContactBranch.External=>Strings.ContactExternal,CircularContactBranch.AContainsB=>Strings.ContactAContainsB,
        CircularContactBranch.BContainsA=>Strings.ContactBContainsA,_=>Strings.ContactInvalidTargets};
    private static string Display(double value)=>(Math.Abs(value)<1e-9?0:value).ToString("G6");
    private void Invalidate()
    {
        cancellation?.Cancel();document.SetSketchPreview(null);prepared?.Dispose();prepared=null;Report=null;NotifyState();
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        // Metadata is part of the same candidate as geometry and dimensions.
        try{ApplyMetadata();if(pendingDimension)ApplyDimensionCore(Draft);if(pendingCoordinates)ApplyCoordinatesCore(Draft);if(pendingEllipse)ApplyEllipseCore(Draft);if(pendingFreeform)ApplyFreeformCore(Draft);if(pendingExpression)ApplyExpressionDistanceCore(Draft);if(pendingContactBranch)ApplyContactBranchCore(Draft);if(pendingFiniteContact)ApplyFiniteContactCore(Draft);}
        catch(Exception ex){Status=ErrorMessage(ex);return;}
        IsWorking=true;Status=Strings.SolvingSketch;var cancel=new CancellationTokenSource();cancellation=cancel;
        var reporting=new ReportingSolver(solver);
        try
        {
            var edit=await UpdateAssociatedSections.PrepareCommandAsync(WithParameterLinks(new UpsertSketchCommand(Sketch,reporting,newPartName:newPartName,
                cornerReplacements:Draft.CornerReplacements,updateProfiles:FeatureProfileUpdates.Where(f=>f.IsSelected).Select(f=>f.Id).ToArray(),datum:datum)),
                new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||IsStale||disposed||document.Session.Generation!=generation){edit.Dispose();return;}
            try{edit.Snapshot.Validate();document.SetSketchPreview(edit.Snapshot);}catch{edit.Dispose();throw;}
            prepared=edit;Report=reporting.Report!;Draft.UseSolvedCoordinates(Report.Solution!);Diagnostics=Report;diagnosed=Sketch;Refresh();
            // The selection survives Refresh, so reload the newly solved actual parameters explicitly.
            LoadFiniteContactInputs();
            int rebuilt=edit.Snapshot.Features.Values.Count(f=>baseline.Snapshot.Features.GetValueOrDefault(f.Id)?.Result.Revision!=f.Result.Revision);
            Status=string.Format(Strings.SketchPreviewReady,Report.DegreesOfFreedom,Report.RedundantConstraints.Length,rebuilt);
            var frozen=edit.Snapshot.Features.Values.Where(f=>f.IsStale&&baseline.Snapshot.Features.GetValueOrDefault(f.Id)?.IsStale==false).ToArray();
            if(frozen.Length>0)Status+=" "+string.Format(Strings.SketchPreviewFrozen,frozen.Length,string.Join(", ",frozen.Take(5).Select(f=>f.Name)));
        }
        catch(OperationCanceledException){if(!IsStale)Status=Strings.DraftChanged;}
        catch(SketchSolveException ex){Report=ex.Report;Diagnostics=Report;diagnosed=Sketch;Refresh();Status=ex.Report.Diagnostic switch
            {"SKETCH.CONTACT_OUTSIDE_DOMAIN"=>Strings.ContactOutsideDomain,"SKETCH.CONTACT_BRANCH"=>Strings.ContactBranchFailure,
                "SKETCH.CURVATURE_OUTPUT"=>CurvatureText("CurvatureOutputFailure"),
                "SKETCH.TANGENCY_BRANCH" when Sketch.Constraints.OfType<CircularContactConstraint>().Any(c=>c.IsEnabled)=>Strings.ContactBranchFailure,
                _=>string.Format(Strings.ConstraintSolveFailure,ex.Report.Status,ex.Report.ConflictingConstraints.Length)+
                    (ex.Report.UnsolvedTogether.IsEmpty?"":" "+DiagnosticText)};}
        catch(Exception ex){Status=ErrorMessage(ex);}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        try
        {
            var cursor=document.Session.FeatureCursor;
            await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Strings.EditSketch,cursor,keepsCursor:cursor is not null));
            document.SelectedSketchId=Sketch.Id;document.SelectedTargetPart=Sketch.PartId;document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);
        }
        catch(Exception ex){Invalidate();IsStale=true;Status=CadMessageText.Of(ex);}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;underlayLoad?.Cancel();Invalidate();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;
        // The underlay being read and an edge being projected hold the document's data too: they end (cancelled or not) before it is let go.
        var tasks=new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,UnderlayLoad,projection}.Where(t=>t is not null).Cast<Task>();
        try{if(nativePicker is {} picker)await picker.DisposeAsync();await Task.WhenAll(tasks);}finally{baseline.Dispose();}
    }
    private sealed class ReportingSolver(ISketchConstraintSolver inner):ISketchConstraintSolver
    {
        public SketchSolveReport? Report {get;private set;}
        public string Version=>inner.Version;
        public async Task<SketchSolveReport> SolveAsync(CadSketch sketch,SketchSolveOptions? options=null,CancellationToken cancellationToken=default)
        {
            var result=await inner.SolveAsync(sketch,options,cancellationToken).ConfigureAwait(false);
            Report??=result;return result; // Downstream projection solves must not replace the edited sketch's report.
        }
    }
}
