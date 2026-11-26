using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Cadoryx.Db.Features;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    // Which branches a limit has depends on its surface, so that is decided where the geometry is read: only cylinders and spheres have a far one.
    private static bool SupportsFiniteSurfaceAuthor(ExtrusionOptions options)=>options.FromSurface is null||
        options.Termination==ExtrusionTermination.FiniteSurface&&options.SurfaceBranch is not null;
    private static void RequireSupportedFiniteSurfaceAuthor(ExtrusionOptions options)
    {
        if(!SupportsFiniteSurfaceAuthor(options))
            throw CadMessage.Failure("Kernel.FromUntilNeedsBothBranches","A finite FromUntil author requires an explicit branch on both limits.");
    }
    private static void ConfirmGeneralFiniteSurface(Shape stop, Vector3d direction, ExtrusionSurfaceBranch? branch)
    {
        if(branch!=ExtrusionSurfaceBranch.Near)
            throw CadMessage.Failure("Kernel.SingleValuedSurfaceNeedsNear","A certified single-valued general surface requires the Near branch.");
        var data=SurfaceDataReader.ReadNative(stop,new(direction.X,direction.Y,direction.Z));
        var evaluator=NativeSurfaceEvaluatorProof91.Certify(stop,new(direction.X,direction.Y,direction.Z));
        if(!evaluator.Projection.IsProved)
            throw CadMessage.Failure("Kernel.GeneralSurfaceInjectivityUnproved","General surface directional injectivity is unproved: "+evaluator.Projection.Basis.Reason+" "+
                evaluator.Projection.Rational?.Reason+" "+evaluator.Projection.Polynomial?.Reason,evaluator.Projection.Basis.Reason,evaluator.Projection.Rational?.Reason??"",evaluator.Projection.Polynomial?.Reason??"");
        if(!data.EveryBoundaryDefinitionExact||data.HasAmbiguousUvArea||
            data.Boundaries.Count(loop=>loop.IsOuter)!=1||
            data.Boundaries.Any(loop=>loop.Segments.Count==0||loop.Segments.Any(segment=>segment.IsSeam||segment.IsDegenerate)))
            throw CadMessage.Failure("Kernel.GeneralSurfaceTrimBoundaries","General surface needs every exact finite trim boundary without ambiguous area, seams or degeneracy.");
        // This is only a precondition. The caller still checks complete starting
        // material, original finite cap coverage, every result boundary, source
        // fingerprints and native validity before any document commit.
    }
}
