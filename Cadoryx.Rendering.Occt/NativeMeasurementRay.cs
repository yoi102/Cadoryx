using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;

namespace Cadoryx.Rendering.Occt;

// Measurement policy belongs to the application, outside the native algorithm.
internal static class NativeMeasurementRay
{
    public static Vector3d? FirstHit(Shape worldFace, Vector3d origin, Vector3d direction, double maximumDistance)
    {
        ArgumentNullException.ThrowIfNull(worldFace);
        if (!double.IsFinite(maximumDistance) || maximumDistance < 1 || maximumDistance > 1e6)
            throw new CadValidationException("MeasureRayRangeLimit");
        using var start = new global::OCCT.gp_Pnt(origin.X, origin.Y, origin.Z);
        using var axis = new global::OCCT.gp_Dir(direction.X, direction.Y, direction.Z);
        using var line = new global::OCCT.gp_Lin(start, axis);
        // Load appends in OCCT: use a fresh algorithm for every independent pick.
        using var intersections = new global::OCCT.IntCurvesFace_ShapeIntersector();
        intersections.Load(worldFace, 1e-7);
        intersections.Perform(line, 0, maximumDistance);
        if (!intersections.IsDone()) return null;
        int count = intersections.NbPnt();
        if (count == 0) return null;
        if (count < 0 || count > 4096) throw new CadValidationException("MeasureRayRangeLimit");
        // Native Perform already sorts by parameter. Preserve its first result;
        // do not add another sort, deduplication or PerformNearest substitution.
        using var hit = intersections.Pnt(1);
        return new Vector3d(hit.X(), hit.Y(), hit.Z());
    }
}
