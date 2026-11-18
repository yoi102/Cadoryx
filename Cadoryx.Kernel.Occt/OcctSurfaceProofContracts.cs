using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.NativeOcct.BoundaryProjection;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal sealed record CertifiedBoundaryOccurrence90(int Index,DirectionalBoundaryOccurrence Occurrence,
    BoundaryProjectionCoefficientCertificate Certificate);

internal sealed record NativeFiniteSpanMaterial(Shape Result,Shape Material):IDisposable
{
    public void Dispose(){Material.Dispose();Result.Dispose();}
}
