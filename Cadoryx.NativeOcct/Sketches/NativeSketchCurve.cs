using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

internal static class NativeSketchCurve
{
    internal static Handle_Geom2d_Curve Build(SketchCurve2d definition)
    {
        using var basis = BuildBasis(definition);
        if (definition.Kind is SketchCurveKind.Circle or SketchCurveKind.Ellipse)
        {
            using var trimmed = Handle_Geom2d_TrimmedCurve.Create(basis, definition.FirstParameter, definition.LastParameter);
            return trimmed.Share().AsGeom2d_Curve();
        }
        if (definition.Kind == SketchCurveKind.Segment ||
            definition.FirstParameter > basis.FirstParameter() + Precision.PConfusion() ||
            definition.LastParameter < basis.LastParameter() - Precision.PConfusion())
        {
            using var trimmed = Handle_Geom2d_TrimmedCurve.Create(basis, definition.FirstParameter, definition.LastParameter, true, false);
            return trimmed.Share().AsGeom2d_Curve();
        }
        return basis.Share();
    }

    private static Handle_Geom2d_Curve BuildBasis(SketchCurve2d definition)
    {
        var points = definition.Poles;
        switch (definition.Kind)
        {
            case SketchCurveKind.Segment:
            {
                using var first = Point(points[0]);
                using var last = Point(points[1]);
                using var delta = new gp_Vec2d(first, last);
                Require(delta.Magnitude() > Precision.Confusion(), "A sketch segment must have non-zero length.");
                using var direction = new gp_Dir2d(delta);
                using var line = new gp_Lin2d(first, direction);
                using var curve = Handle_Geom2d_Line.Create(line);
                return curve.Share().AsGeom2d_Curve();
            }
            case SketchCurveKind.Circle:
            case SketchCurveKind.Ellipse:
            {
                Require(double.IsFinite(definition.MajorRadius) && definition.MajorRadius > 0 && double.IsFinite(definition.AxisAngle),
                    "A sketch circle or ellipse requires a finite center, axis angle, and positive radius.");
                using var center = Point(points[0]);
                using var xDirection = new gp_Dir2d(Math.Cos(definition.AxisAngle), Math.Sin(definition.AxisAngle));
                using var axes = new gp_Ax22d(center, xDirection, true);
                if (definition.Kind == SketchCurveKind.Circle)
                {
                    using var circle = new gp_Circ2d(axes, definition.MajorRadius);
                    using var curve = Handle_Geom2d_Circle.Create(circle);
                    return curve.Share().AsGeom2d_Curve();
                }
                Require(double.IsFinite(definition.MinorRadius) && definition.MinorRadius > 0 && definition.MinorRadius <= definition.MajorRadius,
                    "A sketch ellipse requires positive major/minor radii with major radius not smaller than minor radius.");
                using var ellipse = new gp_Elips2d(axes, definition.MajorRadius, definition.MinorRadius);
                using var ellipticCurve = Handle_Geom2d_Ellipse.Create(ellipse);
                return ellipticCurve.Share().AsGeom2d_Curve();
            }
            case SketchCurveKind.Bezier:
            case SketchCurveKind.BSpline:
                return BuildFreeform(definition, points);
            default:
                throw new ArgumentOutOfRangeException(nameof(definition), "The sketch-curve kind is unknown.");
        }
    }

    private static Handle_Geom2d_Curve BuildFreeform(SketchCurve2d definition, IReadOnlyList<SketchPoint2d> points)
    {
        var copiedWeights = definition.Weights;
        using var poles = new NCollection_Array1_gp_Pnt2d(1, points.Count);
        using var weights = new NCollection_Array1_double(1, points.Count);
        for (int index = 0; index < points.Count; ++index)
        {
            using var point = Point(points[index]);
            poles.SetValue(index + 1, point);
            double weight = copiedWeights.Count == 0 ? 1 : copiedWeights[index];
            Require(double.IsFinite(weight) && weight > 0, "Sketch-curve weights must be finite and positive.");
            weights.SetValue(index + 1, weight);
        }
        if (definition.Kind == SketchCurveKind.Bezier)
        {
            Require(points.Count <= Handle_Geom2d_BezierCurve.MaxDegree() + 1, "The sketch Bezier degree exceeds the OCCT maximum.");
            using var bezier = definition.IsRational
                ? Handle_Geom2d_BezierCurve.Create(poles, weights)
                : Handle_Geom2d_BezierCurve.Create(poles);
            return bezier.Share().AsGeom2d_Curve();
        }
        var copiedKnots = definition.Knots;
        var copiedMultiplicities = definition.Multiplicities;
        Require(definition.Degree <= Handle_Geom2d_BSplineCurve.MaxDegree(), "Invalid sketch B-spline degree.");
        using var knots = new NCollection_Array1_double(1, copiedKnots.Count);
        using var multiplicities = new NCollection_Array1_int(1, copiedMultiplicities.Count);
        for (int index = 0; index < copiedKnots.Count; ++index)
        {
            knots.SetValue(index + 1, copiedKnots[index]);
            multiplicities.SetValue(index + 1, copiedMultiplicities[index]);
        }
        using var spline = definition.IsRational
            ? Handle_Geom2d_BSplineCurve.Create(poles, weights, knots, multiplicities, definition.Degree, definition.Periodic)
            : Handle_Geom2d_BSplineCurve.Create(poles, knots, multiplicities, definition.Degree, definition.Periodic);
        return spline.Share().AsGeom2d_Curve();
    }

    internal static double BasisParameter(SketchCurve2d definition, double parameter)
        => definition.Reversed ? definition.FirstParameter + definition.LastParameter - parameter : parameter;

    internal static double ResultParameter(SketchCurve2d definition, double parameter)
    {
        if (definition.Kind is SketchCurveKind.Circle or SketchCurveKind.Ellipse)
            parameter += Math.Tau * Math.Ceiling((definition.FirstParameter - parameter - 1e-12) / Math.Tau);
        parameter = Math.Clamp(parameter, definition.FirstParameter, definition.LastParameter);
        return BasisParameter(definition, parameter);
    }

    internal static gp_Pnt2d Point(SketchPoint2d point)
    {
        point.Validate(nameof(point));
        return new(point.X, point.Y);
    }

    internal static gp_Pln BuildPlane(SketchPlane plane)
    {
        using var origin = NativeFeatureGeometry.Point(plane.Origin);
        using var xVector = new gp_Vec(plane.XDirection.X, plane.XDirection.Y, plane.XDirection.Z);
        using var yVector = new gp_Vec(plane.YDirection.X, plane.YDirection.Y, plane.YDirection.Z);
        Require(xVector.SquareMagnitude() > gp.Resolution() && yVector.SquareMagnitude() > gp.Resolution(),
            "Sketch-plane axes must be non-zero.");
        using var cross = xVector.Crossed(yVector);
        Require(cross.SquareMagnitude() > gp.Resolution(), "Sketch-plane axes must be linearly independent.");
        using var xDirection = new gp_Dir(xVector);
        using var yDirection = new gp_Dir(yVector);
        Require(Math.Abs(xDirection.Dot(yDirection)) <= 1e-10, "Sketch-plane axes must be orthogonal.");
        using var normal = new gp_Dir(cross);
        using var axes = new gp_Ax3(origin, normal, xDirection);
        return new(axes);
    }
}
