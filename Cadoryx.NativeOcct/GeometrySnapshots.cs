using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct;

public readonly record struct EdgeGeometry(GeomAbs_CurveType CurveType, double FirstParameter,
    double LastParameter, ModelPoint StartPoint, ModelPoint EndPoint);

public readonly record struct FaceGeometry(GeomAbs_SurfaceType SurfaceType, double FirstUParameter,
    double LastUParameter, double FirstVParameter, double LastVParameter);

public readonly record struct EdgeEvaluation(double Parameter, ModelPoint Point, ModelPoint Tangent);
public readonly record struct EdgeDerivativeEvaluation(double Parameter, ModelPoint Point,
    ModelPoint FirstDerivative, ModelPoint SecondDerivative);
public readonly record struct FaceEvaluation(double UParameter, double VParameter, ModelPoint Point, ModelPoint Normal);
public readonly record struct FaceDerivativeEvaluation(double UParameter, double VParameter,
    ModelPoint Point, ModelPoint UDerivative, ModelPoint VDerivative, ModelPoint Normal);
public readonly record struct ModelUv(double X, double Y);
public readonly record struct EdgePcurveGeometry(double FirstParameter, double LastParameter, ModelUv StartPoint, ModelUv EndPoint);
public readonly record struct EdgePcurveEvaluation(double Parameter, ModelUv Point, ModelUv Tangent);

public sealed class GeometryInspectionException(string message) : InvalidOperationException(message)
{
}

public static class NativeGeometryInspection
{
    public static double GetEdgeLength(this TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        if (shape.ShapeType() != TopAbs_ShapeEnum.TopAbs_EDGE)
            throw new ArgumentException("Curve length requires an edge shape.", nameof(shape));
        using var edge = TopoDSFunctions.Edge(shape);
        using var concrete = Handle_BRepAdaptor_Curve.Create(edge);
        using var curve = concrete.AsAdaptor3d_Curve();
        double length = GCPnts_AbscissaPoint.Length(
            curve, curve.FirstParameter(), curve.LastParameter());
        if (!double.IsFinite(length) || length < 0)
            throw new GeometryInspectionException("OCCT returned an invalid edge length.");
        return length;
    }

    public static EdgeGeometry GetEdgeCurveSnapshot(this TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        using var curve = Handle_BRepAdaptor_Curve.Create(edge);
        double first = curve.FirstParameter(), last = curve.LastParameter();
        if (!double.IsFinite(first) || !double.IsFinite(last))
            throw new GeometryInspectionException("The edge curve does not have finite parameter bounds.");
        using var start = curve.Value(first);
        using var end = curve.Value(last);
        return new(curve.GetType(), first, last, Copy(start), Copy(end));
    }

    public static FaceGeometry GetFaceSurfaceSnapshot(this TopoDS_Shape shape, bool restrictToFace = true)
    {
        NativeTopology.RequireShape(shape);
        using var face = TopoDSFunctions.Face(shape);
        using var surface = Handle_BRepAdaptor_Surface.Create(face, restrictToFace);
        return new(surface.GetType(), surface.FirstUParameter(), surface.LastUParameter(),
            surface.FirstVParameter(), surface.LastVParameter());
    }

    public static EdgeEvaluation EvaluateEdge(this TopoDS_Shape shape, double parameter)
    {
        RequireFinite(parameter);
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        using var curve = Handle_BRepAdaptor_Curve.Create(edge);
        RequireRange(parameter, curve.FirstParameter(), curve.LastParameter());
        using var point = new gp_Pnt();
        using var derivative = new gp_Vec();
        curve.D1(parameter, point, derivative);
        if (derivative.SquareMagnitude() <= 0)
            throw new GeometryInspectionException("The edge has no defined tangent at the requested parameter.");
        using var tangent = new gp_Dir(derivative);
        return new(parameter, Copy(point), new(tangent.X(), tangent.Y(), tangent.Z()));
    }

    public static EdgeDerivativeEvaluation EvaluateEdgeDerivatives(this TopoDS_Shape shape, double parameter)
    {
        RequireFinite(parameter);
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        using var curve = Handle_BRepAdaptor_Curve.Create(edge);
        RequireRange(parameter, curve.FirstParameter(), curve.LastParameter());
        using var point = new gp_Pnt();
        using var first = new gp_Vec();
        using var second = new gp_Vec();
        curve.D2(parameter, point, first, second);
        return new(parameter, Copy(point), Copy(first), Copy(second));
    }

    public static FaceEvaluation EvaluateFace(this TopoDS_Shape shape, double uParameter, double vParameter)
    {
        var result = shape.EvaluateFaceDerivatives(uParameter, vParameter);
        return new(result.UParameter, result.VParameter, result.Point, result.Normal);
    }

