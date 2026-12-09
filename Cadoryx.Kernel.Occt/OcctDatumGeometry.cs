using Cadoryx.NativeOcct;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:IDatumGeometryResolver
{
    public async Task<DatumSourcePage> InspectDatumSourcesAsync(DocumentSnapshot document,FeatureId id,GeometryRevisionId revision,
        IAssetStore assets,int offset,int limit,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(offset is <0 or >100000||limit is <1 or >50)throw CadMessage.Failure("Kernel.DatumSourcePageBudgetInvalid","Invalid datum source page budget.");
        if(!document.Features.TryGetValue(id,out var feature)||feature.IsStale||feature.IsSuppressed||feature.Result.Revision!=revision)
            throw CadMessage.Failure("Kernel.DatumSourceChangedInspectRevision","Exact datum source changed. Inspect its current feature revision.");
        using var hold=assets.Acquire(feature.Result.AssetId);
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(feature.Result,assets);using var map=TopologySnapshot.Create(shape);
            if(map.Topology.Count>100001)throw CadMessage.Failure("Kernel.DatumSourceTopologyBudgetExceeded","Source exceeds the exact topology index budget.");
            var items=new List<DatumSourceSlot>();
            foreach(var entry in map.Topology.Skip(offset).Take(limit))
            {
                token.ThrowIfCancellationRequested();var index=entry.Selection.Index;
                if(entry.Kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
                {items.Add(new(index,NativeTopology.KindName(entry.Kind),null,null,"Only original faces and edges support analytic datums."));continue;}
                var selected=new ExactTopologySelection(document.Id,id,revision,feature.Result.AssetId,map.Fingerprint,index,
                    entry.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE?HistoryShapeKind.Face:HistoryShapeKind.Edge,HistoryAdapterVersion);
                try{items.Add(new(index,NativeTopology.KindName(entry.Kind),selected,ExtractDatumGeometry(selected,feature.Result,map,token),null));}
                catch(CadValidationException error){items.Add(new(index,NativeTopology.KindName(entry.Kind),selected,null,error.Message));}
            }
            return new DatumSourcePage(map.Topology.Count,items);
        },token).ConfigureAwait(false);
    }
    public async Task<ExactDatumGeometry> ResolveDatumGeometryAsync(DocumentSnapshot document,ExactTopologySelection selection,IAssetStore assets,CancellationToken token=default)
    {
        selection.Validate();
        if(selection.DocumentId!=document.Id||!document.Features.TryGetValue(selection.FeatureId,out var feature)||feature.IsStale||feature.IsSuppressed||
            feature.Result.Revision!=selection.Revision||feature.Result.AssetId!=selection.Asset)
            throw CadMessage.Failure("Kernel.DatumSourceChangedSelectCurrent","Exact datum source changed. Select its current face or edge explicitly.");
        using var hold=assets.Acquire(feature.Result.AssetId);
        return await Run(()=>ExtractDatumGeometry(selection,feature.Result,assets,token),token).ConfigureAwait(false);
    }
    public async Task ConfirmDatumGeometryAsync(ExactDatumGeometry evidence,IAssetStore assets,CancellationToken token=default)
    {
        evidence.Validate();using var hold=assets.Acquire(evidence.Source.AssetId);
        await Run(()=>
        {
            // 2026-12-09: a model vertex, edge or face held by a datum construction is read again with all its values.
            if(evidence.Reference)
            {
                if(!SameReference(ExtractReference(evidence.Selection,evidence.Source,assets,token),evidence))
                    throw CadMessage.Failure("Kernel.DatumStoredValuesDiffer","Stored analytic datum values differ from the exact native asset.");
                return true;
            }
            var actual=ExtractDatumGeometry(evidence.Selection,evidence.Source,assets,token);
            if(actual.Kind!=evidence.Kind||(actual.Point-evidence.Point).Length>1e-8||
                (actual.Direction-evidence.Direction).Length>1e-10||Math.Abs(actual.Radius-evidence.Radius)>1e-8)
                throw CadMessage.Failure("Kernel.DatumStoredValuesDiffer","Stored analytic datum values differ from the exact native asset.");
            return true;
        },token).ConfigureAwait(false);
    }
    private static ExactDatumGeometry ExtractDatumGeometry(ExactTopologySelection selection,GeometryAssetRef source,IAssetStore assets,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();selection.Validate();source.Validate();
        if(selection.Asset!=source.AssetId||selection.Revision!=source.Revision||!IsTopologySelectionAdapter(selection.AdapterVersion))
            throw CadMessage.Failure("Kernel.DatumSelectionAssetMismatch","Datum selection and asset identity differ or the adapter is unsupported.");
        using var shape=OcctGeometryBridge.ReadShape(source,assets);using var map=TopologySnapshot.Create(shape);
        return ExtractDatumGeometry(selection,source,map,token);
    }
    private static ExactDatumGeometry ExtractDatumGeometry(ExactTopologySelection selection,GeometryAssetRef source,TopologySnapshot map,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();selection.Validate();source.Validate();
        if(selection.Asset!=source.AssetId||selection.Revision!=source.Revision||!IsTopologySelectionAdapter(selection.AdapterVersion))
            throw CadMessage.Failure("Kernel.DatumSelectionAssetMismatch","Datum selection and asset identity differ or the adapter is unsupported.");
        if(map.Fingerprint!=selection.Fingerprint||selection.FullTopologyIndex>=map.Topology.Count||
            map.Topology[selection.FullTopologyIndex].Kind!=(selection.Kind==HistoryShapeKind.Face?global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE:global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
            throw CadMessage.Failure("Kernel.DatumSelectionBRepChanged","Exact datum selection no longer matches its original BRep.");
        using var subshape=map.CopySubshape(map.Select(selection.FullTopologyIndex));
        ExactDatumKind kind;Vector3d point,direction;double radius=0;
        if(selection.Kind==HistoryShapeKind.Face)
        {
            var surface=subshape.GetFaceSurfaceSnapshot();double u=Mid(surface.FirstUParameter,surface.LastUParameter),v=Mid(surface.FirstVParameter,surface.LastVParameter);
            if(surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {var at=subshape.EvaluateFace(u,v);point=P(at.Point);direction=P(at.Normal).Normalized();kind=ExactDatumKind.Plane;}
            else if(surface.SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
            {
                double uspan=surface.LastUParameter-surface.FirstUParameter,vspan=surface.LastVParameter-surface.FirstVParameter;
                if(uspan<0.1||vspan<1e-7)throw CadMessage.Failure("Kernel.DatumSurfaceDegenerateDomain","Analytic surface has a degenerate angular or axial domain.");
                (Vector3d Center,Vector3d Axis,double Radius) Section(double at)=>Circle(
                    P(subshape.EvaluateFace(surface.FirstUParameter+uspan*.2,at).Point),
                    P(subshape.EvaluateFace(surface.FirstUParameter+uspan*.5,at).Point),
                    P(subshape.EvaluateFace(surface.FirstUParameter+uspan*.8,at).Point));
                var first=Section(surface.FirstVParameter+vspan*.25);var second=Section(surface.FirstVParameter+vspan*.75);
                if((second.Center-first.Center).Length<1e-7)throw CadMessage.Failure("Kernel.DatumSurfaceNoUniqueAxis","Analytic surface has no unique axial direction.");
                direction=(second.Center-first.Center).Normalized();point=first.Center;radius=first.Radius;
                if(Math.Abs(Math.Abs(direction.Dot(first.Axis))-1)>1e-8||Math.Abs(Math.Abs(direction.Dot(second.Axis))-1)>1e-8)
                    throw CadMessage.Failure("Kernel.DatumCrossSectionsInconsistent","Analytic cross-sections are inconsistent with their native surface type.");
                kind=surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder?ExactDatumKind.Cylinder:ExactDatumKind.Cone;
            }
            else throw CadMessage.Failure("Kernel.DatumSelectAnalyticPlaneOrCircle","Select an exact analytic plane, cylinder, cone or circular edge.");
        }
        else
        {
            var curve=subshape.GetEdgeCurveSnapshot();_=Mid(curve.FirstParameter,curve.LastParameter);double span=curve.LastParameter-curve.FirstParameter;
            if(curve.CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Circle||span<.1)throw CadMessage.Failure("Kernel.DatumEdgeNotAnalyticCircle","The selected edge is not a nondegenerate analytic circle.");
            (point,direction,radius)=Circle(P(subshape.EvaluateEdge(curve.FirstParameter+span*.2).Point),P(subshape.EvaluateEdge(curve.FirstParameter+span*.5).Point),P(subshape.EvaluateEdge(curve.FirstParameter+span*.8).Point));kind=ExactDatumKind.Circle;
        }
        token.ThrowIfCancellationRequested();var result=new ExactDatumGeometry(selection,source,kind,point,direction,radius);result.Validate();return result;
    }
}
