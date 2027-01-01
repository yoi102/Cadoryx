using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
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
/// <summary>Another hole of the feature, shown as its U/V in millimetres in the user's culture (2026-12-14: before, the list showed the record).</summary>
public sealed record HolePositionChoice(Point2d Position,string Label)
{
    public static HolePositionChoice Of(Point2d position)=>new(position,string.Format(CultureInfo.CurrentCulture,Strings.HolePositionFormat,position.X,position.Y));
}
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
    public IReadOnlyList<HoleThreadHandChoice> ThreadHands {get;}=[new(ThreadHand.Right,Strings.HoleThreadRight),new(ThreadHand.Left,Strings.HoleThreadLeft)];
    public IReadOnlyList<HoleThreadRepresentationChoice> ThreadRepresentations {get;}=[new(ThreadHoleRepresentation.Symbolic,Strings.HoleThreadSymbolic),new(ThreadHoleRepresentation.Modeled,Strings.HoleThreadModeled)];
    public IReadOnlyList<HoleHeadChoice> Heads {get;}=[new(HoleHead.Plain,Strings.HolePlain),new(HoleHead.Counterbore,Strings.HoleCounterbore),new(HoleHead.Countersink,Strings.HoleCountersink)];
    public IReadOnlyList<HoleFitChoice> Fits {get;}=[new(ClearanceFit.Close,Strings.HoleFitClose),new(ClearanceFit.Normal,Strings.HoleFitNormal),new(ClearanceFit.Loose,Strings.HoleFitLoose)];
    [ObservableProperty] private HoleSourceChoice? selectedSource;
    [ObservableProperty] private HoleFeatureChoice? selectedFeature;
    [ObservableProperty] private HoleDatumChoice? selectedDatum;
    [ObservableProperty] private HoleHead head;
    [ObservableProperty] private ClearanceFit fit=ClearanceFit.Normal;
    [ObservableProperty] private ThreadHand threadHand;
    [ObservableProperty] private ThreadHoleRepresentation threadRepresentation;
    [ObservableProperty] private double threadDepth=5;
    [ObservableProperty] private string objectName=Strings.Hole;
    [ObservableProperty] private bool through=true;
    [ObservableProperty] private double diameter=2,depth=6,headDiameter=4,headDepth=2,headAngle=90,u,v;
    [ObservableProperty] private double originX,originY,originZ,rotationX,rotationY,rotationZ;
    [ObservableProperty] private bool isWorking,isStale,isPicking;
    [ObservableProperty] private string status="";
    public ObservableCollection<HolePositionChoice> AdditionalPositions {get;}=[];
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(RemoveAdditionalPositionCommand))] private HolePositionChoice? selectedAdditionalPosition;
    public bool HasAdditionalPositions=>AdditionalPositions.Count>0;
    public string AdditionalPositionsSummary=>AdditionalPositions.Count==0?"":string.Format(CultureInfo.CurrentCulture,Strings.HoleAdditionalPositionsSummary,AdditionalPositions.Count,AdditionalPositions.Count+1);
    private ParameterLinkSlot? diameterLink,depthLink,threadDepthLink,uLink,vLink,headDiameterLink,headDepthLink,headAngleLink,slotLengthLink;
    public ParameterLinkSlot DiameterLink=>diameterLink??=new(Invalidate);
    public ParameterLinkSlot DepthLink=>depthLink??=new(Invalidate);
    public ParameterLinkSlot ThreadDepthLink=>threadDepthLink??=new(Invalidate);
    public ParameterLinkSlot ULink=>uLink??=new(Invalidate);
    public ParameterLinkSlot VLink=>vLink??=new(Invalidate);
    public ParameterLinkSlot HeadDiameterLink=>headDiameterLink??=new(Invalidate);
    public ParameterLinkSlot HeadDepthLink=>headDepthLink??=new(Invalidate);
    public ParameterLinkSlot HeadAngleLink=>headAngleLink??=new(Invalidate);
    public ParameterLinkSlot SlotLengthLink=>slotLengthLink??=new(Invalidate);
    private (ParameterLinkSlot Slot,string Property)[] LinkPairs=>[
        (DiameterLink,"Diameter"),(DepthLink,"Depth"),(ThreadDepthLink,"ThreadDepth"),
        (ULink,"U"),(VLink,"V"),(HeadDiameterLink,"HeadDiameter"),(HeadDepthLink,"HeadDepth"),(HeadAngleLink,"HeadAngle"),(SlotLengthLink,"SlotLength")];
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
    public string ThreadDescription=>StandardThreadDescription??"";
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
        Features=[new(null,Strings.HoleNew),..baseline.Snapshot.Features.Values.Where(f=>f.Recipe is HoleRecipe&&!f.IsStale&&!f.IsSuppressed&&document.IsEditableAtCursor(f.Id)).Select(f=>new HoleFeatureChoice(f.Id,baseline.Snapshot.Definitions[f.PartId].Name+" · "+f.Name))];
        SelectedSource=DefaultSource();SelectedDatum=Datums[0];SelectedFeature=Features.FirstOrDefault(f=>f.Feature==feature)??Features[0];
        AdditionalPositions.CollectionChanged+=(_,_)=>{OnPropertyChanged(nameof(HasAdditionalPositions));OnPropertyChanged(nameof(AdditionalPositionsSummary));ClearAdditionalPositionsCommand.NotifyCanExecuteChanged();if(!loading){Invalidate();Notify();}};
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
                U=r.Position.X;V=r.Position.Y;
                AdditionalPositions.Clear();foreach(var p in r.AdditionalPositions)AdditionalPositions.Add(HolePositionChoice.Of(p));
                RefreshDatums(r.Datum);SelectedDatum=Datums.Single(d=>d.Datum==r.Datum);
                LoadStandards(r);ThreadHand=r.Thread?.Hand??ThreadHand.Right;
                ThreadRepresentation=r.Thread?.Representation??ThreadHoleRepresentation.Symbolic;
                ThreadDepth=r.Thread is {Through:false} thread?thread.DepthMm:5;
                SetFrame(r.Frame);
                EditorParameterLinks.Reset(baseline.Snapshot,id,LinkPairs);
            }
            else{ObjectName=Strings.Hole;AdditionalPositions.Clear();SelectedSource=DefaultSource();EditorParameterLinks.Reset(baseline.Snapshot,null,LinkPairs);}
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
        ApplyStandards(e.PropertyName);
        if(e.PropertyName is nameof(SelectedSource) or nameof(SelectedDatum) or nameof(Head) or nameof(Through) or nameof(ObjectName) or nameof(UseStandard) or nameof(Nominal) or nameof(Fit)
            or nameof(Diameter) or nameof(Depth) or nameof(HeadDiameter) or nameof(HeadDepth) or nameof(HeadAngle) or nameof(U) or nameof(V)
            or nameof(OriginX) or nameof(OriginY) or nameof(OriginZ) or nameof(RotationX) or nameof(RotationY) or nameof(RotationZ)
            or nameof(UseThread) or nameof(ThreadNominal) or nameof(ThreadHand) or nameof(ThreadDepth) or nameof(ThreadRepresentation)||StandardProperties.Contains(e.PropertyName))
        {
            if(!loading)
            {
                (e.PropertyName switch
                {
                    nameof(Diameter)=>diameterLink,nameof(Depth)=>depthLink,nameof(ThreadDepth)=>threadDepthLink,
                    nameof(U)=>uLink,nameof(V)=>vLink,nameof(HeadDiameter)=>headDiameterLink,nameof(HeadDepth)=>headDepthLink,
                    nameof(HeadAngle)=>headAngleLink,nameof(SlotLength)=>slotLengthLink,_=>null
                })?.ValueChanged();
                Invalidate();
            }
            Notify();
        }
        else if(e.PropertyName is nameof(IsWorking) or nameof(IsStale))Notify();
    }
    private void Notify()
    {
        foreach(string name in (string[])[nameof(CanEdit),nameof(CanConfirm),nameof(IsNew),nameof(CanChooseSource),nameof(CanSetFrame),nameof(CanSetDiameter),nameof(IsBlind),nameof(HasHead),nameof(IsCounterbore),nameof(IsCountersink),nameof(SourceDescription),
            nameof(CanUseStandard),nameof(CanUseThread),nameof(CanSetHead),nameof(CanSetThreadDepth),nameof(ThreadDescription),nameof(ThreadRepresentationHint),..StandardStates])OnPropertyChanged(name);
        PreviewCommand.NotifyCanExecuteChanged();ConfirmCommand.NotifyCanExecuteChanged();PickPositionCommand.NotifyCanExecuteChanged();
        AddPositionCommand.NotifyCanExecuteChanged();RemoveAdditionalPositionCommand.NotifyCanExecuteChanged();ClearAdditionalPositionsCommand.NotifyCanExecuteChanged();ImportSketchPointsCommand.NotifyCanExecuteChanged();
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
            IsCounterbore?HeadDepth:0,IsCountersink?HeadAngle*Math.PI/180:0,null,datum?.Id,datum?.Revision){AdditionalPositions=[..AdditionalPositions.Select(p=>p.Position)]};
        recipe=WithStandards(recipe);recipe.Validate();
        ICadDocumentCommand cmd=edit is null?new AddHoleCommand(source!.Id,recipe,ObjectName.Trim()):new RecomputeCommand(edit.Id,recipe);
        return EditorParameterLinks.Wrap(cmd,edit?.Id,LinkPairs);
    }
    private bool CanRemoveAdditionalPosition=>CanEdit&&SelectedAdditionalPosition is not null;
    private bool CanClearAdditionalPositions=>CanEdit&&AdditionalPositions.Count>0;
    /// <summary>The frame the hole is drilled from: the chosen datum plane's, else the one of the origin and rotation inputs.</summary>
    private RigidTransform3d CurrentFrame()=>SelectedDatum?.Datum is {} id?baseline.Snapshot.Datums.Planes[id].Frame:ManualFrame();
    /// <summary>Whether a hole at <paramref name="position"/> would stand where one already is (a hole feature cannot drill one place twice).</summary>
    private static bool Taken(Point2d position,Point2d main,IEnumerable<Point2d> others)=>
        double.Hypot(position.X-main.X,position.Y-main.Y)<1e-4||others.Any(p=>double.Hypot(p.X-position.X,p.Y-position.Y)<1e-4);
    /// <summary>
    /// Another hole of the feature, picked on the entry plane in the main view; the hole is then previewed. 2026-12-14 audit: the button
    /// added the main position again, a hole on top of the first one, which no hole feature allows. A pick off the entry plane, or on a
    /// place that already has a hole, is refused with a word on the status line.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanEdit),AllowConcurrentExecutions=true)] private async Task AddPositionAsync()
    {
        Invalidate();IsPicking=true;Status=Strings.HoleAddPositionHint;
        ModelPick? pick;
        try{pick=await document.PickModelAsync(TopologyKind.Face,Strings.HoleAddPositionHint);}
        finally{IsPicking=false;}
        if(disposed)return;
        if(pick is null){if(Status==Strings.HoleAddPositionHint)Status="";return;}
        try
        {
            if(IsStale||document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
            var doc=baseline.Snapshot;
            bool drillable=SelectedFeature?.Feature is {} id?doc.Features[id].OutputBodyId==pick.Body:SelectedSource?.Body==pick.Body;
            if(!drillable){Status=Strings.HolePickOtherBody;return;}
            var geometry=await document.ResolveModelPickAsync(pick,closing.Token);
            if(disposed||IsStale)return;
            if(geometry.Kind!=PickedGeometryKind.Plane||pick.LocalPoint is not {} clicked){Status=Strings.HolePickPlanar;return;}
            var normal=geometry.Direction.Normalized();var point=clicked-normal*(clicked-geometry.Point).Dot(normal);
            var frame=CurrentFrame();
            if(!PickedFrames.IsOnPlane(frame,point,normal)){Status=Strings.HoleAddPositionOffPlane;return;}
            var local=frame.Inverse().Apply(point);
            var added=new Point2d(PickedFrames.Clicked(local.X,document.SnapToGrid,document.GridSpacingMm),PickedFrames.Clicked(local.Y,document.SnapToGrid,document.GridSpacingMm));
            if(Taken(added,new(U,V),AdditionalPositions.Select(p=>p.Position))){Status=Strings.HoleAddPositionTaken;return;}
            AdditionalPositions.Add(HolePositionChoice.Of(added));
            await PreviewCommand.ExecuteAsync(null);
        }
        catch(Exception ex){if(!disposed)Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
    }
    [RelayCommand(CanExecute=nameof(CanRemoveAdditionalPosition))] private void RemoveAdditionalPosition()
    {if(SelectedAdditionalPosition is {} p)AdditionalPositions.Remove(p);}
    [RelayCommand(CanExecute=nameof(CanClearAdditionalPositions))] private void ClearAdditionalPositions()=>AdditionalPositions.Clear();
    /// <summary>Imports sketch points and circle centres from sketches on the active part lying on this hole's entry plane.</summary>
    [RelayCommand(CanExecute=nameof(CanEdit))] private void ImportSketchPoints()
    {
        var doc=baseline.Snapshot;
        var part=SelectedFeature?.Feature is {} id?doc.Features[id].PartId:SelectedSource is {} src?doc.Bodies[src.Body].PartId:(DefinitionId?)null;
        if(part is not {} owner)return;
        var frame=CurrentFrame();
        var normal=frame.Rotation.Rotate(Vector3d.UnitZ);
        var found=new List<Point2d>();
        foreach(var sk in doc.Sketches.Values.Where(s=>s.PartId==owner))
        {
            var skNormal=sk.Plane.Rotation.Rotate(Vector3d.UnitZ);
            if(Math.Abs(Math.Abs(skNormal.Dot(normal))-1)>1e-4)continue;
            if(Math.Abs((sk.Plane.Translation-frame.Translation).Dot(normal))>1e-3)continue;
            // Prefer standalone construction/center points or circle centres; fallback to all sketch points.
            var candidates=sk.Circles.Select(c=>sk.Points.FirstOrDefault(p=>p.Id==c.Center)).Where(p=>p is not null).Select(p=>p!.Position).ToList();
            if(candidates.Count==0)candidates=[..sk.Points.Select(p=>p.Position)];
            foreach(var p2 in candidates)
            {
                var world=sk.Plane.Apply(new(p2.X,p2.Y,0));
                var local=frame.Inverse().Apply(world);
                var uv=new Point2d(PickedFrames.Clicked(local.X),PickedFrames.Clicked(local.Y));
                if(!found.Any(e=>double.Hypot(e.X-uv.X,e.Y-uv.Y)<1e-4))found.Add(uv);
            }
        }
        if(found.Count==0){Status=Strings.HoleSketchPointsNone;return;}
        loading=true;
        try
        {
            U=found[0].X;V=found[0].Y;
            AdditionalPositions.Clear();
            foreach(var extra in found.Skip(1))AdditionalPositions.Add(HolePositionChoice.Of(extra));
        }
        finally{loading=false;Invalidate();Notify();}
        Status=string.Format(CultureInfo.CurrentCulture,Strings.HoleSketchPointsImported,found.Count);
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
        var frame=CurrentFrame();
        if(!PickedFrames.IsOnPlane(frame,point,normal))
        {
            var from=frame;var fromMain=new Point2d(U,V);
            frame=PickedFrames.OnPlane(planePoint,normal);
            if(SelectedDatum?.Datum is not null)SelectedDatum=Datums[0];
            SetFrame(frame);
            var at=frame.Inverse().Apply(point);
            MoveAdditionalPositions(from,frame,fromMain,new(PickedFrames.Clicked(at.X),PickedFrames.Clicked(at.Y)));
        }
        var local=frame.Inverse().Apply(point);
        U=PickedFrames.Clicked(local.X,document.SnapToGrid,document.GridSpacingMm);V=PickedFrames.Clicked(local.Y,document.SnapToGrid,document.GridSpacingMm);
    }
    /// <summary>
    /// The other holes when a pick moves the entry plane to another face (2026-12-14 audit: their U/V stayed as numbers on the new frame,
    /// so they landed anywhere). On a parallel face each hole stays where it was, seen along the drilling direction, as it does when the
    /// pick keeps the frame; on a face at an angle they keep their places around the first hole. A hole that would fall on another is
    /// left out. A datum plane chosen in the list is a frame of its own: the holes keep their U/V on it, the first one as well.
    /// </summary>
    private void MoveAdditionalPositions(RigidTransform3d from,RigidTransform3d to,Point2d fromMain,Point2d toMain)
    {
        if(AdditionalPositions.Count==0)return;
        bool parallel=Math.Abs(from.Rotation.Rotate(Vector3d.UnitZ).Dot(to.Rotation.Rotate(Vector3d.UnitZ)))>1-1e-9;
        var inverse=to.Inverse();var moved=new List<Point2d>();
        foreach(var p in AdditionalPositions.Select(c=>c.Position))
        {
            Point2d next;
            if(parallel){var local=inverse.Apply(from.Apply(new(p.X,p.Y,0)));next=new(PickedFrames.Clicked(local.X),PickedFrames.Clicked(local.Y));}
            else next=new(PickedFrames.Clicked(toMain.X+p.X-fromMain.X),PickedFrames.Clicked(toMain.Y+p.Y-fromMain.Y));
            if(!Taken(next,toMain,moved))moved.Add(next);
        }
        loading=true;
        try{AdditionalPositions.Clear();foreach(var p in moved)AdditionalPositions.Add(HolePositionChoice.Of(p));}
        finally{loading=false;}
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var edit=await UpdateAssociatedSections.PrepareCommandAsync(BuildCommand(),new(baseline.Snapshot,generation,document.Session.Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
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
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Strings.Hole,cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception ex){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(ex));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;if(IsPicking)document.CancelModelPick();closing.Cancel();Invalidate();document.Session.Changed-=OnChanged;document.Detaching-=OnDetached;
        try{await Task.WhenAll(new[]{PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickPositionCommand.ExecutionTask,AddPositionCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();closing.Dispose();}
    }
}
