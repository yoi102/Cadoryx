using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using OcctSharp;
using OcctSharp.OwnedValues;

namespace Cadoryx.Rendering.Occt;

// Measurement policy belongs to the application, outside the native algorithm.
internal static class NativeMeasurementRay
{
    public static Vector3d? FirstHit(Shape worldFace, Vector3d origin, Vector3d direction, double maximumDistance)
    {
        ArgumentNullException.ThrowIfNull(worldFace);
        if (!double.IsFinite(maximumDistance) || maximumDistance < 1 || maximumDistance > 1e6)
            throw new CadValidationException("MeasureRayRangeLimit");
        var line = OcctSharp.ValueOperations.Line3dOperations.Create(new Point3d(origin.X, origin.Y, origin.Z),
            OcctSharp.ValueOperations.Direction3dOperations.Create(direction.X, direction.Y, direction.Z));
        // Load appends in OCCT: use a fresh algorithm for every independent pick.
        using var intersections = IntCurvesFaceShapeIntersector.Create();
        intersections.Load(worldFace, 1e-7);
        intersections.Perform(line, 0, maximumDistance);
        if (!intersections.IsDone()) return null;
        int count = intersections.NbPnt();
        if (count == 0) return null;
        if (count < 0 || count > 4096) throw new CadValidationException("MeasureRayRangeLimit");
        // Native Perform already sorts by parameter. Preserve its first result;
        // do not add another sort, deduplication or PerformNearest substitution.
        var hit = intersections.Pnt(1);
        return new Vector3d(hit.X, hit.Y, hit.Z);
    }
}
