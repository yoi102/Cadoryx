using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IPickedGeometryResolver
{
    /// <summary>
    /// A straight edge gives its line; a planar face its plane with the outward normal; a cylindrical, conical or toroidal face and a
    /// circular edge their axis (the analytic datums of <see cref="ResolveAssemblyDatumAsync"/>). A sphere has no axis and is refused.
    /// </summary>
    public async Task<PickedGeometry> ResolvePickedGeometryAsync(DocumentSnapshot document,OccurrencePath path,BodyId bodyId,int fullTopologyIndex,
        string fingerprint,IAssetStore assets,CancellationToken token=default)
    {
        var line=await Run(()=>
        {
            if(!document.Bodies.TryGetValue(bodyId,out var body))
                throw CadMessage.Failure("Kernel.AssemblyBodyNotInDefinition","The selected body is not in this instance definition.");
            using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);
            using var map=TopologySnapshot.Create(shape);
            if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count)
                throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
            if(map.Topology[fullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)return (PickedGeometry?)null;
            using var edge=map.CopySubshape(map.Select(fullTopologyIndex));
            var curve=edge.GetEdgeCurveSnapshot();
            if(curve.CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return null;
            if(!double.IsFinite(curve.FirstParameter)||!double.IsFinite(curve.LastParameter))
                throw CadMessage.Failure("Kernel.PickedLineUnbounded","The picked straight edge has no finite ends.");
            var start=P(edge.EvaluateEdge(curve.FirstParameter).Point);var end=P(edge.EvaluateEdge(curve.LastParameter).Point);
            if(edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED)(start,end)=(end,start);
            if((end-start).Length<1e-7)throw CadMessage.Failure("Kernel.PickedLineTooShort","The picked straight edge is too short to give a direction.");
            return new PickedGeometry(PickedGeometryKind.Line,start,(end-start).Normalized()){End=end};
        },token).ConfigureAwait(false);
        if(line is not null)return line;
        var datum=await ResolveAssemblyDatumAsync(document,path,bodyId,fullTopologyIndex,fingerprint,assets,token).ConfigureAwait(false);
        return datum.Geometry switch
        {
            AssemblyDatumGeometry.PlaneFace=>new(PickedGeometryKind.Plane,datum.LocalPoint,datum.LocalAxis),
            AssemblyDatumGeometry.SphereFace=>throw CadMessage.Failure("Kernel.PickedSphereHasNoAxis","A spherical face has no axis or direction; pick a plane, a round face with an axis, or an edge."),
            _=>new(PickedGeometryKind.Axis,datum.LocalPoint,datum.LocalAxis){Radius=datum.Geometry is AssemblyDatumGeometry.CylinderFace or AssemblyDatumGeometry.CircleEdge?datum.RadiusMm:null},
        };
    }
}