    public static FaceDerivativeEvaluation EvaluateFaceDerivatives(this TopoDS_Shape shape, double uParameter, double vParameter)
    {
        RequireFinite(uParameter);
        RequireFinite(vParameter);
        NativeTopology.RequireShape(shape);
        using var face = TopoDSFunctions.Face(shape);
        using var surface = Handle_BRepAdaptor_Surface.Create(face, true);
        RequireRange(uParameter, surface.FirstUParameter(), surface.LastUParameter());
        RequireRange(vParameter, surface.FirstVParameter(), surface.LastVParameter());
        using var point = new gp_Pnt();
        using var du = new gp_Vec();
        using var dv = new gp_Vec();
        surface.D1(uParameter, vParameter, point, du, dv);
        using var normal = du.Crossed(dv);
        if (normal.SquareMagnitude() <= 0)
            throw new GeometryInspectionException("The face has no defined normal at the requested parameters.");
        normal.Normalize();
        if (shape.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) normal.Reverse();
        return new(uParameter, vParameter, Copy(point), Copy(du), Copy(dv), Copy(normal));
    }

    public static EdgePcurveGeometry GetPcurveSnapshot(this TopoDS_Shape edgeShape, TopoDS_Shape faceShape)
    {
        NativeTopology.RequireShape(edgeShape);
        NativeTopology.RequireShape(faceShape);
        using var edge = TopoDSFunctions.Edge(edgeShape);
        using var face = TopoDSFunctions.Face(faceShape);
        double first = 0, last = 0;
        using var curve = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
        if (curve.IsNull()) throw new GeometryInspectionException("The edge has no pcurve on the supplied face.");
        using var start = curve.Value(first);
        using var end = curve.Value(last);
        return new(first, last, new(start.X(), start.Y()), new(end.X(), end.Y()));
    }

    public static EdgePcurveEvaluation EvaluatePcurve(this TopoDS_Shape edgeShape, TopoDS_Shape faceShape, double parameter)
    {
        RequireFinite(parameter);
        NativeTopology.RequireShape(edgeShape);
        NativeTopology.RequireShape(faceShape);
        using var edge = TopoDSFunctions.Edge(edgeShape);
        using var face = TopoDSFunctions.Face(faceShape);
        double first = 0, last = 0;
        using var curve = BRep_Tool.CurveOnSurface(edge, face, ref first, ref last);
        if (curve.IsNull()) throw new GeometryInspectionException("The edge has no pcurve on the supplied face.");
        RequireRange(parameter, first, last);
        using var point = new gp_Pnt2d();
        using var derivative = new gp_Vec2d();
        curve.D1(parameter, point, derivative);
        if (derivative.SquareMagnitude() <= 0)
            throw new GeometryInspectionException("The pcurve has no defined tangent at the requested parameter.");
        derivative.Normalize();
        return new(parameter, new(point.X(), point.Y()), new(derivative.X(), derivative.Y()));
    }

    public static TopoDS_Shape TrimEdge(this TopoDS_Shape shape, double firstParameter, double lastParameter)
    {
        RequireFinite(firstParameter);
        RequireFinite(lastParameter);
        if (firstParameter >= lastParameter)
            throw new ArgumentException("Trimmed edge parameters must be strictly increasing.");
        NativeTopology.RequireShape(shape);
        using var edge = TopoDSFunctions.Edge(shape);
        double first = 0, last = 0;
        using var curve = BRep_Tool.Curve(edge, ref first, ref last);
        if (curve.IsNull()) throw new GeometryInspectionException("The edge has no 3D curve to trim.");
        RequireRange(firstParameter, first, last);
        RequireRange(lastParameter, first, last);
        using var trimmed = Handle_Geom_TrimmedCurve.Create(curve, firstParameter, lastParameter);
        using var trimmedCurve = trimmed.Share();
        using var builder = new BRepBuilderAPI_MakeEdge(trimmedCurve.AsGeom_Curve());
        if (!builder.IsDone()) throw new GeometryInspectionException("OCCT could not build the trimmed edge.");
        var result = builder.Edge();
        try
        {
            if (shape.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) result.Reverse();
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    private static void RequireFinite(double parameter)
    {
        if (!double.IsFinite(parameter)) throw new ArgumentOutOfRangeException(nameof(parameter), "The parameter must be finite.");
    }

    private static void RequireRange(double parameter, double first, double last)
    {
        if (parameter < first || parameter > last)
            throw new ArgumentOutOfRangeException(nameof(parameter), "The parameter is outside the native shape range.");
    }

    private static ModelPoint Copy(gp_Pnt value) => new(value.X(), value.Y(), value.Z());
    private static ModelPoint Copy(gp_Vec value) => new(value.X(), value.Y(), value.Z());
}
