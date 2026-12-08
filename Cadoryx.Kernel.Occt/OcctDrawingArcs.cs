using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IDrawingArcResolver
{
    /// <summary>
    /// 2026-12-09: the edge's range on its circle (BRepAdaptor_Curve), which for an analytic circle is the angle it sweeps, on the
    /// same BRep map the datum was picked on.
    /// </summary>
    public Task<double> ResolveArcSweepAsync(DocumentSnapshot document,AssemblyDatumReference arc,IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        if(arc.Geometry!=AssemblyDatumGeometry.CircleEdge)throw CadMessage.Failure("Kernel.DatumOnlyAnalyticCircle","Only a nondegenerate analytic circular edge is a datum.");
        if(!arc.IsCurrent(document,arc.Path,arc.DefinitionId))
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        using var shape=OcctGeometryBridge.ReadShape(document.Bodies[arc.BodyId].Geometry,assets);
        using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=arc.Fingerprint||arc.FullTopologyIndex<0||arc.FullTopologyIndex>=map.Topology.Count||
           map.Topology[arc.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        using var edge=map.CopySubshape(map.Select(arc.FullTopologyIndex));
        var curve=edge.GetEdgeCurveSnapshot();
        double sweep=curve.LastParameter-curve.FirstParameter;
        if(curve.CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Circle||!double.IsFinite(sweep)||sweep<=0)
            throw CadMessage.Failure("Kernel.DatumOnlyAnalyticCircle","Only a nondegenerate analytic circular edge is a datum.");
        return sweep;
    },token);
}
