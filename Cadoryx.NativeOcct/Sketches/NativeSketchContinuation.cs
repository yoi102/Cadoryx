using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct.Sketches;

internal static class NativeSketchContinuation
{
    private readonly record struct Homogeneous(double X, double Y, double Weight);

    internal static void RequireC1(GeomAbs_Shape continuity, string message = "Offset finite basis must be at least C1.")
        => Require(continuity is GeomAbs_Shape.GeomAbs_C1 or GeomAbs_Shape.GeomAbs_C2 or
            GeomAbs_Shape.GeomAbs_C3 or GeomAbs_Shape.GeomAbs_CN, message);

    internal static Handle_Geom2d_Curve Continue(Handle_Geom2d_Curve curve, double first, double last)
    {
        Require(!curve.IsNull() && double.IsFinite(first) && double.IsFinite(last) && first < last, "Invalid finite continuation range.");
        var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            return Continue(basis, first, last);
        }
        var offset = Handle_Geom2d_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            using var extended = Continue(basis, first, last);
            using var result = Handle_Geom2d_OffsetCurve.Create(extended, offset.Offset(), true);
            return result.Share().AsGeom2d_Curve();
        }
        using var continued = ContinueBasis(curve, first, last);
        using var domain = Handle_Geom2dAdaptor_Curve.Create(continued, first, last);
        RequireC1(domain.Continuity(), "Exact continuation finite interval must be at least C1.");
        return continued.Share();
    }

    private static Handle_Geom2d_Curve ContinueBasis(Handle_Geom2d_Curve curve, double first, double last)
    {
        var bezier = Handle_Geom2d_BezierCurve.DownCast(curve);
        if (!bezier.IsNull())
        {
            using var copiedGeometry = bezier.Copy();
            var copied = Handle_Geom2d_BezierCurve.DownCast(copiedGeometry);
            copied.Segment(first, last);
            using var copiedCurve = copied.Share();
            using var spline = Geom2dConvert.CurveToBSplineCurve(copiedCurve.AsGeom2d_Curve());
            using var knots = new NCollection_Array1_double(1, spline.NbKnots());
            spline.Knots(knots);
            BSplCLib.Reparametrize(first, last, knots);
            spline.SetKnots(knots);
            return spline.Share().AsGeom2d_Curve();
        }
        var sourceSpline = Handle_Geom2d_BSplineCurve.DownCast(curve);
        if (!sourceSpline.IsNull())
        {
            using var continued = ContinueSpline(sourceSpline, first, last);
            return continued.Share().AsGeom2d_Curve();
        }
        var line = Handle_Geom2d_Line.DownCast(curve);
        var circle = Handle_Geom2d_Circle.DownCast(curve);
        var ellipse = Handle_Geom2d_Ellipse.DownCast(curve);
        Require(!line.IsNull() || !circle.IsNull() || !ellipse.IsNull(), "Unsupported exact continuation basis.");
        using var geometry = curve.Copy();
        return Handle_Geom2d_Curve.DownCast(geometry);
    }

    private static Handle_Geom2d_BSplineCurve ContinueSpline(Handle_Geom2d_BSplineCurve source, double first, double last)
    {
        using var geometry = source.Copy();
        var copied = Handle_Geom2d_BSplineCurve.DownCast(geometry);
        if (copied.IsPeriodic()) return copied.Share();
        double lower = copied.FirstParameter(), upper = copied.LastParameter();
        if (first >= lower && last <= upper)
        {
            copied.Segment(first, last);
            return copied.Share();
        }
        copied.Segment(lower, upper);
        int degree = copied.Degree(), count = copied.NbPoles(), knotCount = copied.NbKnots();
        Require(copied.Multiplicity(1) == degree + 1 && copied.Multiplicity(knotCount) == degree + 1,
            "Exact continuation could not clamp the native spline endpoints.");
        using var knots = new NCollection_Array1_double(1, knotCount);
        using var multiplicities = new NCollection_Array1_int(1, knotCount);
        copied.Knots(knots);
        copied.Multiplicities(multiplicities);
        var oldFlat = ExpandKnots(knots, multiplicities);
        knots.SetValue(1, Math.Min(first, lower));
        knots.SetValue(knotCount, Math.Max(last, upper));
        var newFlat = ExpandKnots(knots, multiplicities);
        Require(oldFlat.Length == count + degree + 1, "Unexpected clamped spline knot relationship.");
        using var poles = new NCollection_Array1_gp_Pnt2d(1, count);
        using var weights = new NCollection_Array1_double(1, count);
        for (int control = 0; control < count; ++control)
        {
            bool changed = false;
            for (int index = 1; index <= degree; ++index) changed |= newFlat[control + index] != oldFlat[control + index];
            if (!changed)
            {
                using var point = copied.Pole(control + 1);
                poles.SetValue(control + 1, point);
                weights.SetValue(control + 1, copied.Weight(control + 1));
                continue;
            }
            int span = Math.Min(control + degree, count - 1);
            var values = new Homogeneous[degree + 1];
            for (int index = 0; index <= degree; ++index)
            {
                int poleIndex = span - degree + index + 1;
                using var point = copied.Pole(poleIndex);
                double weight = copied.Weight(poleIndex);
                values[index] = new(point.X() * weight, point.Y() * weight, weight);
            }
            for (int level = 1; level <= degree; ++level)
            {
                for (int index = degree; index >= level; --index)
                {
                    int knotIndex = span - degree + index;
                    double left = oldFlat[knotIndex], right = oldFlat[knotIndex + degree - level + 1];
                    double parameter = newFlat[control + level];
                    double alpha = right == left ? 0 : (parameter - left) / (right - left);
                    var before = values[index - 1];
                    var after = values[index];
                    values[index] = new(before.X + alpha * (after.X - before.X), before.Y + alpha * (after.Y - before.Y),
                        before.Weight + alpha * (after.Weight - before.Weight));
                }
            }
            var result = values[^1];
            Require(double.IsFinite(result.X) && double.IsFinite(result.Y) && double.IsFinite(result.Weight) && result.Weight > 0,
                "Exact rational continuation has a nonpositive/nonfinite homogeneous weight.");
            using var continuedPoint = new gp_Pnt2d(result.X / result.Weight, result.Y / result.Weight);
            poles.SetValue(control + 1, continuedPoint);
            weights.SetValue(control + 1, result.Weight);
        }
        return copied.IsRational() ? Handle_Geom2d_BSplineCurve.Create(poles, weights, knots, multiplicities, degree, false)
            : Handle_Geom2d_BSplineCurve.Create(poles, knots, multiplicities, degree, false);
    }

    private static double[] ExpandKnots(NCollection_Array1_double knots, NCollection_Array1_int multiplicities)
    {
        var values = new List<double>();
        for (int index = knots.Lower(); index <= knots.Upper(); ++index)
            for (int repeat = 0; repeat < multiplicities.Value(index); ++repeat) values.Add(knots.Value(index));
        return values.ToArray();
    }

    internal static Handle_Geom_Curve Lift(Handle_Geom2d_Curve curve, gp_Pln plane)
    {
        Require(!curve.IsNull(), "Cannot lift a null exact sketch curve.");
        var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            using var lifted = Lift(basis, plane);
            using var result = Handle_Geom_TrimmedCurve.Create(lifted, trimmed.FirstParameter(), trimmed.LastParameter(), true, false);
            return result.Share().AsGeom_Curve();
        }
        var offset = Handle_Geom2d_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var basis = offset.BasisCurve();
            using var lifted = Lift(basis, plane);
            using var axis = plane.Axis();
            using var normal = axis.Direction();
            using var result = Handle_Geom_OffsetCurve.Create(lifted, offset.Offset(), normal, true);
            return result.Share().AsGeom_Curve();
        }
        var projected = GeomAPI.To3d(curve, plane);
        try
        {
            Require(!projected.IsNull(), "Exact continuation could not be lifted.");
            return projected;
        }
        catch { projected?.Dispose(); throw; }
    }
}
