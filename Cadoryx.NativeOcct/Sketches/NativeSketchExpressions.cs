using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;

internal static class NativeSketchExpressions
{
    private static SketchCurveExpression2d[] Nodes(SketchCurveExpression2d expression)
    {
        var nodes = new List<SketchCurveExpression2d>();
        for (var current = expression; current is not null; current = current.Basis) nodes.Add(current);
        Require(nodes.Count is >= 1 and <= 64, "Expression chain must contain1through64nodes.");
        nodes.Reverse();
        var primitive = nodes[0].Primitive ?? throw new ArgumentException("Expression chain requires its primitive basis.");
        Require(primitive.Poles.Count <= 1000000 && primitive.Knots.Count <= 1000000, "Invalid expression primitive tables.");
        return nodes.ToArray();
    }

    private static Handle_Geom2d_Curve Primitive(SketchCurve2d definition)
    {
        using var curve = definition.BuildNative();
        if (definition.Kind is SketchCurveKind.Circle or SketchCurveKind.Ellipse)
        {
            var trimmed = Handle_Geom2d_TrimmedCurve.DownCast(curve);
            if (!trimmed.IsNull()) return trimmed.BasisCurve();
        }
        return curve.Share();
    }

    internal static Handle_Geom2d_Curve Build2d(SketchCurveExpression2d expression)
    {
        var nodes = Nodes(expression);
        return Build2d(nodes, nodes.Length);
    }

    private static Handle_Geom2d_Curve Build2d(IReadOnlyList<SketchCurveExpression2d> nodes, int count)
    {
        var curves = new List<Handle_Geom2d_Curve>(count);
        try
        {
            for (int index = 0; index < count; ++index)
            {
                var node = nodes[index];
                Handle_Geom2d_Curve curve;
                switch (node.Kind)
                {
                    case SketchCurveExpressionKind.Primitive:
                        curve = Primitive(node.Primitive!);
                        break;
                    case SketchCurveExpressionKind.Continuation:
                        curve = NativeSketchContinuation.Continue(curves[index - 1], node.FirstParameter, node.LastParameter);
                        break;
                    case SketchCurveExpressionKind.Offset:
                    {
                        var basis = curves[index - 1];
                        using var domain = Handle_Geom2dAdaptor_Curve.Create(basis, node.FirstParameter, node.LastParameter);
                        NativeSketchContinuation.RequireC1(domain.Continuity());
                        double sign = nodes[index - 1].Reversed ? -1 : 1;
                        using var offset = Handle_Geom2d_OffsetCurve.Create(basis, node.SignedOffset * sign, true);
                        curve = offset.Share().AsGeom2d_Curve();
                        break;
                    }
                    default: throw new ArgumentOutOfRangeException(nameof(nodes));
                }
                try { curves.Add(curve); }
                catch { curve?.Dispose(); throw; }
            }
            return curves[^1].Share();
        }
        finally { foreach (var curve in curves) curve?.Dispose(); }
    }

    private static Handle_Geom_Curve Build3d(SketchCurveExpression2d expression, gp_Pln plane)
    {
        var nodes = Nodes(expression);
        var curves = new List<Handle_Geom_Curve>(nodes.Length);
        try
        {
            for (int index = 0; index < nodes.Length; ++index)
            {
                var node = nodes[index];
                Handle_Geom_Curve curve;
                switch (node.Kind)
                {
                    case SketchCurveExpressionKind.Primitive:
                    {
                        using var primitive = Primitive(node.Primitive!);
                        curve = GeomAPI.To3d(primitive, plane);
                        break;
                    }
                    case SketchCurveExpressionKind.Continuation:
                    {
                        using var continued = Build2d(nodes, index + 1);
                        curve = NativeSketchContinuation.Lift(continued, plane);
                        break;
                    }
                    case SketchCurveExpressionKind.Offset:
                    {
                        var basis = curves[index - 1];
                        using var domain = Handle_GeomAdaptor_Curve.Create(basis, node.FirstParameter, node.LastParameter);
                        NativeSketchContinuation.RequireC1(domain.Continuity());
                        double sign = nodes[index - 1].Reversed ? -1 : 1;
                        using var axis = plane.Axis();
                        using var normal = axis.Direction();
                        using var offset = Handle_Geom_OffsetCurve.Create(basis, node.SignedOffset * sign, normal, true);
                        curve = offset.Share().AsGeom_Curve();
                        break;
                    }
                    default: throw new ArgumentOutOfRangeException(nameof(nodes));
                }
                try
                {
                    Require(!curve.IsNull(), "Exact expression could not be lifted into its plane.");
                    curves.Add(curve);
                }
                catch { curve?.Dispose(); throw; }
            }
            return curves[^1].Share();
        }
        finally { foreach (var curve in curves) curve?.Dispose(); }
    }

    private static double Parameter(SketchCurveExpression2d root, double parameter)
    {
        Require(double.IsFinite(parameter) && parameter >= root.FirstParameter && parameter <= root.LastParameter,
            "Expression evaluation parameter lies outside the finite interval.");
        return root.Reversed ? root.FirstParameter + root.LastParameter - parameter : parameter;
    }

    private static double NormalizedParameter(SketchCurveExpression2d root, double parameter)
        => (parameter - root.FirstParameter) / (root.LastParameter - root.FirstParameter);

    private static double ResultParameter(SketchCurveExpression2d root, double parameter)
        => Parameter(root, Math.Clamp(parameter, root.FirstParameter, root.LastParameter));

