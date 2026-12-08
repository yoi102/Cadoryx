using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Measurement;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    /// <summary>
    /// A revolution added to or cut from the body made by its input (P11 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09), as an extrusion
    /// with an operation is: the revolved solid is made and checked as a revolution of its own is, then fused with or cut from the source,
    /// which must stay one solid and change. The source's faces, edges and vertices are followed through the Boolean when the native
    /// history can be proved; otherwise the result is kept without it, and says so.
    /// </summary>
    private static GeometryResult EvaluateJoinedRevolve(RevolveRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        var input=recipe.Source??throw CadMessage.Failure("Db.RevolutionOperationNeedsSource","A revolution is added to or cut from the result of its one input, and only then has a source.");
        using var tool=BuildRevolve(recipe.Tool,token);
        token.ThrowIfCancellationRequested();
        if(!tool.GetValidationReport(geometryChecks:true,exact:true).IsValid||!tool.GetSelfInterferenceReport().IsClear)
            throw CadMessage.Failure("Kernel.RevolutionInvalidGeometry","Revolution produced invalid or self-interfering exact geometry.");
        using var source=OcctGeometryBridge.ReadShape(input,assets);
        bool fuse=recipe.Operation==ExtrusionOperation.Fuse;
        using var result=fuse?source.Fuse(tool):source.Cut(tool);
        token.ThrowIfCancellationRequested();
        using(var check=TopologySnapshot.Create(result))
        {
            int solids=check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
            if(solids==0)throw CadMessage.Failure("Kernel.RevolutionMustMakeSolids","Revolution must produce valid solid material regions.");
            if(solids!=1)throw CadMessage.Failure("Kernel.RevolutionMustLeaveOneTarget","A revolution added to or cut from a body must leave that body one solid.");
        }
        double before=source.InspectVolumeProperties().Mass,after=result.InspectVolumeProperties().Mass;
        if((fuse?after-before:before-after)<=Math.Max(1e-9,before*1e-12))
            throw CadMessage.Failure("Kernel.RevolutionDidNotChangeTarget","The revolution does not reach the body it is added to or cut from.");
        if(!recipe.Profile.RequiresExactRegionInspection)
        {
            using var map=TopologySnapshot.Create(source);using var toolMap=TopologySnapshot.Create(tool);
            var built=BooleanHistoryModeling.Build(fuse?TopologyBooleanOperation.Fuse:TopologyBooleanOperation.Cut,[map,toolMap]);
            bool same=built.Diagnostics.AlgorithmDone&&built.Diagnostics.ShapeIsValid&&
                Math.Abs(built.RequireShape().InspectVolumeProperties().Mass-after)<=Math.Max(1e-6,after*1e-9);
            // FinishTraced takes the operation over and disposes it, whether or not it can follow the history.
            if(!same)built.Dispose();
            else if(FinishTraced(input,map,built,assets,token,[toolMap]) is {} traced)return traced;
        }
        using var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:recipe.Profile.RequiresExactRegionInspection);
        if(stored.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound)){throw CadMessage.Failure("Kernel.RevolutionMustMakeSolids","Revolution must produce valid solid material regions.");}
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[new("HISTORY.UNSUPPORTED",
            "Revolution and target boolean history are not composed; reselect final topology explicitly.")]);
    }
}
