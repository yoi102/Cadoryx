using OCCT;

namespace Cadoryx.NativeOcct;

public static partial class FreeformAuthoring
{
    public static TopoDS_Shape CreateCurve(FreeformCurveDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        using var curve = BuildCurve(definition);
        using var builder = new BRepBuilderAPI_MakeEdge(curve);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT freeform edge construction did not complete.");
        var result = builder.Edge();
        if (definition.ParameterRange is not { } range) return result;
        try { return SegmentCurve(result, range); }
        finally { result?.Dispose(); }
    }

    private static Geom_Curve BuildCurve(FreeformCurveDefinition definition)
    {
        var points = definition.CopyPoles();
        var values = definition.CopyWeights();
        using var poles = new TColgp_Array1OfPnt(1, points.Length);
        using var weights = new TColStd_Array1OfReal(1, points.Length);
        for (int index = 0; index < points.Length; ++index)
        {
            using var point = new gp_Pnt(points[index].X, points[index].Y, points[index].Z);
            poles.SetValue(index + 1, point);
            weights.SetValue(index + 1, values.Length == 0 ? 1 : values[index]);
        }
        if (definition.Kind == FreeformGeometryKind.Bezier)
        {
            using var bezier = values.Length == 0
                ? new Geom_BezierCurve(poles)
                : new Geom_BezierCurve(poles, weights);
            return bezier.Share();
        }
        using var knots = CopyNative(definition.CopyKnots());
        using var multiplicities = CopyNative(definition.CopyMultiplicities());
        using var spline = values.Length == 0
            ? new Geom_BSplineCurve(poles, knots, multiplicities, definition.Degree, definition.Periodic)
            : new Geom_BSplineCurve(poles, weights, knots, multiplicities, definition.Degree, definition.Periodic);
        return spline.Share();
    }

    public static TopoDS_Shape SegmentCurve(TopoDS_Shape edge, ParameterRange range)
    {
        range.Validate(nameof(range));
        return EditCurve(edge, 3, 0, range.First, range.Last);
    }

    public static TopoDS_Shape ElevateCurveDegree(TopoDS_Shape edge, int degree)
        => EditCurve(edge, 1, degree, 0, 0);

    public static TopoDS_Shape ReverseCurve(TopoDS_Shape edge)
        => EditCurve(edge, 2, 0, 0, 0);

    private static TopoDS_Shape EditCurve(TopoDS_Shape edge, int operation, int degree, double firstParameter, double lastParameter)
    {
        NativeTopology.RequireShape(edge);
        using var nativeEdge = TKBRep.TopoDS_Edge(edge);
        double first = 0, last = 0;
        using var source = BRep_Tool.Curve(nativeEdge, ref first, ref last);
        if (source.IsNull())
            throw new InvalidOperationException("The edge has no usable 3D curve.");
        var trimmed = OcctHandles.DownCast<Geom_TrimmedCurve>(source);
        using var basis = trimmed.IsNull() ? source.Share() : trimmed.BasisCurve();
        var sourceBezier = OcctHandles.DownCast<Geom_BezierCurve>(basis);
        var sourceSpline = OcctHandles.DownCast<Geom_BSplineCurve>(basis);
        if (!sourceBezier.IsNull())
        {
            // D155 owns a new object created by the original native copy constructor.
            using var bezier = new Geom_BezierCurve(sourceBezier);
            switch (operation)
            {
                case 1:
                    if (degree < 1) throw new ArgumentOutOfRangeException(nameof(degree));
                    bezier.Increase(degree);
                    break;
                case 2: bezier.Reverse(); break;
                case 3: bezier.Segment(firstParameter, lastParameter); break;
                default: throw new ArgumentOutOfRangeException(nameof(operation));
            }
            using var curve = bezier.Share();
            return BuildEditedEdge(curve);
        }
        if (sourceSpline.IsNull())
            throw new ArgumentException("Curve editing requires a Bezier or B-spline basis.", nameof(edge));
        // D155 owns a new object created by the original native copy constructor.
        using var spline = new Geom_BSplineCurve(sourceSpline);
        switch (operation)
        {
            case 1:
                if (degree < 1) throw new ArgumentOutOfRangeException(nameof(degree));
                spline.IncreaseDegree(degree);
                break;
            case 2: spline.Reverse(); break;
            case 3: spline.Segment(firstParameter, lastParameter); break;
            default: throw new ArgumentOutOfRangeException(nameof(operation));
        }
        using var edited = spline.Share();
        return BuildEditedEdge(edited);
    }

    private static TopoDS_Shape BuildEditedEdge(Geom_Curve curve)
    {
        using var builder = new BRepBuilderAPI_MakeEdge(curve);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT could not build the edited curve edge.");
        return builder.Edge();
    }

    public static TopoDS_Shape CreateSurfaceFace(FreeformSurfaceDefinition definition, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(definition);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var surface = BuildSurface(definition);
        using var builder = new BRepBuilderAPI_MakeFace();
        if (definition.Bounds is { } bounds)
            builder.Init(surface, bounds.FirstU, bounds.LastU, bounds.FirstV, bounds.LastV, tolerance);
        else
            builder.Init(surface, true, tolerance);
        if (!builder.IsDone())
            throw new InvalidOperationException("OCCT freeform face construction did not complete.");
        return builder.Face();
    }

    private static Geom_Surface BuildSurface(FreeformSurfaceDefinition definition)
    {
        var points = definition.CopyPoles();
        var values = definition.CopyWeights();
        using var poles = new TColgp_Array2OfPnt(1, definition.UPoleCount, 1, definition.VPoleCount);
        using var weights = new TColStd_Array2OfReal(1, definition.UPoleCount, 1, definition.VPoleCount);
        for (int u = 0; u < definition.UPoleCount; ++u)
        for (int v = 0; v < definition.VPoleCount; ++v)
        {
            int index = u * definition.VPoleCount + v;
            using var point = new gp_Pnt(points[index].X, points[index].Y, points[index].Z);
            poles.SetValue(u + 1, v + 1, point);
            weights.SetValue(u + 1, v + 1, values.Length == 0 ? 1 : values[index]);
        }
        if (definition.Kind == FreeformGeometryKind.Bezier)
        {
            using var bezier = values.Length == 0
                ? new Geom_BezierSurface(poles)
                : new Geom_BezierSurface(poles, weights);
            return bezier.Share();
        }
        using var uKnots = CopyNative(definition.CopyUKnots());
        using var vKnots = CopyNative(definition.CopyVKnots());
        using var uMultiplicities = CopyNative(definition.CopyUMultiplicities());
        using var vMultiplicities = CopyNative(definition.CopyVMultiplicities());
        using var spline = values.Length == 0
            ? new Geom_BSplineSurface(poles, uKnots, vKnots, uMultiplicities, vMultiplicities,
                definition.UDegree, definition.VDegree, definition.UPeriodic, definition.VPeriodic)
            : new Geom_BSplineSurface(poles, weights, uKnots, vKnots, uMultiplicities, vMultiplicities,
                definition.UDegree, definition.VDegree, definition.UPeriodic, definition.VPeriodic);
        return spline.Share();
    }

    private static TColStd_Array1OfReal CopyNative(double[] values)
    {
        var result = new TColStd_Array1OfReal(1, values.Length);
        try
        {
            for (int index = 0; index < values.Length; ++index) result.SetValue(index + 1, values[index]);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static TColStd_Array1OfInteger CopyNative(int[] values)
    {
        var result = new TColStd_Array1OfInteger(1, values.Length);
        try
        {
            for (int index = 0; index < values.Length; ++index) result.SetValue(index + 1, values[index]);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }
}
