using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public interface IHoleEditorHost {Task ShowAsync(HoleEditorViewModel editor);}
public sealed record HoleSourceChoice(BodyId Body,string Label);
public sealed record HoleFeatureChoice(FeatureId? Feature,string Label);
public sealed record HoleDatumChoice(Guid? Datum,string Label);
public sealed record HoleHeadChoice(HoleHead Value,string Label);
public sealed record HoleFitChoice(ClearanceFit Value,string Label);
public sealed record HoleThreadHandChoice(ThreadHand Value,string Label);
public sealed record HoleThreadRepresentationChoice(ThreadHoleRepresentation Value,string Label);
public partial class HoleEditorViewModel:ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool disposed,loading,committing;
    /// <summary>Cancelled when the editor closes: a pick still being looked up ends with it.</summary>
    private readonly CancellationTokenSource closing=new();
    /// <summary>The exact frame last shown in the origin and rotation inputs; the degree values shown are rounded, the frame is not.</summary>
    private (RigidTransform3d Frame,(double,double,double,double,double,double) Inputs)? shownFrame;
    private (double,double,double,double,double,double) FrameInputs=>(OriginX,OriginY,OriginZ,RotationX,RotationY,RotationZ);
    public IReadOnlyList<HoleSourceChoice> Sources {get;}
    public IReadOnlyList<HoleFeatureChoice> Features {get;}
    public IReadOnlyList<HoleDatumChoice> Datums {get;private set;}=[new(null,Strings.HoleManualFrame)];
    public IReadOnlyList<int> Nominals=>MetricClearanceHoles.Nominals;
    public IReadOnlyList<int> ThreadNominals=>MetricThreadHoles.Sizes.Select(s=>s.NominalMm).ToArray();
    public IReadOnlyList<HoleThreadHandChoice> ThreadHands {get;}=[new(ThreadHand.Right,Strings.HoleThreadRight),new(ThreadHand.Left,Strings.HoleThreadLeft)];
    public IReadOnlyList<HoleThreadRepresentationChoice> ThreadRepresentations {get;}=[new(ThreadHoleRepresentation.Symbolic,Strings.HoleThreadSymbolic),new(ThreadHoleRepresentation.Modeled,Strings.HoleThreadModeled)];
    public IReadOnlyList<HoleHeadChoice> Heads {get;}=[new(HoleHead.Plain,Strings.HolePlain),new(HoleHead.Counterbore,Strings.HoleCounterbore),new(HoleHead.Countersink,Strings.HoleCountersink)];
    public IReadOnlyList<HoleFitChoice> Fits {get;}=[new(ClearanceFit.Close,Strings.HoleFitClose),new(ClearanceFit.Normal,Strings.HoleFitNormal),new(ClearanceFit.Loose,Strings.HoleFitLoose)];
    [ObservableProperty] private HoleSourceChoice? selectedSource;
    [ObservableProperty] private HoleFeatureChoice? selectedFeature;
    [ObservableProperty] private HoleDatumChoice? selectedDatum;
    [ObservableProperty] private HoleHead head;
    [ObservableProperty] private ClearanceFit fit=ClearanceFit.Normal;
    [ObservableProperty] private int nominal=3;
    [ObservableProperty] private bool useStandard;
    [ObservableProperty] private bool useThread;
    [ObservableProperty] private int threadNominal=3;
    [ObservableProperty] private ThreadHand threadHand;
    [ObservableProperty] private ThreadHoleRepresentation threadRepresentation;
    [ObservableProperty] private double threadDepth=5;
    [ObservableProperty] private string objectName=Strings.Hole;
    [ObservableProperty] private bool through=true;
    [ObservableProperty] private double diameter=2,depth=6,headDiameter=4,headDepth=2,headAngle=90,u,v;
    [ObservableProperty] private double originX,originY,originZ,rotationX,rotationY,rotationZ;
    [ObservableProperty] private bool isWorking,isStale,isPicking;
    [ObservableProperty] private string status="";
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    public bool IsNew=>SelectedFeature?.Feature is null;
    public bool CanChooseSource=>IsNew&&CanEdit;
    public bool CanSetFrame=>SelectedDatum?.Datum is null;
    public bool CanSetDiameter=>!UseStandard&&!UseThread;
    public bool CanUseStandard=>!UseThread;
    public bool CanUseThread=>!UseStandard;
    public bool CanSetHead=>!UseThread;
    public bool CanSetThreadDepth=>UseThread&&!Through;
    public string ThreadRepresentationHint=>ThreadRepresentation==ThreadHoleRepresentation.Modeled?Strings.HoleThreadModeledHint:Strings.HoleThreadHint;
    public string ThreadDescription=>ThreadNominals.Contains(ThreadNominal)?
        "M"+ThreadNominal+" · P "+MetricThreadHoles.Size(ThreadNominal).PitchMm.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" mm":"";
    public bool IsBlind=>!Through;
    public bool HasHead=>Head!=HoleHead.Plain;
    public bool IsCounterbore=>Head==HoleHead.Counterbore;
    public bool IsCountersink=>Head==HoleHead.Countersink;
    public string SourceDescription=>SelectedFeature?.Feature is {} id?baseline.Snapshot.Features[baseline.Snapshot.Features[id].Inputs.Single()].Name:"";
    public event EventHandler? CloseRequested;
    public HoleEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,FeatureId? feature=null)
    {
        this.document=document;this.kernel=kernel;baseline=document.Session.Capture();generation=document.Session.Generation;
        Sources=baseline.Snapshot.Bodies.Values.Where(b=>b.Producer is {} p&&!baseline.Snapshot.Features[p].IsStale&&!baseline.Snapshot.Features[p].IsSuppressed)
            .Select(b=>new HoleSourceChoice(b.Id,baseline.Snapshot.Definitions[b.PartId].Name+" · "+b.Name)).ToArray();
        Features=[new(null,Strings.HoleNew),..baseline.Snapshot.Features.Values.Where(f=>f.Recipe is HoleRecipe&&!f.IsStale&&!f.IsSuppressed).Select(f=>new HoleFeatureChoice(f.Id,baseline.Snapshot.Definitions[f.PartId].Name+" · "+f.Name))];
        SelectedSource=DefaultSource();SelectedDatum=Datums[0];SelectedFeature=Features.FirstOrDefault(f=>f.Feature==feature)??Features[0];
        document.InvalidatePreview();document.Session.Changed+=OnChanged;document.Detaching+=OnDetached;
    }
    /// <summary>
    /// The source a new feature is offered for: the body selected in the main view if it can be one, else the first of the list
    /// (2026-12-06: before, always the first, whatever was selected).
    /// </summary>
    private HoleSourceChoice? DefaultSource()
    {
        var chosen=document.Selection.Items.Select(item=>item.BodyId).ToHashSet();
        return Sources.FirstOrDefault(s=>chosen.Contains(s.Body))??Sources.FirstOrDefault();
    }
    partial void OnSelectedFeatureChanged(HoleFeatureChoice? value)
    {
        loading=true;
        try
        {
            if(value?.Feature is {} id)
            {
                var f=baseline.Snapshot.Features[id];var r=(HoleRecipe)f.Recipe;SelectedSource=null;ObjectName=f.Name;Head=r.Head;Through=r.Through;Diameter=r.Diameter;Depth=r.Through?6:r.Depth;
                HeadDiameter=r.HeadDiameter==0?r.Diameter*2:r.HeadDiameter;HeadDepth=r.HeadDepth==0?2:r.HeadDepth;HeadAngle=r.HeadAngle==0?90:r.HeadAngle*180/Math.PI;
                U=r.Position.X;V=r.Position.Y;UseStandard=r.Standard is not null;Nominal=r.Standard?.NominalMm??3;Fit=r.Standard?.Fit??ClearanceFit.Normal;RefreshDatums(r.Datum);SelectedDatum=Datums.Single(d=>d.Datum==r.Datum);
                UseThread=r.Thread is not null;ThreadNominal=r.Thread?.NominalMm??3;ThreadHand=r.Thread?.Hand??ThreadHand.Right;
                ThreadRepresentation=r.Thread?.Representation??ThreadHoleRepresentation.Symbolic;
                ThreadDepth=r.Thread is {Through:false} thread?thread.DepthMm:5;
                SetFrame(r.Frame);
            }
            else{ObjectName=Strings.Hole;SelectedSource=DefaultSource();}
        }
        finally{loading=false;Invalidate();Notify();}
    }
    partial void OnSelectedSourceChanged(HoleSourceChoice? value)
    {
        RefreshDatums();
        if(!loading&&value is not null)
        {
            // Only authored box placement supplies a default. Bounds of arbitrary topology do not define entry planes.
            var body=baseline.Snapshot.Bodies[value.Body];
            if(body.Producer is {} id&&baseline.Snapshot.Features[id].Recipe is BoxRecipe box)
            {SetFrame(box.Placement*RigidTransform3d.Translate(0,0,box.Z));U=box.X/2;V=box.Y/2;}
        }
    }
    /// <summary>The datum planes of the part the hole is made in, without the stale ones; a datum that is already chosen stays listed.</summary>
    private void RefreshDatums(Guid? keep=null)
    {
        var doc=baseline.Snapshot;var selected=keep??SelectedDatum?.Datum;
        DefinitionId? part=SelectedFeature?.Feature is {} id?doc.Features[id].PartId:SelectedSource is {} source?doc.Bodies[source.Body].PartId:null;
        HoleDatumChoice[] next=[new(null,Strings.HoleManualFrame),..doc.Datums.Planes.Values.Where(p=>(part is null||p.PartId==part)&&(!p.IsStale||p.Id==selected))
            .Select(p=>new HoleDatumChoice(p.Id,doc.Definitions[p.PartId].Name+" · "+p.Name))];
        if(Datums.SequenceEqual(next))return;
        Datums=next;OnPropertyChanged(nameof(Datums));
        SelectedDatum=Datums.FirstOrDefault(d=>d.Datum==selected)??Datums[0];
    }
    private void SetFrame(RigidTransform3d frame)
    {
        OriginX=PickedFrames.Shown(frame.Translation.X);OriginY=PickedFrames.Shown(frame.Translation.Y);OriginZ=PickedFrames.Shown(frame.Translation.Z);
        var e=frame.Rotation.ToEulerDegrees();RotationX=PickedFrames.Shown(e.X);RotationY=PickedFrames.Shown(e.Y);RotationZ=PickedFrames.Shown(e.Z);
        shownFrame=(frame,FrameInputs);
    }
    /// <summary>The frame of the origin and rotation inputs: the exact one they were set from while they are unchanged.</summary>
    private RigidTransform3d ManualFrame()=>shownFrame is {} shown&&shown.Inputs==FrameInputs?shown.Frame:
        new(new(OriginX,OriginY,OriginZ),Quaterniond.FromEulerDegrees(RotationX,RotationY,RotationZ));
    partial void OnSelectedDatumChanged(HoleDatumChoice? value)
    {if(!loading&&value?.Datum is {} id)SetFrame(baseline.Snapshot.Datums.Planes[id].Frame);}
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(UseStandard) or nameof(Nominal) or nameof(Fit))
            if(!loading&&UseStandard&&Nominals.Contains(Nominal)&&Enum.IsDefined(Fit))Diameter=MetricClearanceHoles.Diameter(new(Nominal,Fit));
        if(e.PropertyName is nameof(UseThread) or nameof(ThreadNominal))
            if(!loading&&UseThread&&ThreadNominals.Contains(ThreadNominal))Diameter=MetricThreadHoles.Size(ThreadNominal).PilotDiameterMm;
        if(e.PropertyName is nameof(SelectedSource) or nameof(SelectedDatum) or nameof(Head) or nameof(Through) or nameof(ObjectName) or nameof(UseStandard) or nameof(Nominal) or nameof(Fit)
            or nameof(Diameter) or nameof(Depth) or nameof(HeadDiameter) or nameof(HeadDepth) or nameof(HeadAngle) or nameof(U) or nameof(V)
            or nameof(OriginX) or nameof(OriginY) or nameof(OriginZ) or nameof(RotationX) or nameof(RotationY) or nameof(RotationZ)
            or nameof(UseThread) or nameof(ThreadNominal) or nameof(ThreadHand) or nameof(ThreadDepth) or nameof(ThreadRepresentation))
        {if(!loading)Invalidate();Notify();}
        else if(e.PropertyName is nameof(IsWorking) or nameof(IsStale))Notify();
    }
    private void Notify()
    {
        foreach(string name in new[]{nameof(CanEdit),nameof(CanConfirm),nameof(IsNew),nameof(CanChooseSource),nameof(CanSetFrame),nameof(CanSetDiameter),nameof(IsBlind),nameof(HasHead),nameof(IsCounterbore),nameof(IsCountersink),nameof(SourceDescription),
            nameof(CanUseStandard),nameof(CanUseThread),nameof(CanSetHead),nameof(CanSetThreadDepth),nameof(ThreadDescription),nameof(ThreadRepresentationHint)})OnPropertyChanged(name);
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();PickPositionCommand.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();prepared?.Dispose();prepared=null;document.SetSketchPreview(null);OnPropertyChanged(nameof(CanConfirm));ConfirmCommand.NotifyCanExecuteChanged();}
    private void OnChanged(object? sender,DocumentChangeSet change){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private ICadDocumentCommand BuildCommand()
    {
        var doc=baseline.Snapshot;FeatureDefinition? edit=SelectedFeature?.Feature is {} id?doc.Features[id]:null;
        var source=edit is null?doc.Bodies.GetValueOrDefault(SelectedSource?.Body??default)??throw new CadValidationException(Strings.HoleSelectSource):null;
        var geometry=edit is null?source!.Geometry:doc.Features[edit.Inputs.Single()].Result;var part=edit?.PartId??source!.PartId;
        var datum=SelectedDatum?.Datum is {} did?doc.Datums.Planes[did]:null;
        if(datum is not null&&datum.PartId!=part)throw new CadValidationException(Strings.HoleSamePart);
        var frame=datum?.Frame??ManualFrame();
        var recipe=new HoleRecipe(geometry,frame,new(U,V),Diameter,Through,Through?0:Depth,Head,HasHead?HeadDiameter:0,
            IsCounterbore?HeadDepth:0,IsCountersink?HeadAngle*Math.PI/180:0,UseStandard?new(Nominal,Fit):null,datum?.Id,datum?.Revision,
            UseThread?MetricThreadHoles.Create(ThreadNominal,ThreadHand,Through,Through?0:ThreadDepth,ThreadRepresentation):null);recipe.Validate();
        return edit is null?new AddHoleCommand(source!.Id,recipe,ObjectName.Trim()):new RecomputeCommand(edit.Id,recipe);
    }
    /// <summary>
    /// Picks the hole position on a planar face of the body in the main view: the face becomes the entry plane (kept when the frame in
    /// use already lies on it) and the clicked point its U/V; the hole is then previewed.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanEdit),AllowConcurrentExecutions=true)] private async Task PickPositionAsync()
    {
        Invalidate();IsPicking=true;Status=Strings.HolePickHint;
        ModelPick? pick;
        try{pick=await document.PickModelAsync(TopologyKind.Face,Strings.HolePickHint);}
        finally{IsPicking=false;}
        if(disposed)return;
        if(pick is null){if(Status==Strings.HolePickHint)Status="";return;}
        try
        {
            if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
            var doc=baseline.Snapshot;HoleSourceChoice? source=null;
            bool drillable=SelectedFeature?.Feature is {} id?doc.Features[id].OutputBodyId==pick.Body:(source=Sources.FirstOrDefault(s=>s.Body==pick.Body)) is not null;
            if(!drillable){Status=Strings.HolePickOtherBody;return;}
            var geometry=await document.ResolveModelPickAsync(pick,closing.Token);
            if(disposed||IsStale)return;
            if(geometry.Kind!=PickedGeometryKind.Plane||pick.LocalPoint is not {} clicked){Status=Strings.HolePickPlanar;return;}
            if(source is not null&&SelectedSource!=source)SelectedSource=source;
            PlaceOn(geometry.Point,geometry.Direction,clicked);
            await PreviewCommand.ExecuteAsync(null);
        }
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
    }
    /// <summary>Puts the hole entry at the clicked point of the plane: on the frame in use when that frame lies on the plane, else on a frame of the plane itself.</summary>
    private void PlaceOn(Vector3d planePoint,Vector3d normal,Vector3d clicked)
    {
        normal=normal.Normalized();var point=clicked-normal*(clicked-planePoint).Dot(normal);
        var frame=SelectedDatum?.Datum is {} id?baseline.Snapshot.Datums.Planes[id].Frame:ManualFrame();
        if(!PickedFrames.IsOnPlane(frame,point,normal))
        {
            frame=PickedFrames.OnPlane(planePoint,normal);
            if(SelectedDatum?.Datum is not null)SelectedDatum=Datums[0];
            SetFrame(frame);
        }
        var local=frame.Inverse().Apply(point);U=PickedFrames.Clicked(local.X);V=PickedFrames.Clicked(local.Y);
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var edit=await UpdateAssociatedSections.PrepareCommandAsync(BuildCommand(),new(baseline.Snapshot,generation,document.Session.Assets,kernel),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){edit.Dispose();return;}
            try{edit.Snapshot.Validate();document.SetSketchPreview(edit.Snapshot);}catch{edit.Dispose();throw;}
            prepared=edit;Status=Strings.ParameterPreviewReady;
        }
        catch(OperationCanceledException){if(!IsStale)Status="";}
        catch(Exception ex){Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Strings.Hole));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception ex){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;if(IsPicking)document.CancelModelPick();closing.Cancel();Invalidate();document.Session.Changed-=OnChanged;document.Detaching-=OnDetached;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickPositionCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();closing.Dispose();}
    }
}
