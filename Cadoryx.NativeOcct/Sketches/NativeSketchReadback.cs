using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

internal static partial class NativeSketchReadback
{
    private const int MaximumTableCount = 1000000;

    internal static SketchNativeExpressionSnapshot2d Read(TopoDS_Shape shape, SketchPlane plane, double tolerance)
    {
        NativeTopology.RequireShape(shape);
        Require(shape.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE, "Snapshot requires a single edge.");
        using var edge = TopoDSFunctions.Edge(shape);
        var orientation = edge.Orientation();
        Require(orientation is TopAbs_Orientation.TopAbs_FORWARD or TopAbs_Orientation.TopAbs_REVERSED,
            "Snapshot cannot represent internal/external edge traversal.");
        double first = 0, last = 0;
        using var curve = BRep_Tool.Curve(edge, ref first, ref last);
        Bound(first, last);
        using var nativePlane = plane.BuildNative();
        var nodes = new List<SketchNativeCurveNode2d>();
        int poleCount = 0, knotCount = 0;
        Capture(curve, nativePlane, first, last, tolerance, 0, nodes, ref poleCount, ref knotCount);
        return new(plane, nodes.ToArray(), first, last, orientation == TopAbs_Orientation.TopAbs_REVERSED);
    }

    private static SketchNativeCurveNode2d Capture(Handle_Geom_Curve curve, gp_Pln plane, double first, double last,
        double tolerance, int depth, List<SketchNativeCurveNode2d> nodes, ref int poleCount, ref int knotCount)
    {
        Require(!curve.IsNull() && depth < 64, "Snapshot native tree exceeds64nodes or has a null basis.");
        double lower = curve.FirstParameter(), upper = curve.LastParameter();
        Bound(lower, upper);
        bool periodic = curve.IsPeriodic();
        SketchNativeCurveNode2d node;
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(curve);
        var offset = Handle_Geom_OffsetCurve.DownCast(curve);
        if (!trimmed.IsNull())
        {
            using var basis = trimmed.BasisCurve();
            node = new()
            {
                Kind = SketchNativeCurveKind.Trimmed,
                Basis = Capture(basis, plane, first, last, tolerance, depth + 1, nodes, ref poleCount, ref knotCount),
                FirstParameter = lower, LastParameter = upper, IsPeriodic = periodic
            };
        }
        else if (!offset.IsNull())
        {
            using var axis = plane.Axis();
            using var normal = axis.Direction();
            using var direction = offset.Direction();
            Require(direction.IsParallel(normal, 1e-10), "Snapshot offset direction leaves the sketch plane normal.");
            using var basis = offset.BasisCurve();
            var copiedBasis = Capture(basis, plane, first, last, tolerance, depth + 1, nodes, ref poleCount, ref knotCount);
            double distance = offset.Offset() * (direction.Dot(normal) < 0 ? -1 : 1);
            Require(double.IsFinite(distance), "Snapshot offset distance is not finite.");
            node = new()
            {
                Kind = SketchNativeCurveKind.Offset, Basis = copiedBasis, SignedOffset = distance,
                FirstParameter = lower, LastParameter = upper, IsPeriodic = periodic
            };
        }
        else
        {
            using var projected = NativeSketchProjection.Project(curve, plane, first, last, tolerance);
            node = CapturePrimitive(projected, lower, upper, periodic, ref poleCount, ref knotCount);
        }
        nodes.Add(node);
        return node;
    }

