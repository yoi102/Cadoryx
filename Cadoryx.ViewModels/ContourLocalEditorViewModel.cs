using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Commands.Features;

namespace Cadoryx.ViewModels;

public interface IContourLocalEditorHost {Task ShowAsync(ContourLocalEditorViewModel editor);}
public partial class ContourLocalEditorViewModel:ObservableObject,IAsyncDisposable
{
    private readonly CadDocumentViewModel document;
    private readonly IGeometryKernel kernel;
    private readonly IContourLocalResolver resolver;
    private readonly DocumentCapture baseline;
    private readonly long generation;
    private readonly FeatureId? editing;
    private readonly CadSelectionLevel previousSelectionLevel;
    private PreparedDocumentEdit? prepared;
    private CancellationTokenSource? cancellation;
    private Task? selectionTask,disposal;
    private bool loading,disposed,committing,propagating;
    private ContourProgramViewModel? replacement;
    private ExactTopologySelection? pendingSeed;
    public LocalFeatureOperation Operation{get;}
    public bool IsFillet=>Operation==LocalFeatureOperation.Fillet;
    public bool IsChamfer=>!IsFillet;
    public string Title=>IsFillet?Strings.ContourFillet:Strings.ContourChamfer;
    public string Hint=>WantsSupportFace?Strings.ContourPickSupport:Strings.ContourPickSeed;
    public bool CanEdit=>!disposed&&!IsWorking&&!IsStale;
    public bool CanChooseSource=>CanEdit&&editing is null;
    public bool CanConfirm=>CanEdit&&prepared is not null;
    public bool HasCandidate=>prepared is not null;
    public DocumentSnapshot Snapshot=>baseline.Snapshot;
    public IAssetStore Assets=>document.Session.Assets;
    public CadScene? Scene{get;private set;}
    public Task? SelectionTask=>selectionTask;
    public ObservableCollection<FaceSourceChoice> Sources{get;}=[];
    public ObservableCollection<ContourProgramViewModel> Programs{get;}=[];
    public IReadOnlyList<GuidedChoice<ContourLawKind>> Laws{get;}=[new(ContourLawKind.Constant,Strings.ContourConstant),new(ContourLawKind.Linear,Strings.ContourLinear),new(ContourLawKind.Smooth,Strings.ContourSmooth),new(ContourLawKind.Sampled,Strings.ContourSampled),new(ContourLawKind.Spline,Strings.ContourSpline)];
    public IEnumerable<ExactTopologySelection> Highlights=>Programs.Where(p=>SelectedSource is {} s&&p.Seed.Revision==Snapshot.Features[s.Feature].Result.Revision)
        .SelectMany(p=>p.Chain.Members.Select(m=>p.Seed with{FullTopologyIndex=m.EdgeIndex}));
    [ObservableProperty] private FaceSourceChoice? selectedSource;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(RemoveProgramCommand),nameof(ReselectProgramCommand),nameof(MoveProgramUpCommand),nameof(MoveProgramDownCommand),nameof(ApplyToAllCommand))] private ContourProgramViewModel? selectedProgram;
    [ObservableProperty] private bool uniformRadius=true;
    [ObservableProperty] private bool isWorking,isStale,wantsSupportFace,isPickingInMainView;
    [ObservableProperty] private string objectName="",status="";
    public event EventHandler? SceneChanged,CloseRequested;
    public ContourLocalEditorViewModel(CadDocumentViewModel document,IGeometryKernel kernel,LocalFeatureOperation operation,FeatureId? feature=null)
    {
        if(!Enum.IsDefined(operation))throw new ArgumentOutOfRangeException(nameof(operation));
        this.document=document;this.kernel=kernel;resolver=kernel as IContourLocalResolver??throw new NotSupportedException(Strings.UnsupportedFeatureEdit);
        Operation=operation;editing=feature;generation=document.Session.Generation;baseline=document.Session.Capture();loading=true;
        try
        {
            if(feature is {} id)
            {
                var f=Snapshot.Features[id];if(f.Recipe is not ContourLocalRecipe recipe||recipe.Operation!=operation||f.IsSuppressed||f.Inputs.Length!=1)throw new CadValidationException(Strings.UnsupportedFeatureEdit);
                var source=Snapshot.Features[f.Inputs[0]];if(source.IsStale||source.IsSuppressed)throw new CadValidationException(Strings.ReferenceStale);
                Sources.Add(new(source.Id,source.OutputBodyId,source.PartId,source.Name));SelectedSource=Sources[0];ObjectName=f.Name;
                foreach(var p in recipe.Programs)
                {
                    var vm=new ContourProgramViewModel(p);
                    vm.RadiusLink.Reset(ParameterLinks.DrivenBy(Snapshot,ParameterTarget.Feature(id,ContourParameterTargets.Property(p.Id,"Radius"))));
                    vm.DistanceLink.Reset(ParameterLinks.DrivenBy(Snapshot,ParameterTarget.Feature(id,ContourParameterTargets.Property(p.Id,"Distance"))));
                    AddProgram(vm);
                }
                SelectedProgram=Programs.FirstOrDefault();
                UniformRadius=IsFillet?Programs.Select(p=>p.Radius).Distinct().Count()<=1:Programs.Select(p=>p.Distance).Distinct().Count()<=1;
                Status=f.IsStale?Strings.ContourReselectHint:"";
            }
            else
            {
                foreach(var body in Snapshot.Bodies.Values.Where(b=>b.Geometry.Kind==BodyKind.Solid&&b.Producer is not null&&!Snapshot.Layers[b.LayerId].IsLocked&&!Snapshot.ExternalParts.ContainsKey(b.PartId)))
                {var source=Snapshot.Features[body.Producer!.Value];if(!source.IsStale&&!source.IsSuppressed)Sources.Add(new(source.Id,body.Id,body.PartId,Snapshot.Definitions[body.PartId].Name+" · "+body.Name));}
                ObjectName=Title;Status="";
            // The selected body, or the only one, is the source already (2026-11-30).
            var selected=document.Selection.Items.Select(i=>i.BodyId).ToHashSet();
            // P9 (2026-12-09): the body of the edges selected in the main view comes first, and those edges become the first rows.
            var preselected=document.PreselectedBody(TopologyKind.Edge);
            SelectedSource=Sources.FirstOrDefault(s=>s.Body==preselected)??Sources.FirstOrDefault(s=>selected.Contains(s.Body))??(Sources.Count==1?Sources[0]:null);
            }
            document.InvalidatePreview();document.Session.Changed+=OnDocumentChanged;document.Detaching+=OnDetached;document.PreselectionAdded+=OnPreselectionAdded;ShowSource();
            previousSelectionLevel=document.Review.SelectionLevel;
            var preselectedEdges=feature is null?document.PreselectedSubshapes:[];
            // Auto-switch main view to Edge selection so edges can be clicked directly in the main 3D view (2027-01-01).
            if(previousSelectionLevel!=CadSelectionLevel.Edge)document.Review.SelectionLevel=CadSelectionLevel.Edge;
            if(preselectedEdges.Length>0)selectionTask=SeedAsync(null,preselectedEdges);
        }
        catch{if(!document.IsDetached&&document.Review.SelectionLevel==CadSelectionLevel.Edge)document.Review.SelectionLevel=previousSelectionLevel;foreach(var row in Programs)row.Dispose();baseline.Dispose();throw;}
        finally{loading=false;}
    }
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if(e.PropertyName is nameof(Status) or nameof(CanEdit) or nameof(CanChooseSource) or nameof(CanConfirm) or nameof(HasCandidate) or nameof(Highlights) or nameof(Hint) or nameof(SelectedProgram) or nameof(UniformRadius) or nameof(IsPickingInMainView))return;
        if(e.PropertyName is nameof(IsWorking) or nameof(IsStale)){Notify();return;}
        if(e.PropertyName==nameof(WantsSupportFace)){OnPropertyChanged(nameof(Hint));ClearProgramsCommand.NotifyCanExecuteChanged();SceneChanged?.Invoke(this,EventArgs.Empty);return;}
        Edited();
    }
    partial void OnSelectedSourceChanged(FaceSourceChoice? value)
    {if(loading)return;ClearRows();replacement=null;pendingSeed=null;WantsSupportFace=false;Edited();}
    private void AddProgram(ContourProgramViewModel row){row.Changed+=OnRowChanged;Programs.Add(row);}
    private void ClearRows(){foreach(var row in Programs){row.Changed-=OnRowChanged;row.Dispose();}Programs.Clear();SelectedProgram=null;}
    /// <summary>
    /// With a uniform size, the radius of a constant fillet row, or the distance of a chamfer row, goes to the other rows together with
    /// its parameter link. 2026-12-14 audit: the value alone went over, which took the other rows' links away, and a chamfer's second
    /// distance went over too, though the uniform size is the (first) distance only, as when the editor opens.
    /// </summary>
    private void OnRowChanged(object? sender,EventArgs e)
    {
        if(!loading&&!propagating&&UniformRadius&&sender is ContourProgramViewModel changed&&Programs.Count>1)
        {
            propagating=true;
            try
            {
                foreach(var other in Programs)
                {
                    if(ReferenceEquals(other,changed))continue;
                    if(IsFillet&&changed.LawKind==ContourLawKind.Constant&&other.LawKind==ContourLawKind.Constant)
                    {
                        if(other.Radius!=changed.Radius){other.Radius=changed.Radius;other.RadiusLink.Follow(changed.RadiusLink);}
                        else if(changed.RadiusLink.Changed&&other.RadiusLink.Link!=changed.RadiusLink.Link)other.RadiusLink.Follow(changed.RadiusLink);
                    }
                    else if(IsChamfer)
                    {
                        if(other.Distance!=changed.Distance){other.Distance=changed.Distance;other.DistanceLink.Follow(changed.DistanceLink);}
                        else if(changed.DistanceLink.Changed&&other.DistanceLink.Link!=changed.DistanceLink.Link)other.DistanceLink.Follow(changed.DistanceLink);
                    }
                }
            }
            finally{propagating=false;}
        }
        Edited();
    }
    private void Edited(){if(loading)return;Invalidate();Notify();}
    private void Notify()
    {
        foreach(string p in new[]{nameof(CanEdit),nameof(CanChooseSource),nameof(CanConfirm),nameof(HasCandidate),nameof(Highlights)})OnPropertyChanged(p);
        foreach(var c in new IRelayCommand[]{PreviewCommand,ConfirmCommand,RemoveProgramCommand,ClearProgramsCommand,ReselectProgramCommand,MoveProgramUpCommand,MoveProgramDownCommand,ApplyToAllCommand,PickInMainViewCommand})c.NotifyCanExecuteChanged();
    }
    private void Invalidate(){cancellation?.Cancel();var previous=prepared;prepared=null;document.SetSketchPreview(null);ShowSource();previous?.Dispose();}
    public void ShowSource()
    {Scene=SelectedSource is {} source?new(Snapshot.Id,Snapshot.StateId,[new(new OccurrencePath(Snapshot.Id,[]),source.Body,Snapshot.Features[source.Feature].Result,RigidTransform3d.Identity,0xFF94B8D8)]):new(Snapshot.Id,Snapshot.StateId,[]);SceneChanged?.Invoke(this,EventArgs.Empty);}
    public void RejectPick(string message)=>Status=message;
    // An edge selected in the main view while the editor is open joins it as a picked one would (2026-12-09).
    // When the main view is showing the previewed result, ignore preselection hits whose topology belongs to the preview rather than the source.
    private void OnPreselectionAdded(object? sender,IReadOnlyList<ModelSubshape> added)
    {
        if(disposed||IsStale||document.PreviewScene is not null)return;
        if(SelectedSource is null&&added.Where(s=>s.Kind==TopologyKind.Edge).Select(s=>s.Body).Distinct().ToArray() is [var body]&&Sources.FirstOrDefault(s=>s.Body==body) is {} choice)
            SelectedSource=choice;
        selectionTask=SeedAsync(selectionTask,added);
    }
    /// <summary>
    /// Picks edges directly in the main 3D view (2027-01-01): temporarily clears preview so the exact source body is visible, loops until Esc
    /// adding each clicked edge (and for chamfers, automatically its adjacent support face), then previews the updated result.
    /// </summary>
    [RelayCommand(CanExecute=nameof(CanEdit),AllowConcurrentExecutions=true)] private async Task PickInMainViewAsync()
    {
        if(IsPickingInMainView){document.CancelModelPick();return;}
        Invalidate();IsPickingInMainView=true;Status=Strings.ContourPickMainHint;
        try
        {
            while(!disposed&&!IsStale)
            {
                var pick=await document.PickModelAsync(TopologyKind.Edge,Strings.ContourPickMainHint);
                if(pick is null||disposed||IsStale)break;
                if(SelectedSource is null&&Sources.FirstOrDefault(s=>s.Body==pick.Body) is {} choice)SelectedSource=choice;
                if(SelectedSource?.Body!=pick.Body||document.ExactOf(pick) is not {} exact){Status=Strings.WrongReferenceContext;continue;}
                if(Programs.Any(p=>p.Chain.Members.Any(m=>m.EdgeIndex==exact.FullTopologyIndex)))continue;
                replacement=null;pendingSeed=null;WantsSupportFace=false;
                if(!IsChamfer){await PickCoreAsync(exact);continue;}
                var support=document.AdjacentFaceOf(pick);
                await PickCoreAsync(exact);
                if(WantsSupportFace&&support is not null)await PickCoreAsync(support);
            }
        }
        finally{IsPickingInMainView=false;}
        if(!disposed&&!IsStale)
        {
            if(Programs.Count>0&&!WantsSupportFace)await PreviewCommand.ExecuteAsync(null);
            else if(Status==Strings.ContourPickMainHint)Status=Hint;
        }
    }
    /// <summary>Main-view edges on the chosen body become rows, one after the other; a chamfer takes a face next to each edge as its support.</summary>
    private async Task SeedAsync(Task? before,IEnumerable<ModelSubshape> subshapes)
    {
        if(before is not null)try{await before;}catch{}
        foreach(var edge in subshapes.Where(s=>s.Kind==TopologyKind.Edge&&s.Body==SelectedSource?.Body).ToArray())
        {
            if(!CanEdit||document.ExactOf(edge) is not {} exact)return;
            if(Programs.Any(p=>p.Chain.Members.Any(m=>m.EdgeIndex==exact.FullTopologyIndex)))continue;
            replacement=null;pendingSeed=null;WantsSupportFace=false;
            if(!IsChamfer){await PickCoreAsync(exact);continue;}
            if(document.AdjacentFaceOf(edge) is not {} support)continue;
            await PickCoreAsync(exact);if(WantsSupportFace)await PickCoreAsync(support);
        }
    }
    public Task PickExactAsync(ExactTopologySelection pick)
    {if(!CanEdit)return Task.CompletedTask;return selectionTask=PickCoreAsync(pick);}
    private async Task PickCoreAsync(ExactTopologySelection pick)
    {
        // A pick after a preview changes the input, so the preview goes, as with any other change.
        if(!CanEdit)return;if(HasCandidate)Invalidate();CancellationTokenSource? cancel=null;
        try
        {
            pick.Validate();var source=SelectedSource??throw new CadValidationException(Strings.FaceChooseSource);var geometry=Snapshot.Features[source.Feature].Result;
            if(pick.DocumentId!=Snapshot.Id||pick.FeatureId!=source.Feature||pick.Revision!=geometry.Revision||pick.Asset!=geometry.AssetId||
                pick.Kind!=(WantsSupportFace?HistoryShapeKind.Face:HistoryShapeKind.Edge))throw new CadValidationException(Strings.WrongReferenceContext);
            if(IsChamfer&&!WantsSupportFace){pendingSeed=pick;WantsSupportFace=true;Status=Hint;return;}
            var seed=WantsSupportFace?pendingSeed!:pick;var support=WantsSupportFace?pick:null;
            IsWorking=true;cancel=new();cancellation=cancel;
            var chain=await resolver.DiscoverContourAsync(Snapshot,seed,Operation,support,Assets,cancel.Token);
            if(disposed||cancel.IsCancellationRequested||IsStale||document.Session.Generation!=generation)return;
            if(Programs.Any(p=>p!=replacement&&p.Chain.Members.Any(m=>chain.Members.Any(c=>c.EdgeIndex==m.EdgeIndex))))throw new CadValidationException(Strings.ContourOverlap);
            // Discovery has finished; applying the row must not cancel its own operation.
            cancellation=null;pendingSeed=null;WantsSupportFace=false;
            if(replacement is {} row){row.Reselect(seed,support,chain);SelectedProgram=row;replacement=null;}
            else
            {
                // A further edge takes the radius or distance of the row that was chosen last (2026-12-06: each new row started at 1,
                // so four edges rounded alike meant typing the radius four times).
                double radius=SelectedProgram is {LawKind:ContourLawKind.Constant} last?last.Radius:1,distance=SelectedProgram?.Distance??1;
                var added=new ContourProgramViewModel(new(Guid.NewGuid(),seed,chain,IsFillet?new ConstantContourRadius(radius):null,support,IsChamfer?distance:null));
                AddProgram(added);SelectedProgram=added;
            }
            Edited();Status=Hint;
        }
        catch(OperationCanceledException){if(!IsStale)Status=Hint;}
        catch(Exception e){Status=string.Format(Strings.ParameterError,CadMessageText.Of(e));}
        finally{if(cancel is not null){IsWorking=false;cancel.Dispose();if(ReferenceEquals(cancellation,cancel))cancellation=null;}}
    }
    private bool CanUseSelectedProgram=>CanEdit&&SelectedProgram is not null;
    private bool CanApplyToAll=>CanEdit&&SelectedProgram is not null&&Programs.Count>1;
    // A pending chamfer seed is cleared too.
    private bool CanClearPrograms=>CanEdit&&(Programs.Count>0||WantsSupportFace);
    private bool CanMoveProgramUp=>CanEdit&&SelectedProgram is {} p&&Programs.IndexOf(p)>0;
    private bool CanMoveProgramDown=>CanEdit&&SelectedProgram is {} p&&Programs.IndexOf(p) is var i&&i>=0&&i<Programs.Count-1;
    [RelayCommand(CanExecute=nameof(CanApplyToAll))] private void ApplyToAll()
    {
        if(SelectedProgram is not {} src)return;
        propagating=true;
        try
        {
            foreach(var other in Programs)
            {
                if(ReferenceEquals(other,src))continue;
                // The parameter link goes with the value (2026-12-14 audit).
                if(IsFillet&&src.LawKind==ContourLawKind.Constant){other.LawKind=ContourLawKind.Constant;other.Radius=src.Radius;other.RadiusLink.Follow(src.RadiusLink);}
                else if(IsChamfer){other.Distance=src.Distance;other.DistanceLink.Follow(src.DistanceLink);other.UseSecondDistance=src.UseSecondDistance;other.SecondDistance=src.SecondDistance;}
            }
        }
        finally{propagating=false;}
        Edited();
    }
    [RelayCommand(CanExecute=nameof(CanUseSelectedProgram))] private void RemoveProgram()
    {if(SelectedProgram is {} row){row.Changed-=OnRowChanged;row.Dispose();Programs.Remove(row);if(replacement==row){replacement=null;pendingSeed=null;WantsSupportFace=false;}SelectedProgram=Programs.FirstOrDefault();Edited();}}
    [RelayCommand(CanExecute=nameof(CanClearPrograms))] private void ClearPrograms(){ClearRows();replacement=null;pendingSeed=null;WantsSupportFace=false;Edited();}
    [RelayCommand(CanExecute=nameof(CanUseSelectedProgram))] private void ReselectProgram(){if(SelectedProgram is {} row){replacement=row;pendingSeed=null;WantsSupportFace=false;Invalidate();Notify();Status=Strings.ContourReselectHint;}}
    [RelayCommand(CanExecute=nameof(CanMoveProgramUp))] private void MoveProgramUp(){if(SelectedProgram is {} p&&Programs.IndexOf(p)>0){Programs.Move(Programs.IndexOf(p),Programs.IndexOf(p)-1);Edited();}}
    [RelayCommand(CanExecute=nameof(CanMoveProgramDown))] private void MoveProgramDown(){if(SelectedProgram is {} p&&Programs.IndexOf(p)<Programs.Count-1){Programs.Move(Programs.IndexOf(p),Programs.IndexOf(p)+1);Edited();}}
    public ContourLocalRecipe BuildRecipe()
    {
        if(pendingSeed is not null||replacement is not null)throw new CadValidationException(Strings.ContourCompletePick);
        var source=SelectedSource??throw new CadValidationException(Strings.FaceChooseSource);var recipe=new ContourLocalRecipe(Snapshot.Features[source.Feature].Result,Operation,Programs.Select(p=>p.Value(Operation)).ToImmutableArray());
        recipe.Validate();if(!recipe.HasCurrentSource(Snapshot))throw new CadValidationException(Strings.ContourReselectHint);return recipe;
    }
    [RelayCommand(CanExecute=nameof(CanEdit))] private async Task PreviewAsync()
    {
        Invalidate();if(document.Session.Generation!=generation){IsStale=true;Status=Strings.Stale;return;}IsWorking=true;var cancel=new CancellationTokenSource();cancellation=cancel;
        try
        {
            var recipe=BuildRecipe();ICadDocumentCommand command=editing is {} id?new ReselectContourLocalCommand(id,recipe):new AddContourLocalCommand(SelectedSource!.Body,recipe,ObjectName.Trim());
            var linkPairs=Programs.SelectMany(p=>new (ParameterLinkSlot,string)[]{
                (p.RadiusLink,ContourParameterTargets.Property(p.Id,"Radius")),
                (p.DistanceLink,ContourParameterTargets.Property(p.Id,"Distance"))});
            command=EditorParameterLinks.Wrap(command,editing,linkPairs);
            var candidate=await UpdateAssociatedSections.PrepareCommandAsync(command,new(Snapshot,generation,Assets,kernel,document.Session.DeferDrawingUpdates,document.Session.AutoRematchTopology),cancel.Token);
            if(disposed||cancel.IsCancellationRequested||IsStale||document.Session.Generation!=generation){candidate.Dispose();return;}
            try
            {
                candidate.Snapshot.Validate();var result=editing is {} target?candidate.Snapshot.Features[target]:candidate.Snapshot.Features.Values.Single(f=>!Snapshot.Features.ContainsKey(f.Id));
                if(result.IsStale)throw new CadValidationException(Strings.ReferenceStale);
                // The result is shown in the main view only; this editor's view keeps the source, where edges are picked (2026-12-01).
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
        disposed=true;if(IsPickingInMainView)document.CancelModelPick();Invalidate();Notify();document.Session.Changed-=OnDocumentChanged;document.Detaching-=OnDetached;document.PreselectionAdded-=OnPreselectionAdded;
        if(!document.IsDetached&&document.Review.SelectionLevel==CadSelectionLevel.Edge&&previousSelectionLevel!=CadSelectionLevel.Edge)document.Review.SelectionLevel=previousSelectionLevel;
        foreach(var row in Programs){row.Changed-=OnRowChanged;row.Dispose();}
        try{await Task.WhenAll(new[]{selectionTask,PreviewCommand.ExecutionTask,ConfirmCommand.ExecutionTask,PickInMainViewCommand.ExecutionTask}.OfType<Task>());}finally{baseline.Dispose();}
    }
}
