using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    // The OCCT.CSharp.Wrapper adapter names are stored in documents and name the format that came with preview.2; preview.3 (p68), preview.4 (p70), preview.5 (p75),
    // preview.18 (p97), preview.24 (p105), preview.25 (p106 / nuget.org), preview.28 (p113 / nuget.org) and preview.29 (p114 / nuget.org) wrap the same OCCT 8.0.1 topology and needed no change here, so they stay unchanged and existing files keep resolving.
    public const string HistoryAdapterVersion="OCCT.CSharp.Wrapper 8.0.1-preview.2 / full-topology-brep-axis-v2";
    internal static bool IsTopologySelectionAdapter(string value)=>value==HistoryAdapterVersion;
    public const string DefeatureHistoryAdapterVersion="OCCT.CSharp.Wrapper 8.0.1-preview.2 / full-topology-brep-defeature-v1";
    private static bool IsDefeatureHistoryAdapter(string value)=>value==DefeatureHistoryAdapterVersion;
    private sealed record DefeatureHistoryEvidence(ImmutableArray<int> DeletedFaces);

    private static void ConfirmDefeatureHistoryEvidence(TopologySnapshot source,LocalFeatureResult operation,DefeatureHistoryEvidence evidence)
    {
        if(operation.Diagnostics.Operation!=global::Cadoryx.NativeOcct.Features.LocalFeatureOperation.Defeature||
            !operation.Diagnostics.AlgorithmDone||!operation.Diagnostics.ShapeIsValid||
            !operation.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution)||
            !Equals(operation.Source,source.Identity)||operation.SourceFingerprint!=source.Fingerprint||
            evidence.DeletedFaces.IsDefaultOrEmpty||evidence.DeletedFaces.Length>256||
            evidence.DeletedFaces.Distinct().Count()!=evidence.DeletedFaces.Length)
            throw CadMessage.Failure("Kernel.DefeatureProvenanceUnverified","Unverified defeature history provenance.");
        var tracked=source.Topology.Where(slot=>slot.Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE or global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX)
            .ToDictionary(slot=>slot.Selection.Index);
        var covered=new HashSet<int>();
        foreach(var row in operation.History)
        {
            if(row.Source is not {} origin||origin.PlanId!=operation.PlanId||origin.ArgumentIndex!=0||
                !tracked.TryGetValue(origin.TopologyIndex,out var slot)||origin.Kind!=slot.Kind)
                throw CadMessage.Failure("Kernel.DefeatureSourceHistoryInvalid","Invalid defeature full-subshape source history.");
            covered.Add(origin.TopologyIndex);
        }
        if(!covered.SetEquals(tracked.Keys))throw CadMessage.Failure("Kernel.DefeatureHistoryIncomplete","Defeature history does not account for every source face, edge and vertex.");
        foreach(var index in evidence.DeletedFaces)
        {
            if(!tracked.TryGetValue(index,out var slot)||slot.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
                throw CadMessage.Failure("Kernel.DefeatureDeletionNotSourceFace","Defeature deletion evidence is not an exact source face.");
            var rows=operation.History.Where(row=>row.Source!.Value.TopologyIndex==index).ToArray();
            if(rows.Length==0||rows.Any(row=>row.Kind!=LocalFeatureHistoryKind.Deleted||row.Shape is not null||row.ResultTopologyIndex is not null))
                throw CadMessage.Failure("Kernel.DefeatureDeletionUnconfirmed","Defeature history did not confirm the complete explicit deletion set.");
        }
    }

    private GeometryResult EvaluateLocal(LocalFeatureRecipe local,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(local.Source,assets);
        using var source=TopologySnapshot.Create(shape);
        var selected=local.Edges().Select(pair=>
        {
            var edges=FindSemantic(source,local.Box,TopologyKind.Edge,pair.First,pair.Second);
            if(edges.Length!=1)throw CadMessage.Failure("Kernel.LocalEdgeMissing","Local edge is missing or ambiguous. Reselect it.");
            return(pair.First,Index:edges[0]);
        }).ToArray();
        LocalFeatureResult Build()
        {
            if(local.Operation==Cadoryx.Db.Features.LocalFeatureOperation.Fillet)
                return ContourFilletRecipe.Create(source,selected.Select(edge=>local.EndRadius is {} end
                    ?FilletContourProgram.FromLaw(source.Select(edge.Index),ScalarLawDefinition.Linear(new(0,1),local.Size,end))
                    :FilletContourProgram.Constant(source.Select(edge.Index),local.Size)).ToArray()).Build(source);
            var chamfers=selected.Select(edge=>
            {
                var faces=FindSemantic(source,local.Box,TopologyKind.Face,edge.First,null);
                if(faces.Length!=1)throw CadMessage.Failure("Kernel.ChamferSupportFaceMissing","Chamfer support face is missing or ambiguous.");
                return local.SecondDistance is {} second
                    ?new ChamferContourProgram(source.Select(edge.Index),source.Select(faces[0]),ChamferDimensions.TwoDistances,local.Size,second)
                    :new ChamferContourProgram(source.Select(edge.Index),source.Select(faces[0]),ChamferDimensions.Symmetric,local.Size);
            }).ToArray();
            return ContourChamferRecipe.Create(source,chamfers).Build(source);
        }
        return FinishLocal(local.Source,source,Build(),assets,token);
    }

    private GeometryResult EvaluateHistoryFillet(HistoryFilletRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        using var source=TopologySnapshot.Create(shape);
        if(recipe.FullTopologyIndex>=source.Topology.Count||source.Topology[recipe.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)
            throw CadMessage.Failure("Kernel.BoundEdgeNotInTarget","Bound edge is not present in the exact target BRep.");
        var edge=source.Select(recipe.FullTopologyIndex);
        var program=recipe.EndRadius is {} end
            ?FilletContourProgram.FromLaw(edge,ScalarLawDefinition.Linear(new(0,1),recipe.Radius,end))
            :FilletContourProgram.Constant(edge,recipe.Radius);
        return FinishLocal(recipe.Source,source,
            ContourFilletRecipe.Create(source,[program]).Build(source),assets,token);
    }

    private GeometryResult EvaluateHistoryChamfer(HistoryChamferRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        using var source=TopologySnapshot.Create(shape);
        if(recipe.FullTopologyIndex>=source.Topology.Count||source.Topology[recipe.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE||
            recipe.SupportFaceIndex>=source.Topology.Count||source.Topology[recipe.SupportFaceIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
            throw CadMessage.Failure("Kernel.BoundChamferEdgeMissing","Bound chamfer edge or support face is missing.");
        var edge=source.Select(recipe.FullTopologyIndex);
        var face=source.Select(recipe.SupportFaceIndex);
        var program=recipe.SecondDistance is {} second
            ?new ChamferContourProgram(edge,face,ChamferDimensions.TwoDistances,recipe.Distance,second)
            :new ChamferContourProgram(edge,face,ChamferDimensions.Symmetric,recipe.Distance);
        return FinishLocal(recipe.Source,source,ContourChamferRecipe.Create(source,[program]).Build(source),assets,token);
    }

    /// <summary>Finishes with history when the native operation proved one; otherwise releases it and returns null.</summary>
    private static GeometryResult? FinishTraced(GeometryAssetRef source,TopologySnapshot map,LocalFeatureResult operation,IAssetStore assets,CancellationToken token,
        IReadOnlyList<TopologySnapshot>? tools=null,params CadDiagnostic[] diagnostics)
    {
        if(!operation.Diagnostics.AlgorithmDone||!operation.Diagnostics.ShapeIsValid||!operation.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution)){operation.Dispose();return null;}
        return FinishLocal(source,map,operation,assets,token,tools,null,diagnostics);
    }
    private static GeometryResult FinishLocal(GeometryAssetRef sourceGeometry,TopologySnapshot source,LocalFeatureResult operation,IAssetStore assets,CancellationToken token,IReadOnlyList<TopologySnapshot>? derivedTools=null,DefeatureHistoryEvidence? defeatureEvidence=null,params CadDiagnostic[] diagnostics)
    {
        using(operation)
        {
        token.ThrowIfCancellationRequested();
        if(defeatureEvidence is not null)
        {
            if(derivedTools is not null)throw CadMessage.Failure("Kernel.DefeatureNeedsOneOperand","Defeaturing must have one exact source operand.");
            ConfirmDefeatureHistoryEvidence(source,operation,defeatureEvidence);
        }
        ImmutableArray<CadDiagnostic> styleDiagnostics=defeatureEvidence is null?[..diagnostics]:
            [new("STYLE.UNSUPPORTED","Removed and healed faces have no verified source style correspondence.")];
        using var stored=OcctGeometryBridge.StoreShape(operation.RequireShape(),assets);
        using var reopened=OcctGeometryBridge.ReadShape(stored.Geometry,assets);
        using var result=TopologySnapshot.Create(reopened);
        using var live=TopologySnapshot.Create(operation.RequireShape());
        GeometryResult WithoutHistory(string reason)
        {
            token.ThrowIfCancellationRequested();
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),styleDiagnostics.Add(new("HISTORY.UNSUPPORTED",reason)));
        }
        // BRep may normalize representation (notably chamfer p-curves). Verify each
        // full-map slot after normalization; no nearest match or index fallback.
        if(!live.Topology.Select(t=>(t.Kind,t.Orientation,t.ParentIndex)).SequenceEqual(result.Topology.Select(t=>(t.Kind,t.Orientation,t.ParentIndex))))
            return WithoutHistory("BRep roundtrip changed the topology map; automatic history propagation is disabled.");
        // Equal whole bodies have equal members, since their members are listed in the same order; only otherwise is each of them looked at.
        if(!SameWhole(live,result))foreach(var t in live.Topology)
        {
            token.ThrowIfCancellationRequested();
            using var a=live.CopySubshape(t.Selection);using var b=result.CopySubshape(result.Select(t.Selection.Index));
            if(!BrepDirectionRoundtrip.Matches(CanonicalBrep(a),CanonicalBrep(b)))return WithoutHistory($"Topology locator {t.Selection.Index} ({t.Kind}) could not be verified after BRep axis normalization; automatic history propagation is disabled.");
        }
        if(operation.Diagnostics.HasComposedHistory&&defeatureEvidence is null||!operation.Diagnostics.GroupSupport.HasFlag(LocalFeatureGroupSupport.Evolution))
            throw CadMessage.Failure("Kernel.UnsupportedLocalHistoryProvenance","Unsupported local history provenance.");
        var entries=ImmutableArray.CreateBuilder<TopologyHistoryEntry>();
        foreach(var h in operation.History)
        {
            TopologyEvolution? evolution=h.Kind switch
            {
                LocalFeatureHistoryKind.Unchanged=>TopologyEvolution.Unchanged,LocalFeatureHistoryKind.Modified=>TopologyEvolution.Modified,
                LocalFeatureHistoryKind.Generated=>TopologyEvolution.Generated,LocalFeatureHistoryKind.Deleted=>TopologyEvolution.Deleted,
                LocalFeatureHistoryKind.Unmapped=>TopologyEvolution.Unmapped,_=>null
            };
            if(evolution is null)continue;
            if(h.Source is not {} s||s.PlanId!=operation.PlanId||s.ArgumentIndex<0||s.ArgumentIndex>(derivedTools?.Count??0))
                throw CadMessage.Failure("Kernel.InvalidNativeHistorySource","Invalid native history source.");
            var origin=s.ArgumentIndex==0?source:derivedTools![s.ArgumentIndex-1];
            if(s.TopologyIndex<0||s.TopologyIndex>=origin.Topology.Count||origin.Topology[s.TopologyIndex].Kind!=s.Kind)throw CadMessage.Failure("Kernel.InvalidNativeHistorySourceTopology","Invalid native history source topology.");
            var target=h.ResultTopologyIndex;
            if(target is {} index&&(index<0||index>=result.Topology.Count))throw CadMessage.Failure("Kernel.InvalidNativeHistoryResult","Invalid native history result.");
            // A face-derived prism is reproducible author data, not another feature dependency.
            // Validate its native provenance, then retain only the real document source mapping.
            if(s.ArgumentIndex!=0)continue;
            // Native generated shapes that do not reach the final map cannot be followed.
            var relation=target is null&&evolution is TopologyEvolution.Generated or TopologyEvolution.Modified or TopologyEvolution.Unchanged?TopologyEvolution.Unmapped:evolution.Value;
            entries.Add(new(s.TopologyIndex,HistoryKind(s.Kind),relation,target,target is {} i?HistoryKind(result.Topology[i].Kind):null));
        }
        foreach(var t in source.Topology.Where(t=>t.Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE or global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX))
            if(!entries.Any(e=>e.SourceIndex==t.Selection.Index))entries.Add(new(t.Selection.Index,HistoryKind(t.Kind),TopologyEvolution.Unmapped,null,null));
        var history=new TopologyHistory(sourceGeometry.Revision,sourceGeometry.AssetId,stored.Geometry.Revision,stored.Geometry.AssetId,
            defeatureEvidence is null?HistoryAdapterVersion:DefeatureHistoryAdapterVersion,source.Fingerprint,result.Fingerprint,source.Topology.Count,result.Topology.Count,entries.Distinct().ToImmutableArray());
        history.Validate();token.ThrowIfCancellationRequested();
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),styleDiagnostics){TopologyHistory=history};
        }
    }

    private static bool SameWhole(TopologySnapshot live,TopologySnapshot stored)
    {
        using var a=live.CopyShape();using var b=stored.CopyShape();return BrepDirectionRoundtrip.Matches(CanonicalBrep(a),CanonicalBrep(b));
    }
    private static string CanonicalBrep(Shape shape)
    {
        using var files=new KernelFiles();var path=files.PathFor("normalized.brep");NativeBrep.Write(shape,path);
        using var normalized=NativeBrep.Read(path);NativeBrep.Write(normalized,path);return System.Text.Encoding.UTF8.GetString(KernelFiles.Read(path));
    }
    private static HistoryShapeKind HistoryKind(global::OCCT.TopAbs_ShapeEnum kind)=>kind switch
    {global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE=>HistoryShapeKind.Face,global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE=>HistoryShapeKind.Edge,global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX=>HistoryShapeKind.Vertex,_=>throw CadMessage.Failure("Kernel.UnsupportedHistorySubshapeKind","Unsupported history subshape kind.")};
    private static int[] FindSemantic(TopologySnapshot snapshot,BoxRecipe box,TopologyKind kind,BoxBoundary first,BoxBoundary? second)
        =>snapshot.Topology.Where(t=>
        {
            if(t.Kind!=(kind==TopologyKind.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))return false;
            using var subshape=snapshot.CopySubshape(t.Selection);return BoxTopology.Matches(subshape,box,kind,first,second);
        }).Select(t=>t.Selection.Index).ToArray();
}
