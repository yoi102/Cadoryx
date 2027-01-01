using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.ViewModels;

public enum FaceFeatureKind { Shell, Draft, SolidOffset, PlanarPushPull, Defeature, OffsetFaces, FaceFillet, FullRound }
public interface IFaceFeatureEditorHost {Task ShowAsync(FaceFeatureEditorViewModel editor);}
public sealed record FaceSourceChoice(FeatureId Feature,BodyId Body,DefinitionId Part,string Label);
public partial class DraftProgramViewModel:ObservableObject
{
    public Guid Id {get;}
    public GuidedFrameViewModel Neutral {get;}=new();
    private ExactTopologySelection face;
    private double? originalAngle;
    public ExactTopologySelection Face=>face;
    public string Label=>Strings.Face+" #"+face.FullTopologyIndex;
    [ObservableProperty] private double angleDegrees,pullX,pullY,pullZ=1;
    [ObservableProperty] private FaceDraftPropagation propagation;
    [ObservableProperty] private Guid? datum,datumRevision;
    public bool CanSetNeutral=>Datum is null;
    public DraftProgramViewModel(DraftFaceProgram value)
    {
        Id=value.Id;face=value.Face;angleDegrees=value.Angle*180/Math.PI;pullX=value.PullDirection.X;pullY=value.PullDirection.Y;pullZ=value.PullDirection.Z;
        propagation=value.Propagation;datum=value.Datum;datumRevision=value.DatumRevision;Neutral.Load(value.NeutralPlane);originalAngle=value.Angle;
    }
    public void ReplaceFace(ExactTopologySelection value){face=value;OnPropertyChanged(nameof(Face));OnPropertyChanged(nameof(Label));}
    partial void OnDatumChanged(Guid? value)=>OnPropertyChanged(nameof(CanSetNeutral));
    partial void OnAngleDegreesChanged(double value)=>originalAngle=null;
    public DraftFaceProgram Value=>new(Id,Face,originalAngle??AngleDegrees*Math.PI/180,Neutral.Value,new(PullX,PullY,PullZ),Propagation,Datum,DatumRevision);
}

