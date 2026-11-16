using OCCT;
using static Cadoryx.NativeOcct.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct;

internal static class NativeSketchProjection
{
    internal static Handle_Geom2d_Curve Project(Handle_Geom_Curve curve, gp_Pln plane,
        double first, double last, double tolerance, int depth = 0)
    {
        Require(!curve.IsNull() && depth <= 64, "Invalid or over-deep native expression basis.");
        using var trimmed = Handle_Geom_TrimmedCurve.DownCast(curve);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            using var projected = Project(basis, plane, first, last, tolerance, depth + 1);
            using var result = Handle_Geom2d_TrimmedCurve.Create(projected, first, last, true, false);
            return result.AsGeom2d_Curve();
        }
        using var axis = plane.Axis();
        using var normal = axis.Direction();
        using var offset = Handle_Geom_OffsetCurve.DownCast(curve);
        if (!offset.IsNull())
        {
            using var direction = offset.Direction();
            Require(direction.IsParallel(normal, 1e-10), "Offset direction is not parallel to the sketch plane normal.");
            using var basis = offset.BasisCurve();
            using var projected = Project(basis, plane, first, last, tolerance, depth + 1);
            using var domain = Handle_Geom2dAdaptor_Curve.Create(projected, first, last);
            NativeSketchContinuation.RequireC1(domain.Continuity(), "Exact offset pcurve finite basis must be at least C1.");
            double sign = direction.Dot(normal) < 0 ? -1 : 1;
            using var result = Handle_Geom2d_OffsetCurve.Create(projected, offset.Offset() * sign, true);
            return result.AsGeom2d_Curve();
        }
        RequirePlanarBasis(curve, plane, normal, tolerance);
        var projection = GeomAPI.To2d(curve, plane);
        try
        {
            Require(!projection.IsNull(), "Exact sketch support could not be projected into its plane.");
            return projection;
        }
        catch { projection.Dispose(); throw; }
    }

    private static void RequirePlanarBasis(Handle_Geom_Curve curve, gp_Pln plane, gp_Dir normal, double tolerance)
    {
        using var line = Handle_Geom_Line.DownCast(curve);
        if (!line.IsNull())
        {
            using var native = line.Lin();
            using var origin = native.Location();
            using var direction = native.Direction();
            PointInPlane(origin, plane, tolerance);
            Require(Math.Abs(direction.Dot(normal)) <= 1e-10, "Line direction leaves the sketch plane.");
            return;
        }
        using var circle = Handle_Geom_Circle.DownCast(curve);
        if (!circle.IsNull())
        {
            using var native = circle.Circ();
            using var origin = native.Location();
            using var axis = native.Axis();
            using var direction = axis.Direction();
            PointInPlane(origin, plane, tolerance);
            Require(direction.IsParallel(normal, 1e-10), "Circle support is not in the sketch plane.");
            return;
        }
        using var ellipse = Handle_Geom_Ellipse.DownCast(curve);
        if (!ellipse.IsNull())
        {
            using var native = ellipse.Elips();
            using var origin = native.Location();
            using var axis = native.Axis();
            using var direction = axis.Direction();
            PointInPlane(origin, plane, tolerance);
            Require(direction.IsParallel(normal, 1e-10), "Ellipse support is not in the sketch plane.");
            return;
        }
        using var bezier = Handle_Geom_BezierCurve.DownCast(curve);
        if (!bezier.IsNull())
        {
            for (int index = 1; index <= bezier.NbPoles(); ++index)
            {
                using var point = bezier.Pole(index);
                PointInPlane(point, plane, tolerance);
            }
            return;
        }
        using var spline = Handle_Geom_BSplineCurve.DownCast(curve);
        Require(!spline.IsNull(), "The wire contains an unsupported exact sketch basis.");
        for (int index = 1; index <= spline.NbPoles(); ++index)
        {
            using var point = spline.Pole(index);
            PointInPlane(point, plane, tolerance);
        }
    }

    private static void PointInPlane(gp_Pnt point, gp_Pln plane, double tolerance)
        => Require(plane.Distance(point) <= tolerance, "Expression wire support does not lie in the requested plane.");
}
