using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.History;

namespace Cadoryx.ViewModels;

/// <summary>
/// A face or edge selected in the main view at the face or edge selection level: the exact topology of the body, with, for an edge, a
/// face next to it (the support a chamfer asks for).
/// </summary>
public sealed record ModelSubshape(OccurrencePath Path,BodyId Body,int Index,string Fingerprint,TopologyKind Kind,string AdapterVersion,int? AdjacentFace=null);

/// <summary>
/// P9 (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md): faces and edges selected in the main view before a fillet, chamfer, shell or draft is
/// started become its first rows, as in other CAD programs; while such an editor is open, a face or edge selected in the main view joins it.
/// The selection holds for the state of the document it was made in.
/// </summary>
public partial class CadDocumentViewModel
{
    private DocumentStateId preselectionState;
    private ImmutableArray<ModelSubshape> preselection=[];
    /// <summary>Raised with the faces or edges that were added to the main view's selection.</summary>
    public event EventHandler<IReadOnlyList<ModelSubshape>>? PreselectionAdded;
    public ImmutableArray<ModelSubshape> PreselectedSubshapes=>!IsDetached&&preselectionState==Session.Snapshot.StateId?preselection:[];
    /// <summary>The view's faces or edges now selected; those not selected before are reported to the open editors.</summary>
    public void ReceivePreselection(IEnumerable<ModelSubshape> subshapes)
    {
        if(IsDetached)return;
        var before=PreselectedSubshapes.Select(s=>(s.Body,s.Index,s.Kind)).ToHashSet();
        var now=subshapes.DistinctBy(s=>(s.Body,s.Index,s.Kind)).ToImmutableArray();
        preselection=now;preselectionState=Session.Snapshot.StateId;
        var added=now.Where(s=>!before.Contains((s.Body,s.Index,s.Kind))).ToArray();
        if(added.Length>0)PreselectionAdded?.Invoke(this,added);
    }
    public void ClearPreselection(){preselection=[];preselectionState=default;}
    /// <summary>The body every preselected face or edge of this kind belongs to; null when there are none or they are on several bodies.</summary>
    public BodyId? PreselectedBody(TopologyKind kind)
    {
        var bodies=PreselectedSubshapes.Where(s=>s.Kind==kind).Select(s=>s.Body).Distinct().ToArray();
        return bodies.Length==1?bodies[0]:null;
    }
    /// <summary>A preselected face or edge as the exact reference an editor takes: on the result of the feature that made its body.</summary>
    public ExactTopologySelection? ExactOf(ModelSubshape subshape)
    {
        var snapshot=Session.Snapshot;
        if(!snapshot.Bodies.TryGetValue(subshape.Body,out var body)||body.Producer is not {} producer||!snapshot.Features.TryGetValue(producer,out var feature))return null;
        var result=feature.Result;
        if(result.Revision!=body.Geometry.Revision||result.AssetId!=body.Geometry.AssetId)return null;
        return new(snapshot.Id,producer,result.Revision,result.AssetId,subshape.Fingerprint,subshape.Index,
            subshape.Kind==TopologyKind.Edge?HistoryShapeKind.Edge:HistoryShapeKind.Face,subshape.AdapterVersion);
    }
    /// <summary>The support face of a preselected edge, as an exact reference.</summary>
    public ExactTopologySelection? AdjacentFaceOf(ModelSubshape edge)=>
        edge.Kind==TopologyKind.Edge&&edge.AdjacentFace is {} face&&ExactOf(edge with{Index=face,Kind=TopologyKind.Face,AdjacentFace=null}) is {} exact?exact:null;
    /// <summary>A main-view model pick as an exact topology selection on the feature that made its body.</summary>
    public ExactTopologySelection? ExactOf(ModelPick pick)
    {
        var adapter=string.IsNullOrWhiteSpace(pick.AdapterVersion)?
            (Session.Snapshot.Bodies.TryGetValue(pick.Body,out var b)&&b.Producer is {} p&&Session.Snapshot.Features.TryGetValue(p,out var f)?f.TopologyHistory?.AdapterVersion:null)??"occt-main-pick":
            pick.AdapterVersion;
        return ExactOf(new ModelSubshape(pick.Path,pick.Body,pick.Index,pick.Fingerprint,pick.Kind,adapter,pick.AdjacentFace));
    }
    /// <summary>The adjacent support face of an edge picked in the main view, as an exact reference.</summary>
    public ExactTopologySelection? AdjacentFaceOf(ModelPick pick)
    {
        if(pick.Kind!=TopologyKind.Edge||pick.AdjacentFace is not {} face)return null;
        return ExactOf(pick with{Index=face,Kind=TopologyKind.Face,AdjacentFace=null});
    }
}