/// <summary>Exact, explicit face authoring against one captured source; no geometric rebinding.</summary>
public partial class FaceFeatureEditorViewModel:ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private readonly FeatureId? editing;
    private readonly CadSelectionLevel previousSelectionLevel;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? disposal;
    private bool loading,disposed,committing;
    private DraftProgramViewModel? replacement;
    private ExactTopologySelection? normalFace;
    private Vector3d? confirmedNormal;
    public FaceFeatureKind Kind {get;}
    public bool IsShell=>Kind==FaceFeatureKind.Shell;
    public bool IsDraft=>Kind==FaceFeatureKind.Draft;
    public bool IsOffset=>Kind==FaceFeatureKind.SolidOffset;
    public bool IsPushPull=>Kind==FaceFeatureKind.PlanarPushPull;
    public bool IsDefeature=>Kind==FaceFeatureKind.Defeature;
    /// <summary>Move the selected faces of any surface type along their normals.</summary>
    public bool IsOffsetFaces=>Kind==FaceFeatureKind.OffsetFaces;
    public bool UsesFaceList=>IsShell||IsPushPull||IsDefeature||IsOffsetFaces;
    public bool UsesFaces=>!IsOffset;
    public string Hint=>IsOffset?Strings.SolidOffsetHint:IsPushPull?Strings.FacePushPullHint:IsDefeature?Strings.FaceDefeatureHint:IsOffsetFaces?Strings.FaceOffsetHint:IsShell?Strings.FaceShellHint:
        IsFaceFillet?Strings.FaceFilletHint:IsFullRound?Strings.FullRoundHint:Strings.FacePickHint;
    public string Title=>IsShell?Strings.FaceShell:IsDraft?Strings.FaceDraft:IsOffset?Strings.SolidOffset:IsPushPull?Strings.FacePushPull:IsOffsetFaces?Strings.FaceOffset:
        IsFaceFillet?Strings.FaceFillet:IsFullRound?Strings.FullRoundFillet:Strings.FaceDefeature;
    public string FaceListLabel=>IsShell?Strings.FaceClosingFaces:Strings.FaceEditSelectedFaces;
    public string PlanarNormalLabel=>confirmedNormal is {} n?string.Format(Strings.FaceEditNormal,n.X,n.Y,n.Z):Strings.FaceEditNormalPending;
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanChooseSource=>CanEdit&&editing is null;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    public bool HasCandidate=>prepared is not null;
    public bool IsEditing=>editing is not null;
    public string NeutralDatumLabel=>SelectedProgram?.Datum is {} id&&Snapshot.Datums.Planes.TryGetValue(id,out var plane)?plane.Name:Strings.FaceNoDatum;
    public DocumentSnapshot Snapshot=>baseline.Snapshot;
    public IAssetStore Assets=>document.Session.Assets;
    public CadScene? Scene {get;private set;}
    public ObservableCollection<FaceSourceChoice> Sources {get;}=[];
    public ObservableCollection<ExactTopologySelection> ClosingFaces {get;}=[];
    public ObservableCollection<DraftProgramViewModel> Programs {get;}=[];
    public ObservableCollection<GuidedChoice<Guid>> Datums {get;}=[];
    public IReadOnlyList<GuidedChoice<FaceDraftPropagation>> Propagations {get;}=[new(FaceDraftPropagation.SelectedFaceOnly,Strings.FaceSelectedOnly),new(FaceDraftPropagation.TangentChain,Strings.FaceTangentChain)];
    public IEnumerable<ExactTopologySelection> Faces=>UsesBlendSets?BlendFaces:UsesFaceList?ClosingFaces.Concat(Walls.Select(w=>w.Face)):Programs.Select(p=>p.Face);
    [ObservableProperty] private FaceSourceChoice? selectedSource;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(RemoveFaceCommand))] private ExactTopologySelection? selectedClosingFace;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(RemoveFaceCommand),nameof(ReplaceFaceCommand),nameof(LinkDatumCommand),nameof(DetachDatumCommand))] private DraftProgramViewModel? selectedProgram;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(LinkDatumCommand))] private GuidedChoice<Guid>? selectedDatum;
    [ObservableProperty] private double thickness=1;
    [ObservableProperty] private double offsetDistance=1;
    [ObservableProperty] private double pushPullDistance=1;
    [ObservableProperty] private double faceOffsetDistance=1;
    private ParameterLinkSlot? thicknessLink,offsetDistanceLink,pushPullDistanceLink,faceOffsetDistanceLink;
    public ParameterLinkSlot ThicknessLink=>thicknessLink??=new(Edited);
    public ParameterLinkSlot OffsetDistanceLink=>offsetDistanceLink??=new(Edited);
    public ParameterLinkSlot PushPullDistanceLink=>pushPullDistanceLink??=new(Edited);
    public ParameterLinkSlot FaceOffsetDistanceLink=>faceOffsetDistanceLink??=new(Edited);
    private (ParameterLinkSlot Slot,string Property)[] LinkPairs=>IsShell?[(ThicknessLink,"Thickness")]:IsOffset?[(OffsetDistanceLink,"Distance")]:IsPushPull?[(PushPullDistanceLink,"Distance")]:IsOffsetFaces?[(FaceOffsetDistanceLink,"Distance")]:[];
    [ObservableProperty] private bool outward,isWorking,isStale,isPickingInMainView;
    [ObservableProperty] private string objectName="",status="";
    public event EventHandler? SceneChanged,CloseRequested;

    public FaceFeatureEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,FaceFeatureKind kind,FeatureId? feature=null)
    {
        if(!Enum.IsDefined(kind))throw new ArgumentOutOfRangeException(nameof(kind));
        this.document=document;this.kernel=kernel;Kind=kind;editing=feature;baseline=document.Session.Capture();generation=document.Session.Generation;loading=true;
        try
        {
            var doc=Snapshot;
            if(feature is {} id)
            {
                var existing=doc.Features[id];
                if(existing.IsSuppressed||existing.Inputs.Length!=1||existing.Recipe is not (ShellRecipe or DraftRecipe or SolidOffsetRecipe or PlanarPushPullRecipe or DefeatureRecipe or FaceOffsetRecipe or FaceFilletRecipe or FullRoundFilletRecipe)||
                    IsShell!=(existing.Recipe is ShellRecipe)||IsDraft!=(existing.Recipe is DraftRecipe)||IsOffset!=(existing.Recipe is SolidOffsetRecipe)||
                    IsPushPull!=(existing.Recipe is PlanarPushPullRecipe)||IsDefeature!=(existing.Recipe is DefeatureRecipe)||IsOffsetFaces!=(existing.Recipe is FaceOffsetRecipe)||
                    IsFaceFillet!=(existing.Recipe is FaceFilletRecipe)||IsFullRound!=(existing.Recipe is FullRoundFilletRecipe))throw new CadValidationException(Strings.UnsupportedFeatureEdit);
                var source=doc.Features[existing.Inputs[0]];
                if(source.IsStale||source.IsSuppressed)throw new CadValidationException(Strings.ReferenceStale);
                Sources.Add(new(source.Id,source.OutputBodyId,source.PartId,source.Name));SelectedSource=Sources[0];ObjectName=existing.Name;
                LoadOptions(existing.Recipe);
                if(existing.Recipe is ShellRecipe shell){Thickness=shell.Thickness;Outward=shell.Outward;foreach(var face in shell.ClosingFaces)ClosingFaces.Add(face);}
                else if(existing.Recipe is SolidOffsetRecipe offset)OffsetDistance=offset.Distance;
                else if(existing.Recipe is PlanarPushPullRecipe push){PushPullDistance=push.Distance;ClosingFaces.Add(push.Face);normalFace=push.Face;confirmedNormal=push.OutwardNormal;}
                else if(existing.Recipe is DefeatureRecipe remove)foreach(var face in remove.Faces)ClosingFaces.Add(face);
                else if(existing.Recipe is FaceOffsetRecipe moved){FaceOffsetDistance=moved.Distance;LoadMove(moved.Move);foreach(var face in moved.Faces)ClosingFaces.Add(face);}
                else if(existing.Recipe is FaceFilletRecipe or FullRoundFilletRecipe)LoadBlend(existing.Recipe);
                else foreach(var p in ((DraftRecipe)existing.Recipe).Programs)AddProgram(new(p));
                if(existing.IsStale)Status=Strings.FaceReselectHint;
                else Status="";
                EditorParameterLinks.Reset(doc,id,LinkPairs);
            }
            else
            {
                foreach(var body in doc.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Solid&&b.Producer is not null&&!doc.Layers[b.LayerId].IsLocked&&!doc.ExternalParts.ContainsKey(b.PartId)))
                {
                    var source=doc.Features[body.Producer!.Value];if(!source.IsStale&&!source.IsSuppressed)Sources.Add(new(source.Id,body.Id,body.PartId,doc.Definitions[body.PartId].Name+" · "+body.Name));
                }
                ObjectName=Title;Status="";
                // The selected body, or the only one, is the source already: choosing it from the list was a needless first step (2026-11-30).
                var selected=document.Selection.Items.Select(i=>i.BodyId).ToHashSet();
                // P9 (2026-12-09): the body of the faces selected in the main view comes first, and those faces become the first rows.
                var preselected=document.PreselectedBody(TopologyKind.Face);
                SelectedSource=Sources.FirstOrDefault(s=>s.Body==preselected)??Sources.FirstOrDefault(s=>selected.Contains(s.Body))??(Sources.Count==1?Sources[0]:null);
            }
            ClosingFaces.CollectionChanged+=(_,_)=>{Edited();LoadControlPoints();};Walls.CollectionChanged+=(_,_)=>Edited();Programs.CollectionChanged+=(_,_)=>Edited();HookBlendSets();FillDatums();
            document.InvalidatePreview();document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;document.PreselectionAdded+=OnPreselectionAdded;ShowSource();LoadControlPoints();
            previousSelectionLevel=document.Review.SelectionLevel;
            var preselectedFaces=feature is null?document.PreselectedSubshapes:[];
            // Auto-switch main view to Face selection so faces can be clicked directly in the main 3D view (2027-01-01).
            if(UsesFaces&&previousSelectionLevel!=CadSelectionLevel.Face)document.Review.SelectionLevel=CadSelectionLevel.Face;
            if(preselectedFaces.Length>0)TakePreselection(preselectedFaces);
        }
        catch{if(!document.IsDetached&&UsesFaces&&document.Review.SelectionLevel==CadSelectionLevel.Face)document.Review.SelectionLevel=previousSelectionLevel;baseline.Dispose();throw;}
        finally{loading=false;}
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(Status) or nameof(CanEdit) or nameof(CanChooseSource) or nameof(CanConfirm) or nameof(HasCandidate) or nameof(Faces) or nameof(NeutralDatumLabel) or nameof(PlanarNormalLabel) or nameof(IsPickingInMainView)||IsControlPointNotification(e.PropertyName))return;
        if(e.PropertyName is nameof(IsWorking) or nameof(IsStale)){Notify();return;}
        if(e.PropertyName is nameof(SelectedProgram) or nameof(SelectedClosingFace) or nameof(SelectedWall) or nameof(PicksWalls) or nameof(SelectedDatum) or nameof(SelectedBlendRow) or nameof(ActiveBlendSet))return;
        if(!loading)
        {
            (e.PropertyName switch
            {
                nameof(Thickness)=>thicknessLink,nameof(OffsetDistance)=>offsetDistanceLink,
                nameof(PushPullDistance)=>pushPullDistanceLink,nameof(FaceOffsetDistance)=>faceOffsetDistanceLink,_=>null
            })?.ValueChanged();
        }
        Edited();
    }
    partial void OnSelectedSourceChanged(FaceSourceChoice? value)
    {
        if(loading)return;ClearRows();replacement=null;FillDatums();Edited();
    }
    private void FillDatums()
    {Datums.Clear();SelectedDatum=null;if(SelectedSource is {} source)foreach(var p in Snapshot.Datums.Planes.Values.Where(p=>p.PartId==source.Part))Datums.Add(new(p.Id,p.Name));}
    partial void OnSelectedProgramChanged(DraftProgramViewModel? value)
    {SelectedDatum=Datums.FirstOrDefault(p=>p.Value==value?.Datum);OnPropertyChanged(nameof(NeutralDatumLabel));}
    private void AddProgram(DraftProgramViewModel row){row.PropertyChanged+=OnRowChanged;row.Neutral.Changed+=OnNeutralChanged;Programs.Add(row);}
    private void Unsubscribe(DraftProgramViewModel row){row.PropertyChanged-=OnRowChanged;row.Neutral.Changed-=OnNeutralChanged;}
    private void ClearRows(){foreach(var row in Programs)Unsubscribe(row);Programs.Clear();ClosingFaces.Clear();ClearWalls();ClearBlendSets();SelectedProgram=null;SelectedClosingFace=null;normalFace=null;confirmedNormal=null;OnPropertyChanged(nameof(PlanarNormalLabel));}
    private void OnRowChanged(object? sender,PropertyChangedEventArgs e)=>Edited();
    private void OnNeutralChanged(object? sender,EventArgs e)=>Edited();
    private void Edited(){if(loading)return;Invalidate();Notify();}
    private void Notify()
    {
        foreach(var p in new[]{nameof(CanEdit),nameof(CanChooseSource),nameof(CanConfirm),nameof(HasCandidate),nameof(Faces),nameof(NeutralDatumLabel),nameof(PlanarNormalLabel)})OnPropertyChanged(p);
        foreach(var c in new IRelayCommand[]{PreviewCommand,ConfirmCommand,InspectFaceCommand,RemoveFaceCommand,ClearFacesCommand,ReplaceFaceCommand,RemoveWallCommand,LinkDatumCommand,DetachDatumCommand,PickInMainViewCommand})c.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();var previous=prepared;prepared=null;document.SetSketchPreview(null);ShowSource();previous?.Dispose();}
    public void ShowSource()
    {
        Scene=SelectedSource is {} source?new(Snapshot.Id,Snapshot.StateId,[new(new OccurrencePath(Snapshot.Id,[]),source.Body,Snapshot.Features[source.Feature].Result,RigidTransform3d.Identity,0xFF94B8D8)]):new(Snapshot.Id,Snapshot.StateId,[]);
        SceneChanged?.Invoke(this,EventArgs.Empty);
    }
    public void RejectPick(string message)=>Status=message;
    // A face selected in the main view while the editor is open joins it as a picked one would (2026-12-09).
    // When the main view is showing the previewed result, ignore preselection hits whose topology belongs to the preview rather than the source.
    private void OnPreselectionAdded(object? sender,IReadOnlyList<ModelSubshape> added)
    {
        if(disposed||IsStale||document.PreviewScene is not null)return;
        if(SelectedSource is null&&added.Where(s=>s.Kind==TopologyKind.Face).Select(s=>s.Body).Distinct().ToArray() is [var body]&&Sources.FirstOrDefault(s=>s.Body==body) is {} choice)
            SelectedSource=choice;
        TakePreselection(added);
    }
    private bool CanPickInMainView=>CanEdit&&UsesFaces;
    /// <summary>
    /// Picks faces directly in the main 3D view (2027-01-01): temporarily clears preview so the exact source body is visible, adds each
    /// clicked face (ending after one face for push/pull, or on Esc for multi-face modes), then previews the updated result.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanPickInMainView),AllowConcurrentExecutions=true)] private async Task PickInMainViewAsync()
    {
        if(IsPickingInMainView){document.CancelModelPick();return;}
        Invalidate();IsPickingInMainView=true;Status=Strings.FacePickMainHint;
        try
        {
            while(!disposed&&!IsStale)
            {
                var pick=await document.PickModelAsync(TopologyKind.Face,Strings.FacePickMainHint);
                if(pick is null||disposed||IsStale)break;
                if(SelectedSource is null&&Sources.FirstOrDefault(s=>s.Body==pick.Body) is {} choice)SelectedSource=choice;
                if(SelectedSource?.Body!=pick.Body||document.ExactOf(pick) is not {} exact){Status=Strings.WrongReferenceContext;continue;}
                await PickExactAsync(exact);
                if(IsPushPull)break;
            }
        }
        finally{IsPickingInMainView=false;}
        if(!disposed&&!IsStale)
        {
            if(Faces.Any())await PreviewCommand.ExecuteAsync(null);
            else if(Status==Strings.FacePickMainHint)Status=Hint;
        }
    }
    /// <summary>Main-view faces on the chosen body become rows; a push or pull takes the last of them, a solid offset none.</summary>
    private void TakePreselection(IEnumerable<ModelSubshape> subshapes)
    {
        if(IsOffset)return;
        var faces=subshapes.Where(s=>s.Kind==TopologyKind.Face&&s.Body==SelectedSource?.Body).Select(document.ExactOf).OfType<ExactTopologySelection>().ToArray();
        if(IsPushPull){if(faces.Length>0)_=InspectFaceCommand.ExecuteAsync(faces[^1]);return;}
        foreach(var face in faces)if(!Faces.Contains(face))PickExact(face);
    }
    public Task PickExactAsync(ExactTopologySelection face)
    {if(IsPushPull)return InspectFaceCommand.ExecuteAsync(face);PickExact(face);return Task.CompletedTask;}
    private void ValidatePick(ExactTopologySelection face)
    {
        face.Validate();var source=SelectedSource??throw new CadValidationException(Strings.FaceChooseSource);var result=Snapshot.Features[source.Feature].Result;
        if(face.Kind!=HistoryShapeKind.Face||face.DocumentId!=Snapshot.Id||face.FeatureId!=source.Feature||face.Asset!=result.AssetId||face.Revision!=result.Revision)throw new CadValidationException(Strings.WrongReferenceContext);
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task InspectFaceAsync(ExactTopologySelection face)
    {
        if(!IsPushPull||!CanEdit)return;Invalidate();IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;var source=SelectedSource;
        try
        {
            ValidatePick(face);if(kernel is not IFaceEditResolver resolver)throw new CadMessage("Ui.KernelNoFaceEditResolver","Kernel has no native face-edit resolver.").On(new NotSupportedException("Kernel has no native face-edit resolver."));
            var normal=await resolver.InspectPlanarFaceAsync(Snapshot,face,Assets,cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation||SelectedSource!=source)return;
            loading=true;
            try{ClearRows();ClosingFaces.Add(face);SelectedClosingFace=face;normalFace=face;confirmedNormal=normal;}
            finally{loading=false;}
            Notify();ShowSource();Status=Hint;
        }
        catch(OperationCanceledException){if(!disposed&&!IsStale)Status=Hint;}
        catch(Exception e){if(!disposed&&!IsStale&&!cancel.IsCancellationRequested)Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    public void PickExact(ExactTopologySelection face)
    {
        if(IsOffset)return;
        if(IsPushPull){_=InspectFaceCommand.ExecuteAsync(face);return;}
        if(!CanEdit)return;
        try
        {
            ValidatePick(face);
            if(Faces.Any(f=>f==face&&(!IsDraft||replacement?.Face!=f)))throw new CadValidationException(Strings.FaceDuplicate);
            if(TryPickWall(face)){}
            else if(UsesBlendSets)AddBlendFace(face);
            else if(UsesFaceList){ClosingFaces.Add(face);SelectedClosingFace=face;}
            else if(replacement is {} row){row.ReplaceFace(face);SelectedProgram=row;replacement=null;}
            else{var added=new DraftProgramViewModel(new(Guid.NewGuid(),face,5*Math.PI/180,RigidTransform3d.Identity,new(0,0,1)));AddProgram(added);SelectedProgram=added;}
            Edited();Status=Hint;
        }
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
    }
    private bool CanRemoveFace=>CanEdit&&((UsesFaceList&&SelectedClosingFace is not null)||SelectedProgram is not null||UsesBlendSets&&SelectedBlendRow is not null);
    private bool CanClearFaces=>CanEdit&&(ClosingFaces.Count>0||Programs.Count>0||Walls.Count>0||BlendFaces.Any());
    private bool CanReplaceFace=>CanEdit&&IsDraft&&SelectedProgram is not null;
    private bool CanLinkDatum=>CanEdit&&SelectedProgram is not null&&SelectedDatum is not null;
    private bool CanDetachDatum=>CanEdit&&SelectedProgram is not null;
    [RelayCommand(CanExecute=nameof(CanRemoveFace))] private void RemoveFace()
    {
        if(UsesBlendSets){if(!RemoveBlendFace())return;}
        else if(UsesFaceList&&SelectedClosingFace is {} face){ClosingFaces.Remove(face);if(IsPushPull){normalFace=null;confirmedNormal=null;OnPropertyChanged(nameof(PlanarNormalLabel));}}
        else if(SelectedProgram is {} row){Unsubscribe(row);Programs.Remove(row);if(replacement==row)replacement=null;SelectedProgram=Programs.FirstOrDefault();}
        Edited();
    }
    [RelayCommand(CanExecute=nameof(CanClearFaces))] private void ClearFaces(){ClearRows();replacement=null;Edited();Status=Hint;}
    [RelayCommand(CanExecute=nameof(CanReplaceFace))] private void ReplaceFace()
    {if(IsDraft&&SelectedProgram is {} row){replacement=row;Invalidate();Notify();Status=Strings.FaceReplaceHint;}}
    [RelayCommand(CanExecute=nameof(CanLinkDatum))] private void LinkDatum()
    {
        if(SelectedProgram is not {} row||SelectedDatum is not {} selected)return;var plane=Snapshot.Datums.Planes[selected.Value];
        row.Neutral.Load(plane.Frame);row.Datum=plane.Id;row.DatumRevision=plane.Revision;Edited();
    }
    [RelayCommand(CanExecute=nameof(CanDetachDatum))] private void DetachDatum()
    {if(SelectedProgram is {} row){row.Datum=null;row.DatumRevision=null;Edited();}}
    public GeometryRecipe BuildRecipe()
    {
        var source=SelectedSource??throw new CadValidationException(Strings.FaceChooseSource);var geometry=Snapshot.Features[source.Feature].Result;
        if(IsPushPull&&(ClosingFaces.Count!=1||normalFace!=ClosingFaces[0]||confirmedNormal is null))throw new CadValidationException(Strings.FaceEditNormalPending);
        GeometryRecipe recipe=UsesBlendSets?BuildBlend(geometry):IsOffset?new SolidOffsetRecipe(geometry,OffsetDistance){SharpCorners=SharpCorners,Hollow=Hollow}:
            IsShell?new ShellRecipe(geometry,ClosingFaces.ToImmutableArray(),Thickness,Outward){SharpCorners=SharpCorners,FaceThicknesses=WallThicknesses}:
            IsPushPull?new PlanarPushPullRecipe(geometry,ClosingFaces[0],PushPullDistance,confirmedNormal!.Value):IsOffsetFaces?new FaceOffsetRecipe(geometry,ClosingFaces.ToImmutableArray(),MoveKind is null?FaceOffsetDistance:0){Move=BuildMove()}:IsDefeature?new DefeatureRecipe(geometry,ClosingFaces.ToImmutableArray()):new DraftRecipe(geometry,Programs.Select(p=>p.Value).ToImmutableArray());
        recipe.Validate();if(!IsOffset&&!FaceFeatureRecipes.HasCurrentSource(Snapshot,recipe))throw new CadValidationException(Strings.FaceReselectHint);return recipe;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}
        // Nothing picked yet is not an error: the live preview right after choosing the source said "Parameter error" (2026-11-30).
        if(!IsOffset&&SelectedSource is not null&&!Faces.Any()){Status=Hint;return;}
        IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var recipe=BuildRecipe();ICadDocumentCommand command=IsOffset?
                editing is {} offsetId?new RecomputeCommand(offsetId,recipe):new AddSolidOffsetCommand(SelectedSource!.Body,(SolidOffsetRecipe)recipe,ObjectName.Trim()):
                editing is {} id?new ReselectFaceFeatureCommand(id,recipe):new AddFaceFeatureCommand(SelectedSource!.Body,recipe,ObjectName.Trim());
            command=EditorParameterLinks.Wrap(command,editing,LinkPairs);
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(command,new(Snapshot,generation,Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(cancel.IsCancellationRequested||disposed||IsStale||document.Session.Generation!=generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();var result=editing is {} target?candidate.Snapshot.Features[target]:candidate.Snapshot.Features.Values.Single(f=>!Snapshot.Features.ContainsKey(f.Id));
                if(result.IsStale)throw new CadValidationException(Strings.ReferenceStale);
                // The result is shown in the main view only; this editor's view keeps the source, where faces are picked (2026-12-01).
                document.SetSketchPreview(candidate.Snapshot);
            }
            catch{candidate.Dispose();throw;}
            prepared=candidate;SceneChanged?.Invoke(this,EventArgs.Empty);Status=Strings.ParameterPreviewReady;
        }
        catch(OperationCanceledException){if(!IsStale)Status=Hint;}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}
    }
    [RelayCommand(CanExecute=nameof(CanConfirm))] private async Task ConfirmAsync()
    {
        if(prepared is null)return;IsWorking=true;committing=true;
        var cursor=document.Session.FeatureCursor;
        bool keepsCursor=cursor is not null&&prepared.Snapshot.Features.Count==baseline.Snapshot.Features.Count;
        try{await document.Session.ExecuteAsync(new CommitPreparedDocumentCommand(prepared.Snapshot,generation,Title,cursor,keepsCursor));document.RevealResult();CloseRequested?.Invoke(this,EventArgs.Empty);}
        catch(Exception e){Invalidate();IsStale=true;Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{committing=false;IsWorking=false;}
    }
    [RelayCommand] private void Cancel(){Invalidate();Notify();CloseRequested?.Invoke(this,EventArgs.Empty);}
    private void OnDocumentChanged(object? sender,DocumentChangeSet e){if(!committing){IsStale=true;Invalidate();Status=Strings.Stale;}}
    private void OnDetached(object? sender,EventArgs e){IsStale=true;Invalidate();CloseRequested?.Invoke(this,EventArgs.Empty);}
    public ValueTask DisposeAsync()=>new(disposal??=DisposeCoreAsync());
    private async Task DisposeCoreAsync()
    {
        disposed=true;if(IsPickingInMainView)document.CancelModelPick();StopControlPoints();Invalidate();Notify();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;document.PreselectionAdded-=OnPreselectionAdded;
        if(!document.IsDetached&&UsesFaces&&document.Review.SelectionLevel==CadSelectionLevel.Face&&previousSelectionLevel!=CadSelectionLevel.Face)document.Review.SelectionLevel=previousSelectionLevel;
        foreach(var row in Programs)Unsubscribe(row);
        try{await Task.WhenAll(new[]{InspectFaceCommand.ExecutionTask,PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickInMainViewCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();}
    }
}
