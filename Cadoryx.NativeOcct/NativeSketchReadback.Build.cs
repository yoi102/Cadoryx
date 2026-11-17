using OCCT;
using static Cadoryx.NativeOcct.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct;

internal static partial class NativeSketchReadback
{
    private static Geom2d_Curve Build(IReadOnlyList<SketchNativeCurveNode2d> nodes)
    {
        var curves = new List<Geom2d_Curve>(nodes.Count);
        try
        {
            int poleCount = 0, knotCount = 0;
            for (int index = 0; index < nodes.Count; ++index)
            {
                var node = nodes[index];
                Bound(node.FirstParameter, node.LastParameter);
                Require(Enum.IsDefined(node.Kind), "Snapshot node kind or flags are invalid.");
                Require(node.Poles.Count <= MaximumTableCount - poleCount && node.Knots.Count <= MaximumTableCount - knotCount &&
                    node.Poles.Count == node.Weights.Count && node.Knots.Count == node.Multiplicities.Count, "Snapshot table index is out of range.");
                poleCount += node.Poles.Count;
                knotCount += node.Knots.Count;
                Geom2d_Curve curve;
                if (node.Kind is SketchNativeCurveKind.Trimmed or SketchNativeCurveKind.Offset)
                {
                    Require(index > 0 && ReferenceEquals(node.Basis, nodes[index - 1]) && node.Poles.Count == 0 && node.Knots.Count == 0 && !node.IsRational,
                        "Snapshot wrapper basis is invalid.");
                    var basis = curves[index - 1];
                    if (node.Kind == SketchNativeCurveKind.Trimmed)
                    {
                        using var trimmed = new Geom2d_TrimmedCurve(basis, node.FirstParameter, node.LastParameter, true, false);
                        curve = trimmed.Share();
                    }
                    else
                    {
                        Require(double.IsFinite(node.SignedOffset), "Snapshot offset distance is not finite.");
                        using var offset = new Geom2d_OffsetCurve(basis, node.SignedOffset, true);
                        curve = offset.Share();
                    }
                }
                else
                {
                    Require(index == 0 && node.Basis is null, "Snapshot primitive must be the unique first node.");
                    curve = node.Kind is SketchNativeCurveKind.Line or SketchNativeCurveKind.Circle or SketchNativeCurveKind.Ellipse
                        ? BuildAnalytic(node) : BuildFreeform(node);
                }
                try
                {
                    Require(curve.IsPeriodic() == node.IsPeriodic, "Snapshot periodic metadata is inconsistent with its curve.");
                    curves.Add(curve);
                }
                catch { curve?.Dispose(); throw; }
            }
            return curves[^1].Share();
        }
        finally { foreach (var curve in curves) curve?.Dispose(); }
    }

    private static Geom2d_Curve BuildAnalytic(SketchNativeCurveNode2d node)
    {
        Require(!node.IsRational && node.IsPeriodic == (node.Kind != SketchNativeCurveKind.Line) && node.Poles.Count == 0 && node.Knots.Count == 0,
            "Snapshot analytic node has unexpected tables/periodicity.");
        using var origin = NativeSketchCurve.Point(node.Origin);
        using var xDirection = Direction(node.XDirection);
        if (node.Kind == SketchNativeCurveKind.Line)
        {
            using var line = new Geom2d_Line(origin, xDirection);
            return line.Share();
        }
        using var yDirection = Direction(node.YDirection);
        Require(Math.Abs(xDirection.Dot(yDirection)) <= 1e-10, "Snapshot conic axes must be orthogonal.");
        Require(double.IsFinite(node.MajorRadius) && double.IsFinite(node.MinorRadius) && node.MinorRadius > 0 && node.MajorRadius >= node.MinorRadius,
            "Snapshot conic radii are invalid.");
        using var axes = new gp_Ax22d(origin, xDirection, yDirection);
        if (node.Kind == SketchNativeCurveKind.Circle)
        {
            Require(node.MajorRadius == node.MinorRadius, "Snapshot circle radii differ.");
            using var circle = new Geom2d_Circle(axes, node.MajorRadius);
            return circle.Share();
        }
        using var ellipse = new Geom2d_Ellipse(axes, node.MajorRadius, node.MinorRadius);
        return ellipse.Share();
    }

    private static Geom2d_Curve BuildFreeform(SketchNativeCurveNode2d node)
    {
        Require(node.Poles.Count >= 2 && node.Degree > 0 && node.Degree <= Geom2d_BSplineCurve.MaxDegree(),
            "Snapshot freeform degree/poles are invalid.");
        using var points = new TColgp_Array1OfPnt2d(1, node.Poles.Count);
        using var weights = new TColStd_Array1OfReal(1, node.Poles.Count);
        for (int index = 0; index < node.Poles.Count; ++index)
        {
            using var point = NativeSketchCurve.Point(node.Poles[index]);
            points.SetValue(index + 1, point);
            double weight = node.Weights[index];
            Require(double.IsFinite(weight) && weight > 0, "Snapshot control weight is invalid.");
            weights.SetValue(index + 1, weight);
            Require(node.IsRational || weight == 1, "Snapshot non-rational weight must be one.");
        }
        if (node.Kind == SketchNativeCurveKind.Bezier)
        {
            Require(node.Degree == node.Poles.Count - 1 && !node.IsPeriodic && node.Knots.Count == 0, "Snapshot Bezier metadata is inconsistent.");
            using var bezier = node.IsRational ? new Geom2d_BezierCurve(points, weights) : new Geom2d_BezierCurve(points);
            return bezier.Share();
        }
        Require(node.Kind == SketchNativeCurveKind.BSpline && node.Knots.Count >= 2, "Snapshot B-spline has too few knots.");
        using var knots = new TColStd_Array1OfReal(1, node.Knots.Count);
        using var multiplicities = new TColStd_Array1OfInteger(1, node.Knots.Count);
        for (int index = 0; index < node.Knots.Count; ++index)
        {
            double knot = node.Knots[index];
            int multiplicity = node.Multiplicities[index];
            Require(double.IsFinite(knot) && multiplicity > 0 && multiplicity <= node.Degree + 1 && (index == 0 || knot > node.Knots[index - 1]),
                "Snapshot knot table is invalid.");
            knots.SetValue(index + 1, knot);
            multiplicities.SetValue(index + 1, multiplicity);
        }
        using var spline = node.IsRational ? new Geom2d_BSplineCurve(points, weights, knots, multiplicities, node.Degree, node.IsPeriodic)
            : new Geom2d_BSplineCurve(points, knots, multiplicities, node.Degree, node.IsPeriodic);
        return spline.Share();
    }

    private static gp_Dir2d Direction(SketchVector2d direction)
    {
        direction.Validate(nameof(direction));
        Require(Math.Abs(double.Hypot(direction.X, direction.Y) - 1) <= 1e-10, "Snapshot direction must be a unit vector.");
        return new(direction.X, direction.Y);
    }
}
