using Cadoryx.Db;
using Cadoryx.Commands;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.History;
using Cadoryx.Commands.History;

namespace Cadoryx.Editor;

public interface ISessionDispatcher { Task InvokeAsync(Action action); }
/// <summary>For headless applications; WPF must provide its Dispatcher implementation.</summary>
public sealed class InlineSessionDispatcher : ISessionDispatcher
{
    public Task InvokeAsync(Action action){action();return Task.CompletedTask;}
}
public sealed class StaleDocumentException : InvalidOperationException
{
    private const string Text="The document changed while this operation was being prepared.";
    public StaleDocumentException():base(Text){new CadMessage("Commands.DocumentChangedWhilePreparing",Text).On(this);}
}
public sealed record CadDocumentCommandActivity(string Verb,string Name,string DocumentName);
/// <summary>
/// Who started the commands of an async flow (2026-12-14: an AI turn). A step committed while an author is current keeps it, so the author
/// can later find its own steps on the undo stack by identity: whatever else was committed meanwhile and however full the history is.
/// </summary>
public sealed class CadHistoryAuthor
{
    private static readonly AsyncLocal<CadHistoryAuthor?> current=new();
    /// <summary>The author of the commands the calling async flow starts, if any.</summary>
    public static CadHistoryAuthor? Current=>current.Value;
    /// <summary>Makes this the author of the commands the calling flow starts until the scope is disposed.</summary>
    public Scope Enter(){var previous=current.Value;current.Value=this;return new(previous);}
    /// <summary>Puts the previous author back; a default scope changes nothing.</summary>
    public readonly struct Scope:IDisposable
    {
        private readonly CadHistoryAuthor? previous;private readonly bool entered;
        internal Scope(CadHistoryAuthor? previous){this.previous=previous;entered=true;}
        public void Dispose(){if(entered)current.Value=previous;}
    }
}

public sealed class DocumentCapture(DocumentSnapshot snapshot,DocumentAssetLease lease,bool isDirty=false,string? filePath=null) : IDisposable
{
    public DocumentSnapshot Snapshot { get; }=snapshot;
    public bool IsDirty {get;}=isDirty;
    public string? FilePath {get;}=filePath;
    public void Dispose()=>lease.Dispose();
}
public sealed class CadDocumentSession : IAsyncDisposable
{
    private readonly object gate=new();
    private readonly IGeometryKernel kernel;
    private readonly ISessionDispatcher dispatcher;
    private readonly CancellationTokenSource lifetime=new();
    private readonly SemaphoreSlim saveQueue=new(1,1);
    private readonly List<HistoryEntry> undo=[];
    private readonly List<HistoryEntry> redo=[];
    private DocumentSnapshot snapshot;
    private DocumentSnapshot? historyView;
    private FeatureCursor? featureCursor;
    private DocumentAssetLease currentLease;
    private DocumentStateId? savedState;
    private long generation;
    private bool closing;
    private int operations;
    private TaskCompletionSource drained=CompletedSource();
    private Task? disposeTask;
    public IAssetStore Assets { get; }
    public Guid SessionId {get;}=Guid.NewGuid();
    public string? RecoveryOriginPath {get;internal set;}
    /// <summary>
    /// The state of a document that New made empty. A new document counts as unsaved from the start, but while it is still in this state it
    /// holds nothing to recover: recovery keeps no snapshot of it, or every start after a crash would offer an empty document.
    /// </summary>
    public DocumentStateId? BlankState {get;internal set;}
    public int HistoryLimit { get; set; }=50;
    public long HistoryAssetBudgetBytes {get;private set;}=512L*1024*1024;
    public DocumentHistoryUsage HistoryUsage {get{lock(gate)return MeasureHistory();}}
    public event EventHandler<DocumentChangeSet>? Changed;
    public event EventHandler<CadDocumentCommandActivity>? CommandCommitted;
    public event EventHandler? StatusChanged;
    public event EventHandler<Exception>? ObserverFailed;
    public string? FilePath { get; private set; }
    public DocumentSnapshot Snapshot {get{lock(gate)return snapshot;}}
    public DocumentSnapshot DisplaySnapshot {get{lock(gate)return historyView??snapshot;}}
    public FeatureCursor? FeatureCursor {get{lock(gate)return featureCursor;}}
    public bool IsRolledBack {get{lock(gate)return featureCursor is not null;}}
    public long Generation {get{lock(gate)return generation;}}
    public bool IsDirty {get{lock(gate)return snapshot.StateId!=savedState;}}
    public bool CanUndo {get{lock(gate)return !closing&&undo.Count>0;}}
    public bool CanRedo {get{lock(gate)return !closing&&redo.Count>0;}}
    /// <summary>Names of the steps Undo would revert, most recent first.</summary>
    public IReadOnlyList<string> UndoNames {get{lock(gate)return undo.AsEnumerable().Reverse().Select(e=>e.Name).ToArray();}}
    /// <summary>Names of the steps Redo would reapply, next first.</summary>
    public IReadOnlyList<string> RedoNames {get{lock(gate)return redo.AsEnumerable().Reverse().Select(e=>e.Name).ToArray();}}
    public bool IsClosing {get{lock(gate)return closing;}}
    public bool IsBusy {get{lock(gate)return operations>0;}}
    /// <summary>When enabled, 3D edits mark drawing projections deferred instead of running HLR synchronously on every modeling edit.</summary>
    public bool DeferDrawingUpdates {get;set;}
    /// <summary>When enabled, unambiguous face/edge topology references are automatically re-matched across parametric rebuilds.</summary>
    public bool AutoRematchTopology {get;set;}

