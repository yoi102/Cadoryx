using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class FreeformAuthoring
{
    private static Handle_Geom_Curve GetEdgeCurve(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        double first = 0, last = 0;
        var curve = BRep_Tool.Curve(edge, ref first, ref last);
        if (!curve.IsNull()) return curve;
        curve?.Dispose();
        throw new InvalidOperationException("The edge has no usable 3D curve.");
    }

    private static Handle_Geom_Surface GetFaceSurface(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        using var face = TopoDSFunctions.Face(shape);
        var surface = BRep_Tool.Surface(face);
        if (!surface.IsNull()) return surface;
        surface?.Dispose();
        throw new InvalidOperationException("The face has no usable surface.");
    }

    public static IReadOnlyList<TopoDS_Shape> SplitCurve(TopoDS_Shape shape, IReadOnlyList<double> parameters)
    {
        NativeTopology.RequireShape(shape);
        ArgumentNullException.ThrowIfNull(parameters);
        double[] values = parameters.ToArray();
        for (int index = 0; index < values.Length; ++index)
            if (!double.IsFinite(values[index]) || index > 0 && values[index] <= values[index - 1])
                throw new ArgumentException("Split parameters must be finite and strictly increasing.", nameof(parameters));
        using var curve = GetEdgeCurve(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        double first = 0, last = 0;
        BRep_Tool.Range(edge, ref first, ref last);
        var result = new List<TopoDS_Shape>(values.Length + 1);
        try
        {
            double start = first;
            for (int index = 0; index <= values.Length; ++index)
            {
                double end = index == values.Length ? last : values[index];
                if (!double.IsFinite(end) || end <= start || end >= last && index < values.Length)
                    throw new ArgumentException("Curve split parameters must be strictly increasing inside the edge range.", nameof(parameters));
                using var segment = Handle_Geom_TrimmedCurve.Create(curve, start, end);
                using var basis = segment.Share();
                using var builder = new BRepBuilderAPI_MakeEdge(basis.AsGeom_Curve());
                if (!builder.IsDone())
                    throw new InvalidOperationException("OCCT could not build a curve split segment.");
                var member = builder.Edge();
                try { result.Add(member); }
                catch { member?.Dispose(); throw; }
                start = end;
            }
            return result.AsReadOnly();
        }
        catch
        {
            foreach (var member in result) member?.Dispose();
            throw;
        }
    }

    public static IReadOnlyList<FreeformSolution> ProjectPoint(TopoDS_Shape edge, ModelPoint point)
    {
        RequireFinite(point, nameof(point));
        using var curve = GetEdgeCurve(edge);
        using var nativePoint = new gp_Pnt(point.X, point.Y, point.Z);
        using var projection = new GeomAPI_ProjectPointOnCurve(nativePoint, curve);
        var result = new FreeformSolution[projection.NbPoints()];
        for (int index = 0; index < result.Length; ++index)
        {
            using var projected = projection.Point(index + 1);
            result[index] = new(new(projected.X(), projected.Y(), projected.Z()), point,
                projection.Parameter(index + 1), 0, 0, projection.Distance(index + 1));
        }
        return Array.AsReadOnly(result);
    }

    public static IReadOnlyList<FreeformSolution> CurveExtrema(TopoDS_Shape first, TopoDS_Shape second)
    {
        using var firstCurve = GetEdgeCurve(first);
        using var secondCurve = GetEdgeCurve(second);
        using var extrema = new GeomAPI_ExtremaCurveCurve(firstCurve, secondCurve);
        var result = new FreeformSolution[extrema.NbExtrema()];
        for (int index = 0; index < result.Length; ++index)
        {
            using var firstPoint = new gp_Pnt();
            using var secondPoint = new gp_Pnt();
            double firstParameter = 0, secondParameter = 0;
            extrema.Points(index + 1, firstPoint, secondPoint);
            extrema.Parameters(index + 1, ref firstParameter, ref secondParameter);
            result[index] = new(new(firstPoint.X(), firstPoint.Y(), firstPoint.Z()),
                new(secondPoint.X(), secondPoint.Y(), secondPoint.Z()),
                firstParameter, secondParameter, 0, extrema.Distance(index + 1));
        }
        return Array.AsReadOnly(result);
    }

    public static IReadOnlyList<FreeformSolution> IntersectCurveWithFace(TopoDS_Shape edge, TopoDS_Shape face)
    {
        using var curve = GetEdgeCurve(edge);
        using var surface = GetFaceSurface(face);
        using var intersection = new GeomAPI_IntCS(curve, surface);
        if (!intersection.IsDone())
            throw new InvalidOperationException("OCCT curve-surface intersection did not complete.");
        var result = new FreeformSolution[intersection.NbPoints()];
        for (int index = 0; index < result.Length; ++index)
        {
            double firstParameter = 0, secondParameter = 0, thirdParameter = 0;
            // Preserve the original adapter's parameter slots and native order.
            intersection.Parameters(index + 1, ref firstParameter, ref secondParameter, ref thirdParameter);
            using var point = intersection.Point(index + 1);
            var value = new ModelPoint(point.X(), point.Y(), point.Z());
            result[index] = new(value, value, firstParameter, secondParameter, thirdParameter, 0);
        }
        return Array.AsReadOnly(result);
    }
}
