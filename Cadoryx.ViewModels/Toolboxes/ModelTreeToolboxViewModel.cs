using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AvalonDock.Core;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Commands;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Sketches;
namespace Cadoryx.ViewModels.Toolboxes;
public partial class ModelTreeToolboxViewModel : CadToolboxViewModelBase
{
    private CadDocumentViewModel? document;
    private bool syncing;
    private bool revealing;
    private ModelTreeItemViewModel? revealedRow;
    private CancellationTokenSource? searchCancellation;
    private DocumentStateId? searchState;
    private bool searchTruncated;
    [ObservableProperty] private string searchText="";
    [ObservableProperty] private string searchSummary="";
    [ObservableProperty] private bool showSearchResults;
    [ObservableProperty,NotifyCanExecuteChangedFor(nameof(LocateSearchResultCommand))] private ModelSearchHit? selectedSearchHit;
    public ObservableCollection<ModelSearchHit> SearchResults {get;}=[];
    public event EventHandler<ModelTreeItemViewModel>? RevealRequested;
    public SessionHistoryViewModel? History=>document?.History;
    private readonly Dictionary<OccurrencePath,ModelTreeItemViewModel> occurrenceNodes=[];
    /// <summary>
    /// The parts whose feature history the user has folded. A history is open when its part is opened (2026-12-06: before,
    /// opening a part showed only a folded "Feature history" row, and every feature took a second click).
    /// </summary>
    private readonly HashSet<OccurrencePath> foldedHistories=[];
    /// <summary>The assemblies whose mates the user has opened (a group of mates is folded until it is opened, as in other CAD trees).</summary>
    private readonly HashSet<OccurrencePath> openedMates=[];
    /// <summary>The mates of the document as the rows were last made, by the assembly instance they belong to (the empty path: the top assembly).</summary>
    private IReadOnlyDictionary<OccurrencePath,(AssemblyConstraint Mate,AssemblyConstraintEvaluation State)[]> mateGroups=new Dictionary<OccurrencePath,(AssemblyConstraint,AssemblyConstraintEvaluation)[]>();
    public ObservableCollection<ModelTreeItemViewModel> Items {get;}=[];
    private readonly IDialogService? dialogs;
    public ModelTreeToolboxViewModel(IToolboxIconProvider iconProvider,IDialogService? dialogs=null):base("toolbox.model-tree",Strings.Model,DockZone.LeftTop,"",true)
    {
        ArgumentNullException.ThrowIfNull(iconProvider);this.dialogs=dialogs;
        Icon=iconProvider.ModelTree;
    }
    public void Bind(CadDocumentViewModel? value)
    {
        if(document is not null){document.SceneChanged-=OnScene;document.Selection.Changed-=OnSelection;}
        document=value;
        OnPropertyChanged(nameof(History));
        if(document is not null){document.SceneChanged+=OnScene;document.Selection.Changed+=OnSelection;}
        Refresh();
    }
    private void OnScene(object? sender,EventArgs e)=>Refresh();
    [RelayCommand] private void Refresh()
    {
        InvalidateSearch();
        Rebuild();
    }
    /// <summary>The rows made again from the document, the folded histories and the opened rows kept.</summary>
    private void Rebuild()
    {
        foreach(var history in All(Items).Where(n=>n.Path is not null&&n.IsFeatureHistory))
            if(history.IsExpanded)foldedHistories.Remove(history.Path!);else foldedHistories.Add(history.Path!);
        foreach(var group in All(Items).Where(n=>n is {IsMateGroup:true,MateOwner:not null}))
            if(group.IsExpanded)openedMates.Add(group.MateOwner!);else openedMates.Remove(group.MateOwner!);
        var expandedFeatures=All(Items).Where(n=>n.IsExpanded&&n.Feature is not null).Select(n=>n.Feature!.Value).ToHashSet();
        var expanded=All(Items).Where(n=>n.IsExpanded&&n.Path is not null&&n.Target is null&&n.Feature is null&&
            !n.IsFeatureHistory)
            .Select(n=>n.Path!).ToHashSet();
        Items.Clear();occurrenceNodes.Clear();if(document is null)return;
        var snapshot=document.Session.DisplaySnapshot;var root=(AssemblyDefinition)snapshot.Definitions[snapshot.RootAssemblyId];
        var rootPath=new OccurrencePath(snapshot.Id,[]);mateGroups=MateGroups(snapshot);
        foreach(var slot in root.Children)Items.Add(OccurrenceNode(snapshot,slot,rootPath.Append(slot.Id)));
        if(MateGroup(rootPath) is {} rootMates)Items.Add(rootMates);
        foreach(var path in expanded.OrderBy(p=>p.Slots.Length))
            if(occurrenceNodes.TryGetValue(path,out var node))node.IsExpanded=true;
        foreach(var row in All(Items).Where(n=>n.Feature is {} id&&expandedFeatures.Contains(id)).ToArray())row.IsExpanded=true;
        OnSelection(this,EventArgs.Empty);
    }
    partial void OnSearchTextChanged(string value)=>InvalidateSearch();
    /// <summary>
    /// Whether the text in the box has been searched for, or is being searched for now: the search that follows the typing
    /// (2026-12-06) is not run a second time after Enter has already run it.
    /// </summary>
    public bool HasCurrentSearch=>searchState is not null||searchCancellation is not null;
    private void InvalidateSearch()
    {
        searchCancellation?.Cancel();searchState=null;SearchResults.Clear();SelectedSearchHit=null;SearchSummary="";ShowSearchResults=false;
    }
    [RelayCommand] private async Task SearchAsync()
    {
        InvalidateSearch();if(document is not {} doc||string.IsNullOrWhiteSpace(SearchText))return;
        var snapshot=doc.Session.DisplaySnapshot;var query=SearchText;
        using var cancel=new CancellationTokenSource();searchCancellation=cancel;
        try
        {
            var result=await Task.Run(()=>ModelTreeSearch.Find(snapshot,query,200,cancel.Token),cancel.Token);
            if(cancel.IsCancellationRequested||document!=doc||doc.Session.Snapshot.StateId!=snapshot.StateId)return;
            searchState=snapshot.StateId;
            foreach(var hit in result.Hits)SearchResults.Add(hit);
            searchTruncated=result.Truncated;RefreshSearchSummary();ShowSearchResults=result.Hits.Count>0;
        }
        catch(OperationCanceledException){}
        catch(Exception ex){doc.Report(ex);}
        finally{if(ReferenceEquals(searchCancellation,cancel))searchCancellation=null;}
    }
    /// <summary>
    /// The title, the search's summary and the rows in the new language: the rows' texts (the feature history, the rollback bar, the
    /// features' kinds) are made with the rows, which stayed in the old language until the document next changed (2026-12-08, seen in the
    /// Avalonia interface's pictures in Chinese). A search that is open stays open.
    /// </summary>
    public void RefreshLanguage(){Retitle(Strings.Model);Rebuild();RefreshSearchSummary();}
    private void RefreshSearchSummary()=>SearchSummary=searchState is null?"":string.Format(
        Strings.ResourceManager.GetString(searchTruncated?"ModelSearchLimitedFormat":"ModelSearchCountFormat",Strings.Culture)!,SearchResults.Count);
    private bool CanLocateSearchResult=>document is not null&&SelectedSearchHit is not null;
    [RelayCommand(CanExecute=nameof(CanLocateSearchResult))] private void LocateSearchResult()
    {
        if(SelectedSearchHit is {} hit)Locate(hit,keepList:false);
    }
    /// <summary>
    /// A hit that is clicked is shown and selected at once, and the list stays open for the next one (2026-12-06: before, a
    /// click only marked the row, and a button under the list, "Locate result", showed it).
    /// </summary>
    partial void OnSelectedSearchHitChanged(ModelSearchHit? value){if(value is not null)Locate(value,keepList:true);}
    private void Locate(ModelSearchHit hit,bool keepList)
    {
        if(document is null)return;
        if(searchState!=document.Session.Snapshot.StateId){InvalidateSearch();return;}
        if(!keepList)ShowSearchResults=false;
        if(hit.Feature is not null||hit.Sketch is not null){RevealHistoryRow(hit);return;}
        Reveal(hit.Path,hit.Body);
        if(hit.Body is {} body)document.Selection.Replace([body]);else document.Selection.SelectOccurrence(hit.Path);
    }
    /// <summary>
    /// Shows and selects the row of a feature or sketch found by the search (G3, 2026-12-09): the part is opened, its feature history and,
    /// for a sketch that sits under the feature made from it, that feature; the row is selected as a click on it selects it.
    /// </summary>
    private void RevealHistoryRow(ModelSearchHit hit)
    {
        var doc=document!;var snapshot=doc.Session.DisplaySnapshot;
        doc.Selection.SelectOccurrence(hit.Path);
        if(Reveal(hit.Path) is not {} occurrence)return;
        occurrence.IsExpanded=true;
        var history=occurrence.Children.FirstOrDefault(r=>r.IsFeatureHistory);
        if(history is not null)history.IsExpanded=true;
        var rows=history?.Children.Where(r=>r.Feature is not null).ToArray()??[];
        ModelTreeItemViewModel? row=null;
        if(hit.Feature is {} feature)row=rows.FirstOrDefault(r=>r.Feature==feature);
        else if(hit.Sketch is {} sketch)
        {
            row=occurrence.Children.FirstOrDefault(r=>r.Sketch==sketch);
            if(row is null&&rows.FirstOrDefault(r=>snapshot.Features.TryGetValue(r.Feature!.Value,out var f)&&
                (GuidedAuthoringSources.Sketches(f).Contains(sketch))) is {} owner)
            {owner.IsExpanded=true;row=owner.Children.FirstOrDefault(r=>r.Sketch==sketch);}
        }
        if(row is null)return;
        doc.SelectedSketchId=hit.Sketch;
        if(row.Part is {} part)doc.SelectedTargetPart=part;
        else if(hit.Sketch is {} id&&snapshot.Sketches.TryGetValue(id,out var s))doc.SelectedTargetPart=s.PartId;
        revealedRow=row;
        foreach(var r in All(Items))r.IsSelected=ReferenceEquals(r,row);
        RevealRequested?.Invoke(this,row);
    }
    [RelayCommand] private void LocateSelection()
    {
        ShowSearchResults=false;
        if(document?.Selection.Occurrence is {} path)Reveal(path,document.Selection.Items.FirstOrDefault());
    }
    public ModelTreeItemViewModel? Reveal(OccurrencePath path,SelectionTarget? body=null)
    {
        if(document is null||path.DocumentId!=document.Session.Snapshot.Id||path.Slots.IsEmpty)return null;
        try
        {
            // Reject stale/foreign paths before materializing any row.
            var snapshot=document.Session.DisplaySnapshot;var definition=ModelTreeSearch.ResolveDefinition(snapshot,path);
            if(body is not null&&(!body.Path.Equals(path)||!snapshot.Bodies.TryGetValue(body.BodyId,out var b)||
                b.PartId!=definition||b.Geometry.Revision!=body.GeometryRevision))return null;
            revealing=true;
            var prefix=new OccurrencePath(path.DocumentId,[]);ModelTreeItemViewModel? node=null;
            foreach(var id in path.Slots)
            {
                prefix=prefix.Append(id);if(!occurrenceNodes.TryGetValue(prefix,out node))return null;
                if(prefix.Slots.Length<path.Slots.Length||body is not null)node.IsExpanded=true;
            }
            if(body is not null)node=node!.Children.SingleOrDefault(n=>n.Target==body);
            revealedRow=node;
            foreach(var row in All(Items))row.IsSelected=ReferenceEquals(row,node);
            if(node is not null)RevealRequested?.Invoke(this,node);
            return node;
        }
        catch(CadValidationException){return null;}
        finally{revealing=false;}
    }
    private ModelTreeItemViewModel OccurrenceNode(DocumentSnapshot snapshot,ComponentSlot slot,OccurrencePath path)
    {
        var definition=snapshot.Definitions[slot.DefinitionId];
        var label=slot.Name==definition.Name?slot.Name:$"{slot.Name} [{definition.Name}]";
        var mates=MateGroup(path);
        IEnumerable<ModelTreeItemViewModel> Load()
        {
            if(definition is AssemblyDefinition assembly)
            {
                foreach(var child in assembly.Children)
                    yield return OccurrenceNode(snapshot,child,path.Append(child.Id));
                if(mates is not null)yield return mates;
                yield break;
            }
            var part=(PartDefinition)definition;
            foreach(var id in part.Bodies)
            {
                var body=snapshot.Bodies[id];var target=new SelectionTarget(path,id,body.Geometry.Revision);
                var child=new ModelTreeItemViewModel(body.Name,BodyKindText(body.Geometry.Kind),target);
                child.IsChecked=document?.Selection.Items.Contains(target)==true;
                child.IsShown=body.IsVisible;
                child.PropertyChanged+=(_,e)=>
                {
                    if(syncing)return;
                    if(e.PropertyName==nameof(child.IsChecked))Toggle(child);
                    else if(e.PropertyName==nameof(child.IsShown))_=SetShownAsync(child);
                };
                yield return child;
            }
            // As in other CAD trees, a sketch sits under the first feature built from it; unused sketches stay at part level.
            var consumed=new HashSet<SketchId>();
            var featureSketches=part.Features.ToDictionary(fid=>fid,fid=>GuidedAuthoringSources.Sketches(snapshot.Features[fid])
                .Where(id=>snapshot.Sketches.ContainsKey(id)&&consumed.Add(id)).ToArray());
            if(!part.Features.IsEmpty)
                yield return new ModelTreeItemViewModel(Strings.FeatureHistory,Strings.FeatureHistory,path:path,
                    loadChildren:()=>HistoryRows(snapshot,part,path,featureSketches).Concat(BranchRows(snapshot,part,path))){Icon="History",IsFeatureHistory=true,IsExpanded=!foldedHistories.Contains(path)};
            foreach(var sketch in snapshot.Sketches.Values.Where(s=>s.PartId==part.Id&&!consumed.Contains(s.Id)).OrderBy(s=>s.Name))
                yield return new ModelTreeItemViewModel(sketch.Name,Strings.Sketch,path:path,sketch:sketch.Id);
            if(DatumGroup(snapshot,part.Id) is {} datums)yield return datums;
        }
        bool hasChildren=definition is AssemblyDefinition a?a.Children.Length>0||mates is not null:
            definition is PartDefinition p&&(!p.Bodies.IsEmpty||!p.Features.IsEmpty||
                snapshot.Sketches.Values.Any(s=>s.PartId==p.Id)||HasDatums(snapshot,p.Id));
        var node=new ModelTreeItemViewModel(label,definition is PartDefinition?Strings.Part:Strings.Assembly,
            path:path,loadChildren:hasChildren?Load:null,isSuppressed:slot.IsSuppressed){Icon=definition is PartDefinition?"PackageVariantClosed":"PackageVariant"};
        occurrenceNodes.Add(path,node);return node;
    }
    /// <summary>
    /// The mates of the document by the assembly instance they belong to (2026-12-09, A3 of the comparison with other CAD: mates were
    /// only in the list of the Properties panel's closed "Assembly relations" section, so a mate that failed went unseen). A mate
    /// belongs to the innermost assembly that holds both its instances (a fixed instance: the assembly that holds it).
    /// </summary>
    private static Dictionary<OccurrencePath,(AssemblyConstraint Mate,AssemblyConstraintEvaluation State)[]> MateGroups(DocumentSnapshot snapshot)
    {
        if(snapshot.AssemblyConstraints.IsEmpty)return [];
        var occurrences=snapshot.EnumerateOccurrences().ToDictionary(o=>o.Path);
        return snapshot.AssemblyConstraints.Values.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ThenBy(c=>c.Id.Value)
            .Select(c=>(Mate:c,State:Evaluate(c,snapshot,occurrences))).GroupBy(m=>MateOwner(m.Mate)).ToDictionary(g=>g.Key,g=>g.ToArray());
        static AssemblyConstraintEvaluation Evaluate(AssemblyConstraint c,DocumentSnapshot snapshot,Dictionary<OccurrencePath,CadOccurrence> occurrences)
        {
            try{return c.Evaluate(snapshot,occurrences);}
            catch(CadValidationException error){return new(AssemblyConstraintStatus.MissingInstance,0,error.Message);}
        }
    }
    /// <summary>The assembly instance a mate belongs to: the longest path both its instances lie inside (the empty path is the top assembly).</summary>
    public static OccurrencePath MateOwner(AssemblyConstraint mate)
    {
        var a=mate.PrimaryPath.Slots;var b=mate.SecondaryPath?.Slots??a;
        int length=0,most=Math.Min(a.Length,b.Length)-1;
        while(length<most&&a[length]==b[length])length++;
        return new(mate.PrimaryPath.DocumentId,a.Take(length));
    }
    /// <summary>The "Mates" row of an assembly instance with a row for each of its mates, or null when it has none.</summary>
    private ModelTreeItemViewModel? MateGroup(OccurrencePath owner)
    {
        if(!mateGroups.TryGetValue(owner,out var mates))return null;
        var title=Strings.ResourceManager.GetString("AssemblyMatesGroup",Strings.Culture)??"Mates";
        return new ModelTreeItemViewModel(title,title,loadChildren:()=>mates.Select(m=>MateRow(m.Mate,m.State)))
            {Icon="Magnet",IsMateGroup=true,MateOwner=owner,IsExpanded=openedMates.Contains(owner)};
    }
    /// <summary>
    /// A mate's row: its name, and its state after it when the mate is not met (the row's icon then warns); a suppressed mate is shown
    /// as a suppressed feature is. Its kind and state are the row's tooltip.
    /// </summary>
    private static ModelTreeItemViewModel MateRow(AssemblyConstraint mate,AssemblyConstraintEvaluation state)
    {
        bool failing=state.Status is not (AssemblyConstraintStatus.Satisfied or AssemblyConstraintStatus.Disabled);
        var status=AssemblyConstraintsViewModel.StatusName(state.Status);
        return new ModelTreeItemViewModel(failing?mate.Name+" · "+status:mate.Name,AssemblyConstraintsViewModel.RelationName(mate.Kind)+" · "+status,isSuppressed:!mate.IsEnabled)
            {Mate=mate.Id,IsMateFailing=failing,Icon=failing?"AlertCircleOutline":"Magnet"};
    }
    /// <summary>Whether the mate of a row can be flipped (a plane, coaxial or parallel mate).</summary>
    public bool CanFlipMate(ModelTreeItemViewModel row)=>CanChange&&row.Mate is {} id&&document!.Session.Snapshot.AssemblyConstraints.TryGetValue(id,out var mate)&&mate.CanFlip;
    /// <summary>Flips the mate of a row and solves the assembly, as one step.</summary>
    public async Task FlipMateAsync(ModelTreeItemViewModel row)
    {
        if(!CanFlipMate(row))return;
        await document!.AssemblyConstraints.EditMateAsync(AssemblyConstraintCommands.Flip(row.Mate!.Value),
            Strings.ResourceManager.GetString("AssemblyFlipStep",Strings.Culture)??"Flip mate");
    }
    /// <summary>
    /// Suppresses a mate (it no longer holds the parts, and stays where it is) or restores it, which solves the assembly again in the
    /// same step: a restored mate that cannot be met with the others is refused and stays suppressed.
    /// </summary>
    public async Task SetMateSuppressionAsync(ModelTreeItemViewModel row,bool suppressed)
    {
        if(document is not {} doc||row.Mate is not {} id||!CanChange)return;
        var edit=AssemblyConstraintCommands.SetEnabled(id,!suppressed);
        try
        {
            if(suppressed)await doc.Session.ExecuteAsync(edit);
            else await doc.AssemblyConstraints.EditMateAsync(edit,Strings.ResourceManager.GetString("AssemblyRestoreMate",Strings.Culture)??"Restore mate");
        }
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>
    /// Suppresses an instance or restores it (2026-12-14): suppressed, it is out of the model (not drawn, not in the bill of materials, no
    /// mass, no interference) until restored; a configuration captures it. Hiding it only takes it out of sight.
    /// </summary>
    public async Task SetComponentSuppressionAsync(ModelTreeItemViewModel row,bool suppressed)
    {
        if(document is not {} doc||!CanChange||!IsInstanceRow(row)||row.Path is not {} path)return;
        try{await doc.Session.ExecuteAsync(AssemblyOccurrenceCommands.SetSuppression(path,suppressed));}
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>Whether the menu of the row offers to suppress or restore its instance.</summary>
    public bool CanSuppressComponent(ModelTreeItemViewModel row)=>CanChange&&IsInstanceRow(row);
    /// <summary>Ctrl+click on a body row adds it to the selection or takes it out, as in other CAD trees.</summary>
    public void ToggleInSelection(ModelTreeItemViewModel item){if(item.Target is not null)item.IsChecked=!item.IsChecked;}
    /// <summary>The eye on a body row shows or hides the body: an undoable document change, like the Properties panel's Visible.</summary>
    private async Task SetShownAsync(ModelTreeItemViewModel item)
    {
        if(item.Target is not {} target)return;
        if(document is not {IsReadOnly:false,IsClosingRequested:false} doc){Restore();return;}
        try{await doc.Session.ExecuteAsync(DocumentEdits.SetVisibility(target.BodyId,item.IsShown));}
        catch(Exception ex){doc.Report(ex);Restore();}
        void Restore()
        {
            syncing=true;
            try{item.IsShown=document?.Session.Snapshot.Bodies.TryGetValue(target.BodyId,out var body)!=true||body!.IsVisible;}
            finally{syncing=false;}
        }
    }
    private void Toggle(ModelTreeItemViewModel item)
    {
        if(document is null||item.Target is not {} target)return;
        document.Selection.Replace(item.IsChecked?document.Selection.Items.Add(target):document.Selection.Items.Remove(target));
    }
    public void EditAssemblyRepetition(ModelTreeItemViewModel row)
    {
        if(row.Path is {} path&&row.Target is null&&row.Feature is null&&row.Sketch is null)document?.EditAssemblyRepetition(path);
    }
    public async Task SetFeatureSuppressionAsync(ModelTreeItemViewModel row,bool suppressed)
    {
        if(document is not {} doc||row.Feature is not {} id||doc.IsClosingRequested)return;
        try
        {
            if(!doc.Session.Snapshot.Features.TryGetValue(id,out var feature)||feature.IsSuppressed!=row.IsSuppressed)
                throw CadMessage.Failure("Ui.ModelTreeFeatureChanged","Feature changed; refresh the model tree.");
            await doc.Session.ExecuteAsync(new SetFeatureSuppressionCommand(id,suppressed));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>Kind of the rollback bar row in a feature history.</summary>
    public const string RollbackBarKind="RollbackBar";
    private IEnumerable<ModelTreeItemViewModel> HistoryRows(DocumentSnapshot snapshot,PartDefinition part,OccurrencePath path,
        IReadOnlyDictionary<FeatureId,SketchId[]> sketches)
    {
        int cursor=document?.Session.FeatureCursor is {} c&&c.Part==part.Id?c.Position:part.Features.Length;
        for(int index=0;index<=part.Features.Length;index++)
        {
            // The rollback bar sits where history currently ends; drag it to roll back or forward.
            if(index==cursor)
                yield return new ModelTreeItemViewModel(Strings.ResourceManager.GetString("RollbackBar",Strings.Culture)??"Rollback bar",
                    RollbackBarKind,path:path,part:part.Id);
            if(index==part.Features.Length)break;
            var fid=part.Features[index];var f=snapshot.Features[fid];bool beyond=index>=cursor;
            var used=sketches.GetValueOrDefault(fid)??[];
            var (problem,problemText)=ModelTreeFeatureProblem.Of(snapshot,f);
            yield return new ModelTreeItemViewModel(f.Name,RecipeText(f.Recipe)+(f.IsStale?" · "+Strings.Stale:"")+(beyond?" · "+Strings.HistoryAfterCursor:""),
                null,fid,path,isSuppressed:f.IsSuppressed,isAfterCursor:beyond,part:part.Id,
                loadChildren:used.Length==0?null:()=>used.Select(id=>new ModelTreeItemViewModel(snapshot.Sketches[id].Name,Strings.Sketch,path:path,sketch:id))){Problem=problem,ProblemText=problemText};
        }
    }
    /// <summary>The named branches of a part, below its features.</summary>
    private static IEnumerable<ModelTreeItemViewModel> BranchRows(DocumentSnapshot snapshot,PartDefinition part,OccurrencePath path)=>
        snapshot.FeatureBranches.Values.Where(b=>b.Part==part.Id).OrderBy(b=>b.Name,StringComparer.CurrentCultureIgnoreCase).Select(b=>
            new ModelTreeItemViewModel(b.Name,string.Format(Strings.ResourceManager.GetString("FeatureBranchKindFormat",Strings.Culture)??"Branch of {0}, {1} features",
                snapshot.Features[b.Upstream].Name,b.Features.Length),path:path,part:part.Id){Branch=b.Id});
    /// <summary>Marks the feature, with everything built on it, as a branch named after it.</summary>
    public async Task NameBranchAsync(ModelTreeItemViewModel row)
    {
        if(document is not {} doc||row.Feature is not {} id)return;
        try
        {
            var snapshot=doc.Session.Snapshot;var feature=snapshot.Features[id];
            var name=string.Format(Strings.ResourceManager.GetString("FeatureBranchNameFormat",Strings.Culture)??"{0} branch",feature.Name);
            var used=snapshot.FeatureBranches.Values.Where(b=>b.Part==feature.PartId).Select(b=>b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unique=name;for(int n=2;used.Contains(unique);n++)unique=$"{name} {n}";
            var branch=FeatureBranch.From(snapshot,id,unique);
            await doc.Session.ExecuteAsync(new SetFeatureBranchCommand(branch.Id,branch));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>The branches that could be replayed onto a feature: those of its part that neither contain it nor already start there.</summary>
    public IReadOnlyList<FeatureBranch> BranchesFor(ModelTreeItemViewModel row)
    {
        if(document is not {} doc||row.Feature is not {} id||!doc.Session.Snapshot.Features.TryGetValue(id,out var feature))return [];
        return [..doc.Session.Snapshot.FeatureBranches.Values.Where(b=>b.Part==feature.PartId&&b.Upstream!=id&&!b.Features.Contains(id)).OrderBy(b=>b.Name)];
    }
    /// <summary>Replays a branch onto a feature and says which of its features still need a reference picked again.</summary>
    public async Task ReplayBranchAsync(Guid branch,ModelTreeItemViewModel target)
    {
        if(document is not {} doc||target.Feature is not {} id)return;
        try
        {
            var before=doc.Session.Snapshot;await doc.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,id));
            var after=doc.Session.Snapshot;var frozen=ReplayFeatureBranchCommand.NeedsReselection(before,after,branch);
            doc.ToolStatus=frozen.IsEmpty?string.Format(Strings.ResourceManager.GetString("ReplayBranchDoneFormat",Strings.Culture)??"Replayed \"{0}\".",after.FeatureBranches[branch].Name):
                string.Format(Strings.ResourceManager.GetString("ReplayBranchReselectFormat",Strings.Culture)??"Replayed; reselect references of: {0}",string.Join(", ",frozen.Select(f=>after.Features[f].Name)));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    public static bool IsRollbackBar(ModelTreeItemViewModel row)=>row.Kind==RollbackBarKind;
    /// <summary>
    /// Whether the rollback bar's menu offers insertion in series (2026-12-14): while the history of its part is rolled back, a feature
    /// added at the bar can go in series, the features after it then building on it, instead of beside them as a branch.
    /// </summary>
    public bool CanInsertInSeries(ModelTreeItemViewModel row)=>IsRollbackBar(row)&&
        document is {IsExtensionReadOnly:false,IsClosingRequested:false} doc&&doc.Session.FeatureCursor is {} cursor&&cursor.Part==row.Part;
    /// <summary>Whether features added at the rollback bar go in series (see <see cref="CadDocumentViewModel.InsertsInSeries"/>).</summary>
    public bool InsertsInSeries
    {
        get=>document?.InsertsInSeries==true;
        set{if(document is {} doc&&doc.InsertsInSeries!=value){doc.InsertsInSeries=value;OnPropertyChanged();}}
    }
    /// <summary>
    /// Whether a feature row's menu offers to repair the stale references (2026-12-14): on a feature that could not be rebuilt, or that
    /// waits on one, while the document can change.
    /// </summary>
    public bool CanRepairStale(ModelTreeItemViewModel row)=>CanChange&&row.Feature is not null&&row.Problem!=FeatureProblemKind.None&&RepairStale?.CanExecute(null)==true;
    /// <summary>The main window's repair of stale references, which the menu of a failed feature runs (set by the main window).</summary>
    public CommunityToolkit.Mvvm.Input.IAsyncRelayCommand? RepairStale {get;set;}

    /// <summary>
    /// Dropping the rollback bar on a feature row rolls history back to just before it (or after it, for the lower
    /// half of the row); dropping it after the last feature returns to the end of history.
    /// </summary>
    public async Task MoveRollbackBarAsync(ModelTreeItemViewModel target,bool after)
    {
        if(document is not {} doc||target.Feature is not {} id||!doc.Session.Snapshot.Features.TryGetValue(id,out var f))return;
        try
        {
            var part=(PartDefinition)doc.Session.Snapshot.Definitions[f.PartId];
            int position=part.Features.IndexOf(id)+(after?1:0);
            if(position>=part.Features.Length){if(doc.Session.IsRolledBack)await doc.Session.ReturnToHistoryEndAsync();}
            else await doc.Session.RollbackFeaturesAsync(part.Id,position);
        }
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>Whether <paramref name="dragged"/> can be dropped on <paramref name="target"/> in the same history.</summary>
    /// <remarks>2026-12-14: the rollback bar is dragged on while the history is rolled back too (only a feature waits for its end).</remarks>
    public bool CanDropOnFeature(ModelTreeItemViewModel dragged,ModelTreeItemViewModel target)=>
        target.Feature is not null&&dragged.Part==target.Part&&!ReferenceEquals(dragged,target)&&
        (IsRollbackBar(dragged)?document is {IsClosingRequested:false}:CanChange&&dragged.Feature is not null);
    /// <summary>Dragging a feature onto another moves it there (before it, or after it for the lower half of the row).</summary>
    public async Task MoveFeatureToAsync(ModelTreeItemViewModel row,ModelTreeItemViewModel target,bool after)
    {
        if(document is not {} doc||row.Feature is not {} id||target.Feature is not {} targetId||id==targetId)return;
        try
        {
            var f=doc.Session.Snapshot.Features[id];var part=(PartDefinition)doc.Session.Snapshot.Definitions[f.PartId];
            if(!part.Features.Contains(targetId))return;
            var order=part.Features.Remove(id);
            order=order.Insert(order.IndexOf(targetId)+(after?1:0),id);
            if(order.SequenceEqual(part.Features))return;
            await doc.Session.ExecuteAsync(new ReorderFeaturesCommand(part.Id,order));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    public async Task RollbackAtFeatureAsync(ModelTreeItemViewModel row,bool after)
    {
        if(document is not {} doc||row.Feature is not {} id)return;
        try
        {
            var f=doc.Session.Snapshot.Features[id];var part=(PartDefinition)doc.Session.Snapshot.Definitions[f.PartId];
            await doc.Session.RollbackFeaturesAsync(part.Id,part.Features.IndexOf(id)+(after?1:0));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    public async Task MoveFeatureAsync(ModelTreeItemViewModel row,int direction)
    {
        if(document is not {} doc||row.Feature is not {} id)return;
        try
        {
            var f=doc.Session.Snapshot.Features[id];var part=(PartDefinition)doc.Session.Snapshot.Definitions[f.PartId];
            int index=part.Features.IndexOf(id),destination=index+direction;if(destination<0||destination>=part.Features.Length)return;
            var order=part.Features.RemoveAt(index).Insert(destination,id);
            await doc.Session.ExecuteAsync(new ReorderFeaturesCommand(part.Id,order));
        }
        catch(Exception ex){doc.Report(ex);}
    }
    // Rename and delete from the tree. Rows are bodies, instances, features and sketches; the "feature history"
    // group row has a path but is none of these. Features and bodies cannot be deleted: there is no command for it.
    public static bool IsInstanceRow(ModelTreeItemViewModel row)=>
        row.Path is {Slots.IsEmpty:false}&&row.Target is null&&row.Feature is null&&row.Sketch is null&&!row.IsFeatureHistory&&row.Kind!=RollbackBarKind&&row.Branch is null&&row.Datum is null&&!row.IsDatumGroup;
    private bool CanChange=>document is {IsReadOnly:false,IsClosingRequested:false};
    public bool CanRename(ModelTreeItemViewModel row)=>CanChange&&CurrentName(row) is not null;
    public bool CanDelete(ModelTreeItemViewModel row)=>CanChange&&(row.Target is not null||row.Feature is not null||row.Sketch is not null||row.Datum is not null||row.Branch is not null||row.Mate is not null||IsInstanceRow(row));
    private string? CurrentName(ModelTreeItemViewModel row)
    {
        if(document is null)return null;
        var snapshot=document.Session.Snapshot;
        try
        {
            if(row.Target is {} target)return snapshot.Bodies.TryGetValue(target.BodyId,out var body)?body.Name:null;
            if(row.Feature is {} feature)return snapshot.Features.TryGetValue(feature,out var f)?f.Name:null;
            if(row.Sketch is {} sketch)return snapshot.Sketches.TryGetValue(sketch,out var s)?s.Name:null;
            if(row.Branch is {} branch)return snapshot.FeatureBranches.TryGetValue(branch,out var named)?named.Name:null;
            if(row.Mate is {} mate)return snapshot.AssemblyConstraints.TryGetValue(mate,out var relation)?relation.Name:null;
            if(row.Datum is {} datum)return DatumName(snapshot,datum);
            return IsInstanceRow(row)?OccurrencePlacement.Resolve(snapshot,row.Path!).Slot.Name:null;
        }
        catch(CadValidationException){return null;}
    }
    public bool BeginRename(ModelTreeItemViewModel row)
    {
        if(!CanRename(row))return false;
        foreach(var other in All(Items))other.IsRenaming=false;
        row.EditName=CurrentName(row)!;row.IsRenaming=true;
        return true;
    }
    public void CancelRename(ModelTreeItemViewModel row)=>row.IsRenaming=false;
    public async Task CommitRenameAsync(ModelTreeItemViewModel row)
    {
        if(!row.IsRenaming)return;
        row.IsRenaming=false;
        if(document is not {} doc||CurrentName(row) is not {} current)return;
        var name=row.EditName.Trim();
        if(name.Length==0||name==current)return;
        ICadDocumentCommand command=row switch
        {
            {Target:{} target}=>DocumentEdits.RenameBody(target.BodyId,name),
            {Feature:{} feature}=>DocumentEdits.RenameFeature(feature,name),
            {Sketch:{} sketch}=>DocumentEdits.RenameSketch(sketch,name),
            {Branch:{} branch}=>new SetFeatureBranchCommand(branch,doc.Session.Snapshot.FeatureBranches[branch] with{Name=name}),
            {Mate:{} mate}=>AssemblyConstraintCommands.Rename(mate,name),
            {Datum:{} datum}=>RenameDatum(doc.Session.Snapshot,datum,name),
            _=>AssemblyOccurrenceCommands.RenameOccurrence(row.Path!,name)
        };
        try{await doc.Session.ExecuteAsync(command);}
        catch(Exception ex){doc.Report(ex);}
    }
    /// <summary>Removes a body, feature, sketch or instance; Ctrl+Z restores it. Anything still used elsewhere is refused with the reason.</summary>
    public async Task<bool> DeleteAsync(ModelTreeItemViewModel row)
    {
        if(!CanDelete(row)||document is not {} doc)return false;
        // A feature other features are built on (G2, 2026-12-09): asked whether they go with it, instead of only the refusal.
        bool withDependents=false;
        if(row.Feature is {} used&&DeleteFeatureWithDependentsCommand.Dependents(doc.Session.Snapshot,used) is {Count:>0} dependents&&dialogs is not null)
        {
            var snapshot=doc.Session.Snapshot;
            var message=string.Format(Strings.ResourceManager.GetString("DeleteFeatureWithDependentsFormat",Strings.Culture)??"\"{0}\" is used by {1}. Delete these features too?",
                snapshot.Features[used].Name,string.Join(", ",dependents.Select(id=>"\""+snapshot.Features[id].Name+"\"")));
            if(!await dialogs.ConfirmAsync(message,Strings.ResourceManager.GetString("DeleteAll",Strings.Culture)??"Delete all"))return false;
            if(document!=doc||doc.Session.Snapshot.StateId!=snapshot.StateId)return false;
            withDependents=true;
        }
        ICadDocumentCommand command=row switch
        {
            {Target:{} target}=>new DeleteBodyCommand(target.BodyId),
            {Feature:{} feature}=>withDependents?new DeleteFeatureWithDependentsCommand(feature):new DeleteFeatureCommand(feature),
            {Sketch:{} sketch}=>new RemoveSketchCommand(sketch),
            {Branch:{} branch}=>new SetFeatureBranchCommand(branch,null),
            {Mate:{} mate}=>AssemblyConstraintCommands.Remove(mate),
            {Datum:{} datum}=>RemoveDatum(doc.Session.Snapshot,datum),
            _=>AssemblyOccurrenceCommands.Remove(row.Path!)
        };
        try
        {
            await doc.Session.ExecuteAsync(command);
            if(row.Sketch is not null&&doc.SelectedSketchId==row.Sketch)doc.SelectedSketchId=null;
            if(IsInstanceRow(row))doc.Selection.SelectOccurrence(null);
            return true;
        }
        catch(Exception ex){doc.Report(ex);return false;}
    }
    /// <summary>Opens the feature of a tree row in its editor; rows without a feature are left alone.</summary>
    public bool EditFeature(ModelTreeItemViewModel item)
    {
        if(document is null||item.Feature is not {} id)return false;
        document.EditFeature(id);
        return true;
    }
    /// <summary>The focus, isolate and hide commands of the bound document, offered on body and instance rows as in the viewport menu.</summary>
    public DocumentReviewViewModel? Review=>document?.Review;
    public void Select(ModelTreeItemViewModel item)
    {
        bool programmatic=ReferenceEquals(item,revealedRow);revealedRow=null;
        if(programmatic)return;
        if(document is null||revealing)return;
        if(item.IsRollbackBar)return;
        // A mate row selects the mate (its options show in the Properties panel); the group row selects nothing.
        if(item.Mate is {} mate){document.AssemblyConstraints.SelectMate(mate);return;}
        if(item.IsMateGroup)return;
        if(item.Datum is not null||item.IsDatumGroup){if(item.Part is {} owner)document.SelectedTargetPart=owner;return;}
        if(item.Target is {} target)document.Selection.Replace([target]);
        else
        {
            document.Selection.SelectOccurrence(item.Path);
            document.SelectedSketchId=item.Sketch;
            // Selecting a feature row only selects it; editing is an explicit action (double-click, Enter or the context menu).
            if(item.Feature is {} id&&document.Session.Snapshot.Features.TryGetValue(id,out var feature))
                document.SelectedTargetPart=feature.PartId;
            else if(item.Path is {} path&&document.Session.Snapshot.Definitions[OccurrencePlacement.Resolve(document.Session.Snapshot,path).Slot.DefinitionId] is PartDefinition part)
                document.SelectedTargetPart=part.Id;
        }
    }
    private void OnSelection(object? sender,EventArgs e)
    {
        syncing=true;
        try{foreach(var item in All(Items))item.IsChecked=item.Target is {} t&&document?.Selection.Items.Contains(t)==true;}
        finally{syncing=false;}
        if(document?.Selection.Occurrence is {} path)
            Reveal(path,document.Selection.Items.FirstOrDefault());
        else
        {
            revealedRow=null;
            foreach(var item in All(Items))item.IsSelected=false;
        }
    }
    private static IEnumerable<ModelTreeItemViewModel> All(IEnumerable<ModelTreeItemViewModel> items)
    {foreach(var item in items){yield return item;foreach(var child in All(item.Children))yield return child;}}
    private static string BodyKindText(BodyKind kind)=>kind switch
    {
        BodyKind.Solid=>Strings.Solid,
        BodyKind.Sheet=>Strings.Sheet,
        BodyKind.Wire=>Strings.Wire,
        BodyKind.Compound=>Strings.Compound,
        BodyKind.Mesh=>Strings.Mesh,
        BodyKind.Empty=>Strings.Empty,
        _=>Strings.Empty
    };
    private static string RecipeText(GeometryRecipe recipe)=>recipe switch
    {
        BoxRecipe=>Strings.Box,
        CylinderRecipe=>Strings.Cylinder,
        SphereRecipe=>Strings.Sphere,
        ConeRecipe=>Strings.Cone,
        TorusRecipe=>Strings.Torus,
        WedgeRecipe=>Strings.Wedge,
        SheetMetalRecipe sheet=>Strings.SheetMetal+(sheet.Flat?" · "+Strings.SheetMetalFlat:""),
        // 2026-12-10: a solid converted to sheet metal shows its thickness.
        SheetMetalConversionRecipe conversion=>Strings.SheetMetalConversion+" · "+conversion.Thickness.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture)+" mm",
        // 2026-12-10: a sketched bend shows how many lines it bends along and by how much.
        SheetMetalSketchedBendRecipe bend=>string.Format(Strings.SketchedBendTreeFormat,bend.Lines.Length,bend.AngleDegrees.ToString("0.###",System.Globalization.CultureInfo.CurrentCulture)),
        SurfaceEditRecipe=>Strings.RibbonSurfaces,
        StructuralMemberRecipe=>Strings.WeldmentMember,
        FilletWeldRecipe=>Strings.FilletWeld,
        Sketch3DRecipe=>Strings.Sketch3D,
        PipeRecipe=>Strings.Pipe,
        HelixRecipe helix=>helix.Kind==HelixKind.Spiral?Strings.Spiral:Strings.Helix,
        SpringRecipe=>Strings.Spring,
        FaceFilletRecipe=>Strings.FaceFillet,
        FullRoundFilletRecipe=>Strings.FullRoundFillet,
        BooleanRecipe boolean=>boolean.Operation switch
        {
            BooleanOperation.Fuse=>Strings.Union,
            BooleanOperation.Cut=>Strings.Difference,
            BooleanOperation.Common=>Strings.Intersection,
            _=>Strings.Modeling
        },
        ImportedRecipe=>Strings.Import,
        RepetitionRecipe repetition=>Strings.Repetition+" · "+(repetition.StylePolicy==RepetitionStylePolicy.WholeBody?Strings.RepetitionStyleWholeBody:Strings.RepetitionStyleVerified),
        HolePatternRecipe=>Strings.RepetitionReplayHole,
        // 2026-12-09: a hole shows its thread or clearance size and whether it is a slot; a thread its size and how it is shown.
        HoleRecipe hole=>Strings.RibbonHole+(hole.Thread is {} spec?" · "+spec.Designation:hole.Standard is {} clearance?" · "+clearance.Designation:"")+(hole.IsSlot?" · "+Strings.HoleSlot:""),
        ThreadFeatureRecipe thread=>Strings.RibbonThread+" · "+thread.Thread.Designation+" · "+
            (thread.Thread.Representation==ThreadHoleRepresentation.Modeled?Strings.ThreadFeatureModeled:Strings.ThreadFeatureSymbolic),
        // 2026-12-10: an edge flange shows how many edges it stands on, its length and its angle.
        SheetMetalEdgeFlangeRecipe flange=>string.Format(Strings.EdgeFlangeTreeFormat,flange.Edges.Length,flange.Length,flange.AngleDegrees),
        // 2026-12-10: a forming tool shows the tool, its size and how many places it is formed at.
        SheetMetalFormRecipe form=>SheetMetalFormText.Tool(form.Tool)+" · "+SheetMetalFormParameters.Size(form)+
            (form.Points.Length>1?" × "+form.Points.Length.ToString(System.Globalization.CultureInfo.InvariantCulture):""),
        ExtrusionPatternRecipe=>Strings.RepetitionReplayExtrusion,
        FeaturePatternRecipe=>Strings.FeaturePatternTreeLabel,
        TransformRecipe=>Strings.Transform,
        ScaleRecipe=>(Strings.ResourceManager.GetString("ScaleBody",Strings.Culture)??"Scale body").TrimEnd('…'),
        SplitRecipe=>(Strings.ResourceManager.GetString("SplitBody",Strings.Culture)??"Split body").TrimEnd('…'),
        SideDraftRecipe=>Strings.ResourceManager.GetString("DraftExtrusion",Strings.Culture)??"Draft",
        ThinWallRecipe=>Strings.ResourceManager.GetString("ThinWallFeature",Strings.Culture)??"Thin wall",
        ThickenRecipe=>(Strings.ResourceManager.GetString("ThickenBody",Strings.Culture)??"Thicken").TrimEnd('…'),
        ExtrudeRecipe=>Strings.Extrude,
        RevolveRecipe=>Strings.Revolve,
        _=>Strings.Modeling
    };
}
public partial class ModelTreeItemViewModel(string name,string kind,SelectionTarget? target=null,FeatureId? feature=null,
    OccurrencePath? path=null,SketchId? sketch=null,Func<IEnumerable<ModelTreeItemViewModel>>? loadChildren=null,
    bool isSuppressed=false,bool isAfterCursor=false,DefinitionId? part=null):ObservableObject
{
    /// <summary>The part whose history a feature or rollback bar row belongs to.</summary>
    public DefinitionId? Part {get;}=part;
    public bool IsRollbackBar=>Kind==ModelTreeToolboxViewModel.RollbackBarKind;
    private Func<IEnumerable<ModelTreeItemViewModel>>? loader=loadChildren;
    public string Name {get;}=name;
    public string Kind {get;}=kind;
    /// <summary>A feature that could not be rebuilt (red) or is built on one (yellow), and why (G1, 2026-12-09).</summary>
    public FeatureProblemKind Problem {get;init;}
    public string ProblemText {get;init;}="";
    public bool IsFailed=>Problem==FeatureProblemKind.Error;
    public bool IsWarned=>Problem==FeatureProblemKind.Warning;
    /// <summary>The row's tip: its kind, and for a feature that could not be rebuilt, why.</summary>
    public string Tip=>ProblemText.Length==0?Kind:Kind+Environment.NewLine+ProblemText;
    /// <summary>The row that holds a part's features (its name and kind are the words "feature history", in the language of the moment).</summary>
    public bool IsFeatureHistory {get;init;}
    private readonly string? icon;
    /// <summary>
    /// The row's type icon, a Material Design icon name (2026-12-01: rows were names only, and a body, a feature and a
    /// sketch of the same name looked alike). Parts, assemblies and the feature history set theirs when made.
    /// </summary>
    public string Icon {get=>icon??(Target is not null?"CubeOutline":Feature is not null?"CogOutline":Sketch is not null?"VectorPolyline":
        Branch is not null?"SourceBranch":"FolderOutline");init=>icon=value;}
    /// <summary>The rollback bar and the row standing in for unloaded children show no icon.</summary>
    public bool HasIcon=>!IsRollbackBar&&Name.Length>0;
    public SelectionTarget? Target {get;}=target;
    public FeatureId? Feature {get;}=feature;
    public bool IsSuppressed {get;}=isSuppressed;
    public bool IsAfterCursor {get;}=isAfterCursor;
    public SketchId? Sketch {get;}=sketch;
    /// <summary>A named feature branch row.</summary>
    public Guid? Branch {get;init;}
    /// <summary>A mate row (2026-12-09, A3): selecting it selects the mate, and its menu flips, suppresses, renames or deletes it.</summary>
    public AssemblyConstraintId? Mate {get;init;}
    /// <summary>The "Mates" row of an assembly, which holds its mate rows and selects nothing.</summary>
    public bool IsMateGroup {get;init;}
    /// <summary>The assembly instance whose mates a "Mates" row holds (the empty path: the top assembly).</summary>
    public OccurrencePath? MateOwner {get;init;}
    /// <summary>The mate is not met, conflicts, or has lost a face or an instance; its row shows the reason and a warning icon.</summary>
    public bool IsMateFailing {get;init;}
    /// <summary>A datum plane, axis or point row (2026-12-09): renamed and deleted from its menu; a plane's menu opens a sketch on it.</summary>
    public Guid? Datum {get;init;}
    public bool IsDatumPlane {get;init;}
    /// <summary>The "Datums" row of a part, which holds its datum rows and selects nothing.</summary>
    public bool IsDatumGroup {get;init;}
    public OccurrencePath? Path {get;}=path??target?.Path;
    public bool CanCheck=>Target is not null;
    public ObservableCollection<ModelTreeItemViewModel> Children {get;}=loadChildren is null?[]:[new("","")];
    [ObservableProperty] private bool isExpanded;
    [ObservableProperty] private bool isChecked;
    /// <summary>A body row's eye: the body is shown in the viewport.</summary>
    [ObservableProperty] private bool isShown=true;
    [ObservableProperty] private bool isSelected;
    /// <summary>The row shows a name box instead of its name (F2 / Rename).</summary>
    [ObservableProperty] private bool isRenaming;
    [ObservableProperty] private string editName="";
    partial void OnIsExpandedChanged(bool value)
    {
        if(!value||loader is null)return;
        var load=loader;loader=null;
        var children=load().ToArray();Children.Clear();
        foreach(var child in children)Children.Add(child);
    }
}