    public CadDocumentSession(DocumentSnapshot initial,IAssetStore assets,IGeometryKernel kernel,ISessionDispatcher dispatcher,string? path=null)
    {
        initial.Validate();Assets=assets;this.kernel=kernel;this.dispatcher=dispatcher;snapshot=initial;
        currentLease=new(initial,assets);FilePath=path;savedState=path is null?null:initial.StateId;
    }
    public DocumentCapture Capture()
    {
        lock(gate){ThrowIfClosing();return new(snapshot,new(snapshot,Assets),snapshot.StateId!=savedState,FilePath);}
    }
    public Task RollbackFeaturesAsync(DefinitionId part,int position)=>RollbackFeaturesAsync(part,position,CancellationToken.None);
    public Task RollbackFeaturesAsync(DefinitionId part,int position,CancellationToken token,DocumentHistoryExpectation? expectation=null)=>dispatcher.InvokeAsync(()=>
    {
        lock(gate)
        {
            token.ThrowIfCancellationRequested();ThrowIfClosing();expectation?.Validate(snapshot,featureCursor);
            var cursor=new FeatureCursor(snapshot.StateId,part,position);
            var view=FeatureTimeline.Preview(snapshot,cursor);
            if(position==((PartDefinition)snapshot.Definitions[part]).Features.Length){featureCursor=null;historyView=null;}
            else{featureCursor=cursor;historyView=view;}
            generation++;
        }
        Notify(StatusChanged);
    });
    public Task ReturnToHistoryEndAsync()=>ReturnToHistoryEndAsync(CancellationToken.None);
    public Task ReturnToHistoryEndAsync(CancellationToken token,DocumentHistoryExpectation? expectation=null)=>dispatcher.InvokeAsync(()=>
    {
        lock(gate){token.ThrowIfCancellationRequested();ThrowIfClosing();expectation?.Validate(snapshot,featureCursor);if(featureCursor is null)return;featureCursor=null;historyView=null;generation++;}
        Notify(StatusChanged);
    });
    public Task ExecuteAsync(ICadDocumentCommand command,CancellationToken cancellationToken=default)=>ExecuteAsync(command,cancellationToken,null);
    public async Task ExecuteAsync(ICadDocumentCommand command,CancellationToken cancellationToken,DocumentCommandExpectation? expectation)
    {
        DocumentCommandContext context;DocumentAssetLease inputLease;CancellationTokenSource linked;
        // Read before the first await: the author belongs to the flow that started the command.
        var author=CadHistoryAuthor.Current;
        lock(gate)
        {
            ThrowIfClosing();
            linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,lifetime.Token);
            try
            {
                linked.Token.ThrowIfCancellationRequested();expectation?.Validate(snapshot);
                if(!snapshot.Extensions.IsDefaultOrEmpty)throw new CadMessage("Commands.UnsupportedExtensionReadOnly","This document contains unsupported extension data and is read-only.").On(new NotSupportedException("This document contains unsupported extension data and is read-only."));
                if(featureCursor is not null&&(command is not IFeatureCursorCommand cursorCommand||cursorCommand.Cursor!=featureCursor))
                    throw new CadValidationException(Cadoryx.Lang.Strings.Strings.HistoryEditRequiresEnd);
                inputLease=new(snapshot,Assets);
                context=new(snapshot,generation,Assets,kernel,DeferDrawingUpdates,AutoRematchTopology);StartOperation();
            }
            catch{linked.Dispose();throw;}
        }
        using var linkedScope=linked;
        try
        {
            using(inputLease)
            using(var drawn=await UpdateAssociatedSections.PrepareCommandAsync(command,context,linked.Token).ConfigureAwait(false))
            {
                linked.Token.ThrowIfCancellationRequested();drawn.Snapshot.Validate();
                await dispatcher.InvokeAsync(()=>
                {
                    DocumentChangeSet? change=null;
                    CadDocumentCommandActivity? activity=null;
                    lock(gate)
                    {
                        linked.Token.ThrowIfCancellationRequested();ThrowIfClosing();
                        if(context.Generation!=generation||context.Snapshot.Id!=snapshot.Id)throw new StaleDocumentException();
                        var next=drawn.Snapshot;
                        // An edit above the cursor (P13, 2026-12-09) leaves the history rolled back where it was; an insertion returns to the end.
                        bool keepsCursor=featureCursor is not null&&command is IFeatureCursorCommand{KeepsCursor:true};
                        if(featureCursor is not null&&command is not IFeatureCursorCommand{HandlesCompletion:true})
                            next=keepsCursor?FeatureTimeline.CompleteEdit(snapshot,next,featureCursor):FeatureTimeline.CompleteInsertion(snapshot,next,featureCursor);
                        next.Validate();
                        if(ReferenceEquals(next,snapshot)||next.StateId==snapshot.StateId)return;
                        if(next.Id!=snapshot.Id)throw new CadValidationException("A command cannot replace document identity.");
                        var keptCursor=keepsCursor?featureCursor! with{State=next.StateId}:null;var keptView=keptCursor is null?null:FeatureTimeline.Preview(next,keptCursor);
                        using var candidate=new CommitResources(snapshot,next,Assets);
                        var entry=candidate.CreateEntry(command.Name,author);
                        var nextLease=candidate.TakeCurrentLease();
                        var previous=snapshot;snapshot=next;generation++;
                        featureCursor=keptCursor;historyView=keptView;
                        currentLease.Dispose();currentLease=nextLease;
                        foreach(var old in redo)old.Dispose();redo.Clear();
                        undo.Add(entry);TrimHistory();
                        change=DocumentChangeSet.Between(previous,next,generation);
                        activity=new("Executed",command.Name,next.Name);
                    }
                    if(change is not null)
                    {
                        Publish(change);
                        PublishCommand(activity!);
                    }
                }).ConfigureAwait(false);
            }
        }
        finally
        {
            try{await dispatcher.InvokeAsync(()=>Notify(StatusChanged)).ConfigureAwait(false);}
            catch(OperationCanceledException){}
            catch(ObjectDisposedException){}
            finally{lock(gate)EndOperation();}
        }
    }
    public Task UndoAsync()=>MoveHistoryAsync(undo,redo,false);
    public Task RedoAsync()=>MoveHistoryAsync(redo,undo,true);
    public Task UndoAsync(CancellationToken token,DocumentCommandExpectation? expectation=null)=>MoveHistoryAsync(undo,redo,false,token,expectation);
    public Task RedoAsync(CancellationToken token,DocumentCommandExpectation? expectation=null)=>MoveHistoryAsync(redo,undo,true,token,expectation);
    /// <summary>How many steps on top of the undo stack <paramref name="author"/> committed, counted down to the first step of anyone else.</summary>
    public int CountUndoStepsOnTop(CadHistoryAuthor author)
    {
        ArgumentNullException.ThrowIfNull(author);
        lock(gate){int count=0;for(int i=undo.Count-1;i>=0&&ReferenceEquals(undo[i].Author,author);i--)count++;return count;}
    }
    /// <summary>Whether any step <paramref name="author"/> committed can still be undone, wherever it lies in the undo stack.</summary>
    public bool HasUndoStepsBy(CadHistoryAuthor author)
    {
        ArgumentNullException.ThrowIfNull(author);
        lock(gate)return undo.Any(e=>ReferenceEquals(e.Author,author));
    }
    /// <summary>
    /// Undoes the top step when <paramref name="author"/> committed it, checked in the same lock as the undo itself, so a step anyone else
    /// committed meanwhile is never taken back; false, changing nothing, when the top step is someone else's or there is none.
    /// </summary>
    public async Task<bool> UndoStepByAsync(CadHistoryAuthor author,CancellationToken token=default)
    {
        ArgumentNullException.ThrowIfNull(author);
        bool moved=false;
        await MoveHistoryAsync(undo,redo,false,token,null,entry=>moved=ReferenceEquals(entry.Author,author)).ConfigureAwait(false);
        return moved;
    }
    private Task MoveHistoryAsync(List<HistoryEntry> from,List<HistoryEntry> to,bool forward,CancellationToken token=default,DocumentCommandExpectation? expectation=null,
        Func<HistoryEntry,bool>? accept=null)=>dispatcher.InvokeAsync(()=>
    {
        DocumentChangeSet? change=null;
        CadDocumentCommandActivity? activity=null;
        lock(gate)
        {
            token.ThrowIfCancellationRequested();expectation?.Validate(snapshot);
            ThrowIfClosing();if(from.Count==0)return;
            var entry=from[^1];if(accept is not null&&!accept(entry))return;
            var next=forward?entry.After:entry.Before;
            var lease=new DocumentAssetLease(next,Assets);var previous=snapshot;
            from.RemoveAt(from.Count-1);to.Add(entry);snapshot=next;featureCursor=null;historyView=null;generation++;
            currentLease.Dispose();currentLease=lease;
            TrimHistory();
            change=DocumentChangeSet.Between(previous,next,generation);
            activity=new(forward?"Redo":"Undo",entry.Name,next.Name);
        }
        Publish(change);
        PublishCommand(activity!);
    });
    /// <summary>Session-only limits. Oldest undo, then farthest redo entries are discarded.</summary>
    public Task ConfigureHistoryAsync(int entryLimit,long assetBudgetBytes)
    {
        if(entryLimit is < 1 or > 5000)throw new ArgumentOutOfRangeException(nameof(entryLimit));
        if(assetBudgetBytes<0)throw new ArgumentOutOfRangeException(nameof(assetBudgetBytes));
        return dispatcher.InvokeAsync(()=>
        {
            lock(gate){ThrowIfClosing();HistoryLimit=entryLimit;HistoryAssetBudgetBytes=assetBudgetBytes;TrimHistory();}
            Notify(StatusChanged);
        });
    }
    public Task ClearHistoryAsync()=>dispatcher.InvokeAsync(()=>
    {
        lock(gate){ThrowIfClosing();foreach(var e in undo.Concat(redo))e.Dispose();undo.Clear();redo.Clear();}
        Notify(StatusChanged);
    });
    private DocumentHistoryUsage MeasureHistory()
    {
        var current=snapshot.ReferencedAssets().ToHashSet();
        var sizes=new Dictionary<AssetId,long>();
        foreach(var entry in undo.Concat(redo))
            foreach(var pair in entry.AssetSizes)
                if(!current.Contains(pair.Key))sizes.TryAdd(pair.Key,pair.Value);
        return new(undo.Count,redo.Count,sizes.Count,sizes.Values.Sum(),HistoryLimit,HistoryAssetBudgetBytes);
    }
    private void TrimHistory()
    {
        // Count shared payloads once; evict only from the ends that preserve the reachable chain.
        var current=snapshot.ReferencedAssets().ToHashSet();
        var refs=new Dictionary<AssetId,(int Count,long Bytes)>();long bytes=0;
        foreach(var entry in undo.Concat(redo))foreach(var (id,size) in entry.AssetSizes)
        {
            if(current.Contains(id))continue;
            if(refs.TryGetValue(id,out var found))refs[id]=(found.Count+1,size);
            else{refs[id]=(1,size);bytes=checked(bytes+size);}
        }
        while(undo.Count+redo.Count>Math.Max(1,HistoryLimit)||bytes>HistoryAssetBudgetBytes)
        {
            var list=undo.Count>0?undo:redo;if(list.Count==0)break;
            var oldest=list[0];list.RemoveAt(0);
            foreach(var id in oldest.AssetSizes.Keys)
                if(refs.TryGetValue(id,out var found))
                {
                    if(found.Count==1){refs.Remove(id);bytes-=found.Bytes;}
                    else refs[id]=(found.Count-1,found.Bytes);
                }
            oldest.Dispose();
        }
    }
    public async Task SaveAsync(IDocumentStorage storage,string path,CancellationToken cancellationToken=default)
    {
        CancellationTokenSource linked;
        lock(gate){ThrowIfClosing();linked=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,lifetime.Token);StartOperation();}
        using var linkedScope=linked;
        bool entered=false;
        try
        {
            await saveQueue.WaitAsync(linked.Token).ConfigureAwait(false);entered=true;
            using var capture=Capture();
            await storage.SaveAsync(capture.Snapshot,Assets,path,linked.Token).ConfigureAwait(false);
            await dispatcher.InvokeAsync(()=>
            {
                lock(gate){if(closing)return;FilePath=Path.GetFullPath(path);savedState=capture.Snapshot.StateId;}
                Notify(StatusChanged);
            }).ConfigureAwait(false);
        }
        finally {if(entered)saveQueue.Release();lock(gate)EndOperation();}
    }
    public async Task<DocumentFileReceipt> WriteFileAsync(IDocumentFileService files, DocumentFileRequest request,
        DocumentCommandExpectation expectation, CancellationToken cancellationToken = default)
    {
        CancellationTokenSource linked;
        lock (gate)
        {
            ThrowIfClosing();
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            try { linked.Token.ThrowIfCancellationRequested(); expectation.Validate(snapshot); StartOperation(); }
            catch { linked.Dispose(); throw; }
        }
        using var linkedScope = linked;
        bool entered = false;
        try
        {
            await saveQueue.WaitAsync(linked.Token).ConfigureAwait(false); entered = true;
            DocumentCapture capture;
            lock (gate)
            {
                linked.Token.ThrowIfCancellationRequested(); ThrowIfClosing(); expectation.Validate(snapshot);
                if (featureCursor is not null && request.Kind != "save")
                    throw new CadValidationException(Cadoryx.Lang.Strings.Strings.HistoryExportRequiresEnd);
                capture = new(snapshot, new(snapshot, Assets), snapshot.StateId != savedState, FilePath);
            }
            using (capture)
            {
                var receipt = await files.WriteAsync(capture.Snapshot, Assets, request, linked.Token).ConfigureAwait(false);
                if (receipt.DocumentId != capture.Snapshot.Id || receipt.StateId != capture.Snapshot.StateId ||
                    receipt.Kind != request.Kind || !string.Equals(receipt.Path, Path.GetFullPath(request.Path), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("File service returned an inconsistent receipt.");
                if (request.Kind == "save") await dispatcher.InvokeAsync(() =>
                {
                    lock (gate) { if (closing) return; FilePath = receipt.Path; savedState = capture.Snapshot.StateId; }
                    Notify(StatusChanged);
                }).ConfigureAwait(false);
                return receipt;
            }
        }
        finally { if (entered) saveQueue.Release(); lock (gate) EndOperation(); }
    }
    public ValueTask DisposeAsync()
    {
        lock(gate)
        {
            if(disposeTask is not null)return new(disposeTask);
            closing=true;generation++;lifetime.Cancel();
            return new(disposeTask=DisposeCoreAsync(drained.Task));
        }
    }
    private async Task DisposeCoreAsync(Task pending)
    {
        await pending.ConfigureAwait(false);
        await dispatcher.InvokeAsync(()=>
        {
            lock(gate){currentLease.Dispose();foreach(var e in undo)e.Dispose();foreach(var e in redo)e.Dispose();undo.Clear();redo.Clear();}
            Changed=null;CommandCommitted=null;StatusChanged=null;
        }).ConfigureAwait(false);
        lifetime.Dispose();saveQueue.Dispose();
    }
    private void StartOperation(){if(operations++==0)drained=new(TaskCreationOptions.RunContinuationsAsynchronously);}
    private void EndOperation(){if(--operations==0)drained.TrySetResult();}
    private static TaskCompletionSource CompletedSource(){var s=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);s.SetResult();return s;}
    private void ThrowIfClosing()=>ObjectDisposedException.ThrowIf(closing,this);
    private void Publish(DocumentChangeSet change)
    {
        foreach(var observer in Changed?.GetInvocationList()??[])
            try{((EventHandler<DocumentChangeSet>)observer)(this,change);}catch(Exception ex){ReportObserver(ex);}
        Notify(StatusChanged);
    }
    private void PublishCommand(CadDocumentCommandActivity activity)
    {
        foreach(var observer in CommandCommitted?.GetInvocationList()??[])
            try{((EventHandler<CadDocumentCommandActivity>)observer)(this,activity);}catch(Exception ex){ReportObserver(ex);}
    }
    private void Notify(EventHandler? handlers)
    {
        foreach(var observer in handlers?.GetInvocationList()??[])
            try{((EventHandler)observer)(this,EventArgs.Empty);}catch(Exception ex){ReportObserver(ex);}
    }
    private void ReportObserver(Exception ex){try{ObserverFailed?.Invoke(this,ex);}catch{/* An observer cannot roll back a committed document. */}}
    private sealed class HistoryEntry(string name,DocumentSnapshot before,DocumentSnapshot after,DocumentAssetLease a,DocumentAssetLease b,
        IReadOnlyDictionary<AssetId,long> assetSizes,CadHistoryAuthor? author) : IDisposable
    {
        public IReadOnlyDictionary<AssetId,long> AssetSizes {get;}=assetSizes;
        public string Name {get;}=name;
        /// <summary>Who started the command that made this step; it stays with the step through undo and redo.</summary>
        public CadHistoryAuthor? Author {get;}=author;
        public DocumentSnapshot Before {get;}=before;
        public DocumentSnapshot After {get;}=after;
        public void Dispose(){a.Dispose();b.Dispose();}
    }
    private sealed class CommitResources : IDisposable
    {
        private DocumentAssetLease? before;private DocumentAssetLease? after;private DocumentAssetLease? current;
        private readonly DocumentSnapshot a,b;
        public CommitResources(DocumentSnapshot a,DocumentSnapshot b,IAssetStore store)
        {
            this.a=a;this.b=b;
            try{before=new(a,store);after=new(b,store);current=new(b,store);}catch{Dispose();throw;}
        }
        public HistoryEntry CreateEntry(string name,CadHistoryAuthor? author)
        {
            var sizes=before!.PayloadSizes().Concat(after!.PayloadSizes()).DistinctBy(p=>p.Key).ToDictionary(p=>p.Key,p=>p.Value);
            var e=new HistoryEntry(name,a,b,before,after,sizes,author);before=null;after=null;return e;
        }
        public DocumentAssetLease TakeCurrentLease(){var result=current!;current=null;return result;}
        public void Dispose(){before?.Dispose();after?.Dispose();current?.Dispose();}
    }
}
