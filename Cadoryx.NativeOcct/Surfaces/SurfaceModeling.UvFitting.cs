using OCCT;
using Cadoryx.NativeOcct.Sketches;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static SurfaceCurveDefinition InterpolateUv(IReadOnlyList<SketchPoint2d> points,
        bool periodic = false, double tolerance = 1e-7)
        => FitUv(points, true, periodic, 2, 8, FreeformContinuity.C2, tolerance);

    public static SurfaceCurveDefinition ApproximateUv(IReadOnlyList<SketchPoint2d> points,
        int minimumDegree = 3, int maximumDegree = 8, double tolerance = 1e-5,
        FreeformContinuity continuity = FreeformContinuity.C2)
        => FitUv(points, false, false, minimumDegree, maximumDegree, continuity, tolerance);

    private static SurfaceCurveDefinition FitUv(IReadOnlyList<SketchPoint2d> points,
        bool interpolate, bool periodic, int minimumDegree, int maximumDegree,
        FreeformContinuity continuity, double tolerance)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        ArgumentNullException.ThrowIfNull(points);
        var values = points.ToArray();
        if (values.Length is < 3 or > 100000)
            throw new ArgumentException("Smooth UV fitting needs three through one hundred thousand points.", nameof(points));
        if (minimumDegree < 2 || maximumDegree < minimumDegree || maximumDegree > 25)
            throw new ArgumentException("UV approximation degrees must be between 2 and 25.");
        using var input = Handle_NCollection_HArray1_gp_Pnt2d.Create(1, values.Length);
        for (int index = 0; index < values.Length; ++index)
        {
            values[index].Validate(nameof(points));
            using var point = new gp_Pnt2d(values[index].X, values[index].Y);
            input.SetValue(index + 1, point);
        }
        Handle_Geom2d_BSplineCurve spline;
        if (interpolate)
        {
            using var builder = new Geom2dAPI_Interpolate(input, periodic, tolerance);
            builder.Perform();
            if (!builder.IsDone()) throw new ArgumentException("Smooth UV interpolation failed.");
            spline = builder.Curve();
        }
        else
        {
            using var array = input.Array1();
            using var builder = new Geom2dAPI_PointsToBSpline(array,
                minimumDegree, maximumDegree, UvContinuity(continuity), tolerance);
            if (!builder.IsDone()) throw new ArgumentException("UV B-spline approximation failed.");
            spline = builder.Curve();
        }
        using (spline)
        {
            var curve = spline;
            double residual = 0;
            for (int index = 1; index <= values.Length; ++index)
            {
                using var point = input.Value(index);
                using var projection = new Geom2dAPI_ProjectPointOnCurve(point, curve.AsGeom2d_Curve());
                if (projection.NbPoints() <= 0) throw new ArgumentException("UV fit residual could not be measured.");
                residual = Math.Max(residual, projection.LowerDistance());
            }
            if (residual > tolerance) throw new ArgumentException("The UV fit exceeds the requested input-point residual.");
            return CopyCurve(curve.AsGeom2d_Curve(), curve.FirstParameter(), curve.LastParameter(), false, tolerance, residual);
        }
    }

    public static SurfaceCurveDefinition OffsetUv(SketchCurve2d curve,
        double distance, double tolerance = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(curve);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (!double.IsFinite(distance) || distance == 0) throw new ArgumentOutOfRangeException(nameof(distance));
        using var basis = curve.BuildNative();
        using var oriented = curve.Reversed ? basis.Reversed() : basis.Share();
        using var offset = Handle_Geom2d_OffsetCurve.Create(oriented, distance);
        using var result = offset.Share();
        return CopyCurve(result.AsGeom2d_Curve(), result.FirstParameter(), result.LastParameter(), false, tolerance, 0);
    }

    private static GeomAbs_Shape UvContinuity(FreeformContinuity continuity) => continuity switch
    {
        FreeformContinuity.C0 => GeomAbs_Shape.GeomAbs_C0,
        FreeformContinuity.C1 => GeomAbs_Shape.GeomAbs_C1,
        FreeformContinuity.C2 => GeomAbs_Shape.GeomAbs_C2,
        FreeformContinuity.C3 => GeomAbs_Shape.GeomAbs_C3,
        _ => throw new ArgumentOutOfRangeException(nameof(continuity))
    };
}
