using OCCT;

namespace Cadoryx.NativeOcct.Sketches;

public static class SketchModeling
{
    public static SketchEvaluation Evaluate(SketchCurve2d curve, double parameter, bool normalized = true)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (!double.IsFinite(parameter) || normalized && (parameter < 0 || parameter > 1))
            throw new ArgumentOutOfRangeException(nameof(parameter));
        double native = normalized ? curve.ToNative(parameter) : parameter;
        if (native < curve.FirstParameter || native > curve.LastParameter)
            throw new ArgumentOutOfRangeException(nameof(parameter), "The parameter is outside the bounded curve.");
        using var nativeCurve = curve.BuildNative();
        using var point = new gp_Pnt2d();
        using var derivative = new gp_Vec2d();
        nativeCurve.D1(NativeSketchCurve.BasisParameter(curve, native), point, derivative);
        if (curve.Reversed) derivative.Reverse();
        return new(new(point.X(), point.Y()), new(derivative.X(), derivative.Y()), native, curve.ToNormalized(native));
    }

    public static IReadOnlyList<SketchProjection> Project(SketchCurve2d curve, SketchPoint2d point)
    {
        ArgumentNullException.ThrowIfNull(curve);
        using var nativePoint = NativeSketchCurve.Point(point);
        using var nativeCurve = curve.BuildNative();
        using var projection = new Geom2dAPI_ProjectPointOnCurve(nativePoint, nativeCurve, nativeCurve.FirstParameter(), nativeCurve.LastParameter());
        var values = new SketchProjection[projection.NbPoints()];
        for (int index = 1; index <= values.Length; ++index)
        {
            using var projected = projection.Point(index);
            double parameter = NativeSketchCurve.ResultParameter(curve, projection.Parameter(index));
            values[index - 1] = new(new(projected.X(), projected.Y()), parameter, curve.ToNormalized(parameter), projection.Distance(index));
        }
        return values.OrderBy(value => value.Distance).ThenBy(value => value.NativeParameter).ToArray();
    }

    public static IReadOnlyList<SketchIntersection> Intersect(SketchCurve2d first, SketchCurve2d second, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ValidateTolerance(tolerance, nameof(tolerance));
        bool self = ReferenceEquals(first, second);
        using var firstCurve = first.BuildNative();
        using var secondCurve = self ? null : second.BuildNative();
        using var intersection = self ? new Geom2dAPI_InterCurveCurve(firstCurve, tolerance)
            : new Geom2dAPI_InterCurveCurve(firstCurve, secondCurve!, tolerance);
        using var intersector = intersection.Intersector();
        var values = new List<SketchIntersection>();
        for (int index = 1; index <= intersection.NbPoints(); ++index)
        {
            using var point = intersector.Point(index);
            Append(point);
        }
        for (int index = 1; index <= intersection.NbSegments(); ++index)
        {
            using var segment = intersector.Segment(index);
            if (segment.HasFirstPoint())
            {
                using var point = segment.FirstPoint();
                Append(point);
            }
            if (segment.HasLastPoint())
            {
                using var point = segment.LastPoint();
                Append(point);
            }
        }
        return values.OrderBy(value => value.FirstNativeParameter).ThenBy(value => value.SecondNativeParameter).ToArray();

        void Append(IntRes2d_IntersectionPoint nativePoint)
        {
            using var point = nativePoint.Value();
            double firstParameter = NativeSketchCurve.ResultParameter(first, nativePoint.ParamOnFirst());
            double secondParameter = NativeSketchCurve.ResultParameter(second, nativePoint.ParamOnSecond());
            values.Add(new(new(point.X(), point.Y()), firstParameter, secondParameter,
                first.ToNormalized(firstParameter), second.ToNormalized(secondParameter)));
        }
    }

    public static SketchIntersectionInspection InspectIntersections(SketchCurve2d first, SketchCurve2d second, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        ValidateTolerance(tolerance, nameof(tolerance));
        var operand = ReferenceEquals(first, second) ? second.Reverse().Reverse() : second;
        int pointCount, intervalCount;
        using (var firstCurve = first.BuildNative())
        using (var secondCurve = operand.BuildNative())
        using (var intersection = new Geom2dAPI_InterCurveCurve(firstCurve, secondCurve, tolerance))
        using (var intersector = intersection.Intersector())
        {
            if (!intersector.IsDone()) throw new InvalidOperationException("Exact sketch intersection classification failed.");
            pointCount = intersection.NbPoints();
            intervalCount = intersection.NbSegments();
        }
        return new(Intersect(first, operand, tolerance), pointCount, intervalCount);
    }

    public static TopoDS_Shape CreateEdge(SketchCurve2d curve, SketchPlane plane)
    {
        ArgumentNullException.ThrowIfNull(curve);
        ArgumentNullException.ThrowIfNull(plane);
        using var nativeCurve = curve.BuildNative();
        using var nativePlane = plane.BuildNative();
        using var curve3d = GeomAPI.To3d(nativeCurve, nativePlane);
        if (curve3d.IsNull()) throw new InvalidOperationException("OCCT could not lift the sketch curve into its plane.");
        using var builder = new BRepBuilderAPI_MakeEdge(curve3d);
        if (!builder.IsDone()) throw new InvalidOperationException("OCCT could not build an edge from the sketch curve.");
        var edge = builder.Edge();
        try
        {
            if (curve.Reversed) edge.Reverse();
            return edge;
        }
        catch { edge?.Dispose(); throw; }
    }

    internal static void ValidateTolerance(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(name, "Tolerance must be finite and positive.");
    }
}
