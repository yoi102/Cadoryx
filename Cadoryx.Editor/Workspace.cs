using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Editor;

/// <summary>Explicitly owns document lifetimes; no ambient DI scope is assumed.</summary>
public sealed class CadWorkspace(IGeometryKernel kernel,IAssetStore assets,ISessionDispatcher dispatcher,DocumentRecoveryService? recovery=null) : IAsyncDisposable
{
    private readonly List<CadDocumentSession> documents=[];
    public IReadOnlyList<CadDocumentSession> Documents=>documents.AsReadOnly();
    public CadDocumentSession Create(string name,DocumentSettings? settings=null)=>
        Attach(settings is null?DocumentSnapshot.Create(name):DocumentSnapshot.Create(name) with{Settings=settings},null,blank:true);
    /// <summary>
    /// A new untitled document that starts as a copy of a template (G6 of docs/CAD_WORKFLOW_COMPARISON.md, as SOLIDWORKS's part
    /// templates): its settings, parameters, parts and features, under a new identity and name. Like a new empty document it counts as
    /// unsaved, is saved with Save As, and holds nothing to recover until it is changed.
    /// </summary>
    public CadDocumentSession CreateFrom(DocumentSnapshot template,string name)
    {
        CadGuard.Name(name);
        var definitions=template.Definitions;
        // The top assembly carries the document's name when New made it; it takes the new name then.
        if(definitions.TryGetValue(template.RootAssemblyId,out var root)&&root is AssemblyDefinition assembly&&assembly.Name==template.Name)
            definitions=definitions.SetItem(template.RootAssemblyId,assembly with{Name=name});
        return Attach(template with{Id=DocumentId.New(),StateId=DocumentStateId.New(),Name=name,Definitions=definitions},null,blank:true);
    }
    public CadDocumentSession AttachRecovered(DocumentSnapshot snapshot,string? originalPath)
    {
        var session=Attach(snapshot);session.RecoveryOriginPath=originalPath;return session;
    }
    public CadDocumentSession Attach(DocumentSnapshot snapshot,string? filePath=null)=>Attach(snapshot,filePath,blank:false);
    private CadDocumentSession Attach(DocumentSnapshot snapshot,string? filePath,bool blank)
    {
        var session=new CadDocumentSession(snapshot,assets,kernel,dispatcher,filePath);
        // Marked before recovery tracks it, so no checkpoint can see the new empty document as work to keep.
        if(blank)session.BlankState=snapshot.StateId;
        documents.Add(session);recovery?.Track(session);return session;
    }
    public async Task CloseAsync(CadDocumentSession session)
    {
        if(!documents.Contains(session))return;
        if(recovery is not null)await recovery.ForgetAsync(session);
        await session.DisposeAsync();documents.Remove(session);
    }
    public async ValueTask DisposeAsync(){foreach(var session in documents.ToArray())await CloseAsync(session);}
}
