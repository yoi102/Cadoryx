using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal static class OriginalAnalyticFrameProof
{
    // The retained owner adapter supplies original local getters and the exact
    // combined stored transform. Do not compose another member location here:
    // CombinedSurfaceLocation already includes it. Datum chains remain ledger
    // evidence, not a second transformation applied to these coordinates.
    public static AnalyticProofSurface FromOriginalLocal(AnalyticProofSurfaceKind kind, Vector3d center,
        Vector3d x, Vector3d y, Vector3d z, double radius, BoundaryStoredTransform combined)
    {
        AnalyticIntervalVector Transform(Vector3d value, bool displacement)
        {
            var components = ProjectedBoundaryCoefficientProof.TransformStoredTuple(
                new(value.X, value.Y, value.Z), combined, displacement);
            return new(components[0], components[1], components[2]);
        }
        if (!Enum.IsDefined(kind) || !double.IsFinite(radius) ||
            (kind == AnalyticProofSurfaceKind.Plane ? radius != 0 : radius <= 0))
            throw new ArgumentException("A supported original family and its actual radius are required.");
        return new(kind, new(Transform(center, false), Transform(x, true), Transform(y, true), Transform(z, true)), radius);
    }
}