    private static SketchNativeCurveNode2d CapturePrimitive(Handle_Geom2d_Curve curve, double first, double last,
        bool periodic, ref int poleCount, ref int knotCount)
    {
        var line = Handle_Geom2d_Line.DownCast(curve);
        if (!line.IsNull())
        {
            using var origin = line.Location();
            using var direction = line.Direction();
            return new()
            {
                Kind = SketchNativeCurveKind.Line, FirstParameter = first, LastParameter = last, IsPeriodic = periodic,
                Origin = Copy(origin), XDirection = new(direction.X(), direction.Y())
            };
        }
        var circle = Handle_Geom2d_Circle.DownCast(curve);
        if (!circle.IsNull())
        {
            using var position = circle.Position();
            using var origin = position.Location();
            using var xDirection = position.XDirection();
            using var yDirection = position.YDirection();
            return new()
            {
                Kind = SketchNativeCurveKind.Circle, FirstParameter = first, LastParameter = last, IsPeriodic = periodic,
                Origin = Copy(origin), XDirection = new(xDirection.X(), xDirection.Y()), YDirection = new(yDirection.X(), yDirection.Y()),
                MajorRadius = circle.Radius(), MinorRadius = circle.Radius()
            };
        }
        var ellipse = Handle_Geom2d_Ellipse.DownCast(curve);
        if (!ellipse.IsNull())
        {
            using var position = ellipse.Position();
            using var origin = position.Location();
            using var xDirection = position.XDirection();
            using var yDirection = position.YDirection();
            return new()
            {
                Kind = SketchNativeCurveKind.Ellipse, FirstParameter = first, LastParameter = last, IsPeriodic = periodic,
                Origin = Copy(origin), XDirection = new(xDirection.X(), xDirection.Y()), YDirection = new(yDirection.X(), yDirection.Y()),
                MajorRadius = ellipse.MajorRadius(), MinorRadius = ellipse.MinorRadius()
            };
        }
        var bezier = Handle_Geom2d_BezierCurve.DownCast(curve);
        if (!bezier.IsNull())
        {
            int count = bezier.NbPoles();
            Require(count <= MaximumTableCount - poleCount, "Snapshot pole count exceeds its resource bound.");
            var poles = new SketchPoint2d[count];
            var weights = new double[count];
            for (int index = 1; index <= count; ++index)
            {
                using var point = bezier.Pole(index);
                poles[index - 1] = Copy(point);
                weights[index - 1] = bezier.Weight(index);
            }
            poleCount += count;
            return new()
            {
                Kind = SketchNativeCurveKind.Bezier, FirstParameter = first, LastParameter = last, Degree = bezier.Degree(),
                IsRational = bezier.IsRational(), Poles = Array.AsReadOnly(poles), Weights = Array.AsReadOnly(weights)
            };
        }
        var spline = Handle_Geom2d_BSplineCurve.DownCast(curve);
        Require(!spline.IsNull(), "Unsupported exact native sketch primitive.");
        int splinePoles = spline.NbPoles(), splineKnots = spline.NbKnots();
        Require(splinePoles <= MaximumTableCount - poleCount && splineKnots <= MaximumTableCount - knotCount,
            "Snapshot table count exceeds its resource bound.");
        var copiedPoles = new SketchPoint2d[splinePoles];
        var copiedWeights = new double[splinePoles];
        var knots = new double[splineKnots];
        var multiplicities = new int[splineKnots];
        for (int index = 1; index <= splinePoles; ++index)
        {
            using var point = spline.Pole(index);
            copiedPoles[index - 1] = Copy(point);
            copiedWeights[index - 1] = spline.Weight(index);
        }
        for (int index = 1; index <= splineKnots; ++index)
        {
            knots[index - 1] = spline.Knot(index);
            multiplicities[index - 1] = spline.Multiplicity(index);
        }
        poleCount += splinePoles;
        knotCount += splineKnots;
        return new()
        {
            Kind = SketchNativeCurveKind.BSpline, FirstParameter = first, LastParameter = last, Degree = spline.Degree(),
            IsPeriodic = spline.IsPeriodic(), IsRational = spline.IsRational(), Poles = Array.AsReadOnly(copiedPoles),
            Weights = Array.AsReadOnly(copiedWeights), Knots = Array.AsReadOnly(knots), Multiplicities = Array.AsReadOnly(multiplicities)
        };
    }

    internal static SketchEvaluation Evaluate(SketchNativeExpressionSnapshot2d snapshot, double parameter, int order)
    {
        Require(snapshot.Nodes.Count is >= 1 and <= 64, "Snapshot summary exceeds its resource bound or has invalid direction.");
        Bound(snapshot.FirstParameter, snapshot.LastParameter);
        Require(double.IsFinite(parameter) && parameter >= snapshot.FirstParameter && parameter <= snapshot.LastParameter && order is >= 1 and <= 3,
            "Snapshot evaluation parameter or derivative order is out of range.");
        using var curve = Build(snapshot.Nodes);
        Require(curve.IsPeriodic() || snapshot.FirstParameter >= snapshot.Curve.FirstParameter && snapshot.LastParameter <= snapshot.Curve.LastParameter,
            "Snapshot edge interval leaves its native root.");
        double native = snapshot.Reversed ? snapshot.FirstParameter + (snapshot.LastParameter - parameter) : parameter;
        using var point = curve.Value(native);
        var derivative = NativeSketchDerivatives.Derivative(curve, native, order);
        if (snapshot.Reversed && order % 2 != 0) derivative = new(-derivative.X, -derivative.Y);
        Require(double.IsFinite(point.X()) && double.IsFinite(point.Y()) && double.IsFinite(derivative.X) && double.IsFinite(derivative.Y),
            "Snapshot evaluation is not finite.");
        return new(Copy(point), derivative, parameter, (parameter - snapshot.FirstParameter) / (snapshot.LastParameter - snapshot.FirstParameter));
    }

    private static SketchPoint2d Copy(gp_Pnt2d point) => new(point.X(), point.Y());

    private static void Bound(double first, double last)
        => Require(double.IsFinite(first) && double.IsFinite(last) && first < last, "Snapshot curve has invalid parameter bounds.");
}
