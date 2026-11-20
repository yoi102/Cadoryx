using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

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

    private static Handle_Geom_Curve BuildCurve(FreeformCurveDefinition definition)
    {
        var points = definition.CopyPoles();
        var values = definition.CopyWeights();
        using var poles = new NCollection_Array1_gp_Pnt(1, points.Length);
        using var weights = new NCollection_Array1_double(1, points.Length);
        for (int index = 0; index < points.Length; ++index)
        {
            using var point = new gp_Pnt(points[index].X, points[index].Y, points[index].Z);
            poles.SetValue(index + 1, point);
            weights.SetValue(index + 1, values.Length == 0 ? 1 : values[index]);
        }
        if (definition.Kind == FreeformGeometryKind.Bezier)
        {
            using var bezier = values.Length == 0
                ? Handle_Geom_BezierCurve.Create(poles)
                : Handle_Geom_BezierCurve.Create(poles, weights);
            return bezier.Share().AsGeom_Curve();
        }
        using var knots = CopyNative(definition.CopyKnots());
        using var multiplicities = CopyNative(definition.CopyMultiplicities());
        using var spline = values.Length == 0
            ? Handle_Geom_BSplineCurve.Create(poles, knots, multiplicities, definition.Degree, definition.Periodic)
            : Handle_Geom_BSplineCurve.Create(poles, weights, knots, multiplicities, definition.Degree, definition.Periodic);
        return spline.Share().AsGeom_Curve();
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
        using var nativeEdge = TopoDSFunctions.Edge(edge);
        double first = 0, last = 0;
        using var source = BRep_Tool.Curve(nativeEdge, ref first, ref last);
        if (source.IsNull())
            throw new InvalidOperationException("The edge has no usable 3D curve.");
        var trimmed = Handle_Geom_TrimmedCurve.DownCast(source);
        using var basis = trimmed.IsNull() ? source.Share() : trimmed.BasisCurve();
        var sourceBezier = Handle_Geom_BezierCurve.DownCast(basis);
        var sourceSpline = Handle_Geom_BSplineCurve.DownCast(basis);
        if (!sourceBezier.IsNull())
        {
            // D155 owns a new object created by the original native copy constructor.
            using var bezier = Handle_Geom_BezierCurve.Create(sourceBezier);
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
            return BuildEditedEdge(curve.AsGeom_Curve());
        }
        if (sourceSpline.IsNull())
            throw new ArgumentException("Curve editing requires a Bezier or B-spline basis.", nameof(edge));
        // D155 owns a new object created by the original native copy constructor.
        using var spline = Handle_Geom_BSplineCurve.Create(sourceSpline);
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
        return BuildEditedEdge(edited.AsGeom_Curve());
    }

    private static TopoDS_Shape BuildEditedEdge(Handle_Geom_Curve curve)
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

    private static Handle_Geom_Surface BuildSurface(FreeformSurfaceDefinition definition)
    {
        var points = definition.CopyPoles();
        var values = definition.CopyWeights();
        using var poles = new NCollection_Array2_gp_Pnt(1, definition.UPoleCount, 1, definition.VPoleCount);
        using var weights = new NCollection_Array2_double(1, definition.UPoleCount, 1, definition.VPoleCount);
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
                ? Handle_Geom_BezierSurface.Create(poles)
                : Handle_Geom_BezierSurface.Create(poles, weights);
            return bezier.Share().AsGeom_Surface();
        }
        using var uKnots = CopyNative(definition.CopyUKnots());
        using var vKnots = CopyNative(definition.CopyVKnots());
        using var uMultiplicities = CopyNative(definition.CopyUMultiplicities());
        using var vMultiplicities = CopyNative(definition.CopyVMultiplicities());
        using var spline = values.Length == 0
            ? Handle_Geom_BSplineSurface.Create(poles, uKnots, vKnots, uMultiplicities, vMultiplicities,
                definition.UDegree, definition.VDegree, definition.UPeriodic, definition.VPeriodic)
            : Handle_Geom_BSplineSurface.Create(poles, weights, uKnots, vKnots, uMultiplicities, vMultiplicities,
                definition.UDegree, definition.VDegree, definition.UPeriodic, definition.VPeriodic);
        return spline.Share().AsGeom_Surface();
    }

    private static NCollection_Array1_double CopyNative(double[] values)
    {
        var result = new NCollection_Array1_double(1, values.Length);
        try
        {
            for (int index = 0; index < values.Length; ++index) result.SetValue(index + 1, values[index]);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static NCollection_Array1_int CopyNative(int[] values)
    {
        var result = new NCollection_Array1_int(1, values.Length);
        try
        {
            for (int index = 0; index < values.Length; ++index) result.SetValue(index + 1, values[index]);
            return result;
        }
        catch { result?.Dispose(); throw; }
    }
}
