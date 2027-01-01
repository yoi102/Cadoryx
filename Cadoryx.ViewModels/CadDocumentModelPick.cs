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
public sealed record ModelPick(OccurrencePath Path,BodyId Body,int Index,string Fingerprint,Vector3d? WorldPoint,Vector3d? LocalPoint,TopologyKind Kind=TopologyKind.Face,bool Vertex=false,string? AdapterVersion=null,int? AdjacentFace=null);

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
    /// <summary>The pick now waiting takes an edge as well as a face (2026-12-09, A5: the rim of a hole as well as its wall).</summary>
    public bool ModelPickTakesEdges {get;private set;}
    /// <summary>The pick now waiting takes a vertex as well as an edge or a face (2026-12-09: the references of a datum).</summary>
    public bool ModelPickTakesVertices {get;private set;}

    /// <summary>Waits for a face or edge picked in the main view; null when the pick is cancelled.</summary>
    public Task<ModelPick?> PickModelAsync(TopologyKind kind,string hint)=>StartModelPick(kind,hint,false);
    /// <summary>
    /// Waits for a face or an edge picked in the main view, whichever is under the click (an edge wins near it, as OCCT ranks them); the
    /// pick's <see cref="ModelPick.Kind"/> says which. 2026-12-09 (A5): a fastener goes in a hole whose wall or rim is clicked.
    /// </summary>
    public Task<ModelPick?> PickModelFaceOrEdgeAsync(string hint)=>StartModelPick(TopologyKind.Face,hint,true);
    /// <summary>
    /// Waits for a face, an edge or a vertex picked in the main view, whichever is under the click (2026-12-09, step 2 of
    /// docs/CAD_WORKFLOW_COMPARISON.md 5.5: the references of a datum); a vertex is a pick with <see cref="ModelPick.Vertex"/>.
    /// </summary>
    public Task<ModelPick?> PickModelAnyAsync(string hint)=>StartModelPick(TopologyKind.Face,hint,true,true);
    private Task<ModelPick?> StartModelPick(TopologyKind kind,string hint,bool edgesToo,bool verticesToo=false)
    {
        if(kind is not (TopologyKind.Face or TopologyKind.Edge))throw new ArgumentOutOfRangeException(nameof(kind));
        CancelModelPick();CancelSketchFacePick();
        if(IsDetached)return Task.FromResult<ModelPick?>(null);
        var pending=new TaskCompletionSource<ModelPick?>(TaskCreationOptions.RunContinuationsAsynchronously);modelPick=pending;
        ModelPickTakesEdges=edgesToo;ModelPickTakesVertices=verticesToo;pickPrompt=ToolStatus=hint;
        OnPropertyChanged(nameof(CanChangeSelectionLevel));
        ModelPickRequested?.Invoke(this,kind);
        return pending.Task;
    }
    public void CancelModelPick()
    {
        if(modelPick is not {} pending)return;
        modelPick=null;ModelPickTakesEdges=ModelPickTakesVertices=false;pending.TrySetResult(null);
        EndPickPrompt();OnPropertyChanged(nameof(CanChangeSelectionLevel));
        ModelPickRequested?.Invoke(this,null);
    }
    /// <summary>The view's exact pick: completes <see cref="PickModelAsync"/>.</summary>
    public void ReceiveModelPick(ModelPick pick)
    {
        if(modelPick is not {} pending)return;
        modelPick=null;ModelPickTakesEdges=ModelPickTakesVertices=false;EndPickPrompt();OnPropertyChanged(nameof(CanChangeSelectionLevel));ModelPickRequested?.Invoke(this,null);
        pending.TrySetResult(IsDetached?null:pick);
    }
    /// <summary>A click that hit no face or edge of the model: the pick goes on waiting.</summary>
    public void RejectModelPick()
    {
        if(modelPick is null)return;
        pickPrompt=ToolStatus=Strings.ResourceManager.GetString("ModelPickMissed",Strings.Culture)??"Nothing picked there; click a face or edge of the model, or press Esc.";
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

    /// <summary>
    /// A point picked on an edge of the model (G8 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09): the nearer end of a straight edge, the
    /// centre of a round one. In the view's (world) coordinates and in those of the picked body's part; null when the pick is cancelled.
    /// </summary>
    public async Task<PickedModelPoint?> PickModelPointAsync(string hint,CancellationToken token=default)
    {
        var pick=await PickModelAsync(TopologyKind.Edge,hint);
        if(pick is null)return null;
        var picked=await ResolveModelPickAsync(pick,token);
        var local=picked.Kind==PickedGeometryKind.Line&&picked.End is {} end&&pick.LocalPoint is {} at&&(at-end).Length<(at-picked.Point).Length?end:picked.Point;
        return new(WorldOf(pick.Path).Apply(local),local,Session.Snapshot.Bodies[pick.Body].PartId);
    }
    /// <summary>An axis picked on an edge of the model: a straight edge from its start, or a round edge's axis through its centre; in the view's coordinates.</summary>
    public async Task<(Vector3d Point,Vector3d Direction)?> PickModelAxisAsync(string hint,CancellationToken token=default)
    {
        var pick=await PickModelAsync(TopologyKind.Edge,hint);
        if(pick is null)return null;
        var picked=await ResolveModelPickAsync(pick,token);
        if(picked.Kind==PickedGeometryKind.Plane)
            throw new CadValidationException(Strings.ResourceManager.GetString("RevolveAxisNeedsLine",Strings.Culture)??"Pick a straight edge or a round edge: a face has no axis.");
        var world=WorldOf(pick.Path);
        return (world.Apply(picked.Point),world.Rotation.Rotate(picked.Direction).Normalized());
    }
    private RigidTransform3d WorldOf(OccurrencePath path)=>Session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;
}

/// <summary>A point picked on the model, in the view's coordinates and in those of the part of the body it is on.</summary>
public sealed record PickedModelPoint(Vector3d World,Vector3d Local,DefinitionId Part)
{
    /// <summary>The point in the coordinates of a part: its own when it is on a body of that part, else through the part's first instance.</summary>
    public Vector3d In(DocumentSnapshot snapshot,DefinitionId part)=>part==Part?Local:
        snapshot.EnumerateOccurrences().FirstOrDefault(o=>o.DefinitionId==part) is {} occurrence?occurrence.WorldTransform.Inverse().Apply(World):Local;
}
