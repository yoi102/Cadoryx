using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    public static TopoDS_Shape InterpolateCurve(IReadOnlyList<ModelPoint> points,
        ModelPoint? initialTangent = null, ModelPoint? finalTangent = null,
        bool periodic = false, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < (periodic ? 3 : 2)) throw new ArgumentOutOfRangeException(nameof(points));
        if (periodic && (initialTangent.HasValue || finalTangent.HasValue))
            throw new ArgumentException("A periodic curve has no end tangents.");
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var nativePoints = Handle_NCollection_HArray1_gp_Pnt.Create(1, points.Count);
        for (int index = 0; index < points.Count; ++index)
        {
            RequireFinite(points[index], nameof(points));
            using var point = new gp_Pnt(points[index].X, points[index].Y, points[index].Z);
            nativePoints.SetValue(index + 1, point);
        }
        using var interpolation = new GeomAPI_Interpolate(nativePoints, periodic, tolerance);
        if (initialTangent.HasValue != finalTangent.HasValue)
        {
            var only = initialTangent ?? finalTangent!.Value;
            RequireFinite(only, initialTangent.HasValue ? nameof(initialTangent) : nameof(finalTangent));
            using var vector = new gp_Vec(only.X, only.Y, only.Z);
            if (vector.SquareMagnitude() <= gp.Resolution())
                throw new ArgumentException("Endpoint tangents must be finite and non-zero.");
            using var vectors = new NCollection_Array1_gp_Vec(1, points.Count);
            using var flags = Handle_NCollection_HArray1_bool.Create(1, points.Count);
            int at = initialTangent.HasValue ? 1 : points.Count;
            for (int index = 1; index <= points.Count; ++index)
            {
                vectors.SetValue(index, vector);
                flags.SetValue(index, index == at);
            }
            interpolation.Load(vectors, flags, true);
        }
        else if (initialTangent is { } initial && finalTangent is { } final)
        {
            RequireFinite(initial, nameof(initialTangent));
            RequireFinite(final, nameof(finalTangent));
            using var first = new gp_Vec(initial.X, initial.Y, initial.Z);
            using var last = new gp_Vec(final.X, final.Y, final.Z);
            if (first.SquareMagnitude() <= gp.Resolution() || last.SquareMagnitude() <= gp.Resolution())
                throw new ArgumentException("Endpoint tangents must be finite and non-zero.");
            interpolation.Load(first, last, true);
        }
        interpolation.Perform();
        if (!interpolation.IsDone())
            throw new InvalidOperationException("OCCT curve interpolation did not complete.");
        using var spline = interpolation.Curve();
        if (spline.IsNull())
            throw new InvalidOperationException("OCCT curve interpolation did not complete.");
        using var curve = spline.Share();
        using var builder = new BRepBuilderAPI_MakeEdge(curve.AsGeom_Curve());
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT could not build the interpolated edge.");
        return builder.Edge();
    }

    public static TopoDS_Shape ApproximateCurve(IReadOnlyList<ModelPoint> points,
        int minimumDegree = 3, int maximumDegree = 8,
        FreeformContinuity continuity = FreeformContinuity.C2, double tolerance = 1e-5)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count < 2) throw new ArgumentOutOfRangeException(nameof(points));
        ValidateDegreeRange(minimumDegree, maximumDegree);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var nativePoints = new NCollection_Array1_gp_Pnt(1, points.Count);
        for (int index = 0; index < points.Count; ++index)
        {
            RequireFinite(points[index], nameof(points));
            using var point = new gp_Pnt(points[index].X, points[index].Y, points[index].Z);
            nativePoints.SetValue(index + 1, point);
        }
        using var approximation = new GeomAPI_PointsToBSpline(nativePoints,
            minimumDegree, maximumDegree, ToContinuity(continuity), tolerance);
        if (!approximation.IsDone())
            throw new InvalidOperationException("OCCT curve approximation did not complete.");
        using var spline = approximation.Curve();
        if (spline.IsNull())
            throw new InvalidOperationException("OCCT curve approximation did not complete.");
        var curve = spline;
        using var builder = new BRepBuilderAPI_MakeEdge(curve.AsGeom_Curve());
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT could not build the approximated edge.");
        return builder.Edge();
    }

    public static FreeformCurveDefinition GetCurveDefinition(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        double first = 0, last = 0;
        using var source = BRep_Tool.Curve(edge, ref first, ref last);
        if (source.IsNull()) throw new InvalidOperationException("The edge has no usable 3D curve.");
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(source);
        using var basis = trimmed.IsNull() ? source.Share() : trimmed.BasisCurve();
        BRep_Tool.Range(edge, ref first, ref last);
        var range = new ParameterRange(first, last);
        var bezier = Handle_Geom_BezierCurve.DownCast(basis);
        if (!bezier.IsNull())
        {
            var poles = new ModelPoint[bezier.NbPoles()];
            var weights = new double[poles.Length];
            for (int index = 0; index < poles.Length; ++index)
            {
                using var point = bezier.Pole(index + 1);
                poles[index] = new(point.X(), point.Y(), point.Z());
                weights[index] = bezier.Weight(index + 1);
            }
            return FreeformCurveDefinition.Bezier(poles, bezier.IsRational() ? weights : null, range);
        }
        var spline = Handle_Geom_BSplineCurve.DownCast(basis);
        if (spline.IsNull())
            throw new ArgumentException("The edge is not backed by a Bezier or B-spline curve.", nameof(shape));
        var splinePoles = new ModelPoint[spline.NbPoles()];
        var splineWeights = new double[splinePoles.Length];
        for (int index = 0; index < splinePoles.Length; ++index)
        {
            using var point = spline.Pole(index + 1);
            splinePoles[index] = new(point.X(), point.Y(), point.Z());
            splineWeights[index] = spline.Weight(index + 1);
        }
        var knots = new double[spline.NbKnots()];
        var multiplicities = new int[knots.Length];
        for (int index = 0; index < knots.Length; ++index)
        {
            knots[index] = spline.Knot(index + 1);
            multiplicities[index] = spline.Multiplicity(index + 1);
        }
        return FreeformCurveDefinition.BSpline(splinePoles, knots, multiplicities,
            spline.Degree(), spline.IsPeriodic(), spline.IsRational() ? splineWeights : null, range);
    }

    private static void RequireFinite(ModelPoint value, string name)
    {
        if (!double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z))
            throw new ArgumentOutOfRangeException(name, "Coordinates must be finite.");
    }

    private static void ValidateDegreeRange(int minimum, int maximum)
    {
        if (minimum < 1 || maximum < minimum || maximum > 25)
            throw new ArgumentOutOfRangeException(nameof(maximum), "Degree range must be within 1 through 25.");
    }

    private static GeomAbs_Shape ToContinuity(FreeformContinuity continuity) => continuity switch
    {
        FreeformContinuity.C0 => GeomAbs_Shape.GeomAbs_C0,
        FreeformContinuity.C1 => GeomAbs_Shape.GeomAbs_C1,
        FreeformContinuity.C2 => GeomAbs_Shape.GeomAbs_C2,
        FreeformContinuity.C3 => GeomAbs_Shape.GeomAbs_C3,
        _ => throw new ArgumentOutOfRangeException(nameof(continuity))
    };
}
