using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// A face or edge clicked in the main view for an open editor: the exact topology of the body and the clicked point, in the view's
/// (world) coordinates and in the body's own (the coordinates of its part).
/// </summary>
public sealed record ModelPick(OccurrencePath Path,BodyId Body,int Index,string Fingerprint,Vector3d? WorldPoint,Vector3d? LocalPoint);

/// <summary>
/// Picking in the main view for the editor windows (hole position, pattern direction, standard part position): the editor asks for a
/// face or an edge, the view highlights the faces or edges under the cursor, and the first exact pick is handed back. A click beside the
/// model keeps the pick waiting; Esc, another pick or closing the editor ends it with null.
/// </summary>
public partial class CadDocumentViewModel
{
    private TaskCompletionSource<ModelPick?>? modelPick;
    /// <summary>Raised with Face or Edge to start the view's exact pick for an editor, and with null to end it.</summary>
    public event EventHandler<TopologyKind?>? ModelPickRequested;
    public bool IsModelPickPending=>modelPick is not null;

    /// <summary>Waits for a face or edge picked in the main view; null when the pick is cancelled.</summary>
    public Task<ModelPick?> PickModelAsync(TopologyKind kind,string hint)
    {
        if(kind is not (TopologyKind.Face or TopologyKind.Edge))throw new ArgumentOutOfRangeException(nameof(kind));
        CancelModelPick();CancelSketchFacePick();
        if(IsDetached)return Task.FromResult<ModelPick?>(null);
        var pending=new TaskCompletionSource<ModelPick?>(TaskCreationOptions.RunContinuationsAsynchronously);modelPick=pending;
        ToolStatus=hint;
        ModelPickRequested?.Invoke(this,kind);
        return pending.Task;
    }
    public void CancelModelPick()
    {
        if(modelPick is not {} pending)return;
        modelPick=null;pending.TrySetResult(null);
        ModelPickRequested?.Invoke(this,null);
    }
    /// <summary>The view's exact pick: completes <see cref="PickModelAsync"/>.</summary>
    public void ReceiveModelPick(ModelPick pick)
    {
        if(modelPick is not {} pending)return;
        modelPick=null;ModelPickRequested?.Invoke(this,null);
        pending.TrySetResult(IsDetached?null:pick);
    }
    /// <summary>A click that hit no face or edge of the model: the pick goes on waiting.</summary>
    public void RejectModelPick()
    {
        if(modelPick is null)return;
        ToolStatus=Strings.ResourceManager.GetString("ModelPickMissed",Strings.Culture)??"Nothing picked there; click a face or edge of the model, or press Esc.";
    }

    /// <summary>The plane, axis or line of a picked face or edge, in the coordinates of its part; the document must not have changed since.</summary>
    public async Task<PickedGeometry> ResolveModelPickAsync(ModelPick pick,CancellationToken token=default)
    {
        if(IsDetached)throw new ObjectDisposedException(nameof(CadDocumentViewModel));
        var resolver=kernel as IPickedGeometryResolver??throw CadMessage.Failure("Ui.PickedGeometryResolverUnavailable","This kernel cannot resolve picked faces and edges.");
        using var capture=Session.Capture();var current=capture.Snapshot;
        var result=await resolver.ResolvePickedGeometryAsync(current,pick.Path,pick.Body,pick.Index,pick.Fingerprint,Session.Assets,token);
        token.ThrowIfCancellationRequested();
        if(IsDetached||Session.Snapshot.StateId!=current.StateId)throw new StaleDocumentException();
        return result;
    }
}