    private static Handle_Geom2d_Curve Bounded(SketchCurveExpression2d expression)
    {
        using var curve = Build2d(expression);
        using var trimmed = Handle_Geom2d_TrimmedCurve.Create(curve, expression.FirstParameter, expression.LastParameter, true, false);
        return trimmed.Share().AsGeom2d_Curve();
    }

    internal static SketchEvaluation Evaluate(SketchCurveExpression2d expression, double parameter)
    {
        using var curve = Build2d(expression);
        using var point = new gp_Pnt2d();
        using var derivative = new gp_Vec2d();
        curve.D1(Parameter(expression, parameter), point, derivative);
        if (expression.Reversed) derivative.Reverse();
        Require(double.IsFinite(point.X()) && double.IsFinite(point.Y()) && double.IsFinite(derivative.X()) && double.IsFinite(derivative.Y()),
            "Expression evaluation is not finite at the requested parameter.");
        return new(new(point.X(), point.Y()), new(derivative.X(), derivative.Y()), parameter, NormalizedParameter(expression, parameter));
    }

    internal static SketchVector2d Derivative(SketchCurveExpression2d expression, double parameter, int order)
    {
        using var curve = Build2d(expression);
        var result = NativeSketchDerivatives.Derivative(curve, Parameter(expression, parameter), order);
        if (expression.Reversed && order % 2 != 0) result = new(-result.X, -result.Y);
        return result;
    }

    internal static TopoDS_Shape CreateEdge(SketchCurveExpression2d expression, SketchPlane plane)
    {
        using var nativePlane = plane.BuildNative();
        using var curve = Build3d(expression, nativePlane);
        using var builder = new BRepBuilderAPI_MakeEdge(curve, expression.FirstParameter, expression.LastParameter);
        Require(builder.IsDone(), "Exact expression could not create a finite BRep edge.");
        var edge = builder.Edge();
        try
        {
            double first = 0, last = 0;
            BRep_Tool.Range(edge, ref first, ref last);
            if (first != expression.FirstParameter || last != expression.LastParameter)
            {
                using var topology = new BRep_Builder();
                topology.Range(edge, expression.FirstParameter, expression.LastParameter);
                using var firstVertex = new TopoDS_Vertex();
                using var lastVertex = new TopoDS_Vertex();
                TopExp.Vertices(edge, firstVertex, lastVertex);
                if (!firstVertex.IsNull()) topology.UpdateVertex(firstVertex, expression.FirstParameter, edge, BRep_Tool.Tolerance(firstVertex));
                if (!lastVertex.IsNull()) topology.UpdateVertex(lastVertex, expression.LastParameter, edge, BRep_Tool.Tolerance(lastVertex));
            }
            if (expression.Reversed) edge.Reverse();
            Require(NativeBrep.IsValid(edge, true), "Exact expression edge is invalid.");
            return edge;
        }
        catch { edge?.Dispose(); throw; }
    }

    internal static IReadOnlyList<SketchProjection> Project(SketchCurveExpression2d expression, SketchPoint2d point)
    {
        using var nativePoint = NativeSketchCurve.Point(point);
        using var curve = Bounded(expression);
        using var projection = new Geom2dAPI_ProjectPointOnCurve(nativePoint, curve, expression.FirstParameter, expression.LastParameter);
        int count = projection.NbPoints();
        Require(count <= 1000000, "Projection exceeds the result resource bound.");
        var values = new SketchProjection[count];
        for (int index = 1; index <= count; ++index)
        {
            using var projected = projection.Point(index);
            double parameter = ResultParameter(expression, projection.Parameter(index));
            values[index - 1] = new(new(projected.X(), projected.Y()), parameter, NormalizedParameter(expression, parameter), projection.Distance(index));
        }
        return Array.AsReadOnly(values.OrderBy(value => value.Distance).ThenBy(value => value.NativeParameter).ToArray());
    }

    internal static SketchIntersectionInspection Intersect(SketchCurveExpression2d first, SketchCurveExpression2d? second, double tolerance)
    {
        using var firstCurve = Bounded(first);
        using var secondCurve = second is null ? null : Bounded(second);
        using var intersection = second is null ? new Geom2dAPI_InterCurveCurve(firstCurve, tolerance)
            : new Geom2dAPI_InterCurveCurve(firstCurve, secondCurve!, tolerance);
        using var intersector = intersection.Intersector();
        Require(intersector.IsDone(), "Exact expression intersection did not complete.");
        int points = intersection.NbPoints(), intervals = intersection.NbSegments();
        Require(points is >= 0 and <= 1000000 && intervals >= 0 && intervals <= (1000000 - points) / 2,
            "Intersection exceeds the result resource bound.");
        var values = new List<SketchIntersection>(points + 2 * intervals);
        var secondRoot = second ?? first;
        for (int index = 1; index <= points; ++index)
        {
            using var point = intersector.Point(index);
            Append(point);
        }
        for (int index = 1; index <= intervals; ++index)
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
        return new(values.OrderBy(value => value.FirstNativeParameter).ThenBy(value => value.SecondNativeParameter).ToArray(), points, intervals);

        void Append(IntRes2d_IntersectionPoint nativePoint)
        {
            using var point = nativePoint.Value();
            double firstParameter = ResultParameter(first, nativePoint.ParamOnFirst());
            double secondParameter = ResultParameter(secondRoot, nativePoint.ParamOnSecond());
            values.Add(new(new(point.X(), point.Y()), firstParameter, secondParameter,
                NormalizedParameter(first, firstParameter), NormalizedParameter(secondRoot, secondParameter)));
        }
    }
}
