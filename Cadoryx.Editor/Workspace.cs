using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Editor;

/// <summary>Explicitly owns document lifetimes; no ambient DI scope is assumed.</summary>
public sealed class CadWorkspace(IGeometryKernel kernel,IAssetStore assets,ISessionDispatcher dispatcher,DocumentRecoveryService? recovery=null) : IAsyncDisposable
{
    private readonly List<CadDocumentSession> documents=[];
    public IReadOnlyList<CadDocumentSession> Documents=>documents.AsReadOnly();
    public CadDocumentSession Create(string name)=>Attach(DocumentSnapshot.Create(name),null,blank:true);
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
