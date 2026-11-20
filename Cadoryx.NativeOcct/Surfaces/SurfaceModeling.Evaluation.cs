using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static SurfaceEvaluationPoint Evaluate(TopoDS_Shape face, SketchPoint2d uv,
        bool normalized = false, double tolerance = 1e-7)
        => EvaluateMany(face, [uv], normalized, tolerance)[0];

    public static IReadOnlyList<SurfaceEvaluationPoint> EvaluateMany(TopoDS_Shape face,
        IReadOnlyList<SketchPoint2d> points, bool normalized = false, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count > 1000000) throw new ArgumentOutOfRangeException(nameof(points));
        var values = points.ToArray();
        foreach (var point in values) point.Validate(nameof(points));
        using var data = FaceData.Create(face);
        var bounds = data.Bounds;
        if (normalized)
        {
            for (int index = 0; index < values.Length; ++index)
            {
                var point = values[index];
                if (point.X < 0 || point.X > 1 || point.Y < 0 || point.Y > 1)
                    throw new ArgumentOutOfRangeException(nameof(points), "Normalized UV values must be in [0,1].");
                values[index] = new(bounds.FirstU + point.X * (bounds.LastU - bounds.FirstU),
                    bounds.FirstV + point.Y * (bounds.LastV - bounds.FirstV));
            }
        }
        using var transform = data.Location.Transformation();
        bool reversed = data.Face.Orientation() == TopAbs_Orientation.TopAbs_REVERSED;
        var output = new SurfaceEvaluationPoint[values.Length];
        for (int index = 0; index < values.Length; ++index)
        {
            var uv = values[index];
            if (uv.X < bounds.FirstU - tolerance || uv.X > bounds.LastU + tolerance ||
                uv.Y < bounds.FirstV - tolerance || uv.Y > bounds.LastV + tolerance)
                throw new ArgumentOutOfRangeException(nameof(points), "UV evaluation is outside the bounded domain.");
            using var properties = new GeomLProp_SLProps(data.Surface, uv.X, uv.Y, 2, tolerance);
            using var localPoint = properties.Value();
            using var localU = properties.D1U();
            using var localV = properties.D1V();
            using var point = localPoint.Transformed(transform);
            using var du = localU.Transformed(transform);
            using var dv = localV.Transformed(transform);
            using var cross = localU.Crossed(localV);
            bool singular = cross.SquareMagnitude() <= tolerance * tolerance;
            ModelPoint? normal = null;
            if (properties.IsNormalDefined())
            {
                using var localNormal = properties.Normal();
                using var worldNormal = localNormal.Transformed(transform);
                if (reversed) worldNormal.Reverse();
                normal = new(worldNormal.X(), worldNormal.Y(), worldNormal.Z());
            }
            double? minimum = null, maximum = null, mean = null, gaussian = null;
            if (properties.IsCurvatureDefined())
            {
                double scale = Math.Abs(transform.ScaleFactor());
                double min = properties.MinCurvature() / scale;
                double max = properties.MaxCurvature() / scale;
                if (reversed) (min, max) = (-max, -min);
                minimum = min;
                maximum = max;
                mean = (min + max) / 2;
                gaussian = min * max;
            }
            output[index] = new(uv, new(point.X(), point.Y(), point.Z()),
                new(du.X(), du.Y(), du.Z()), new(dv.X(), dv.Y(), dv.Z()), normal,
                singular, data.State(uv, tolerance), minimum, maximum, mean, gaussian);
        }
        return Array.AsReadOnly(output);
    }

    public static SurfaceGrid SampleGrid(TopoDS_Shape face, int uCount, int vCount, double tolerance = 1e-7)
    {
        if (uCount < 2 || vCount < 2 || (long)uCount * vCount > 1000000)
            throw new ArgumentOutOfRangeException(nameof(uCount), "A grid needs at least 2x2 and at most one million samples.");
        var points = new SketchPoint2d[uCount * vCount];
        for (int v = 0; v < vCount; ++v)
            for (int u = 0; u < uCount; ++u)
                points[v * uCount + u] = new((double)u / (uCount - 1), (double)v / (vCount - 1));
        return new(uCount, vCount, EvaluateMany(face, points, true, tolerance));
    }

    public static IReadOnlyList<SurfaceCurveSample> SampleCurve(TopoDS_Shape face,
        TopoDS_Shape edge, int count, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (count is < 2 or > 1000000) throw new ArgumentOutOfRangeException(nameof(count));
        using var data = FaceData.Create(face);
        NativeTopology.RequireShape(edge);
        using var nativeEdge = TopoDSFunctions.Edge(edge);
        if (!BRep_Tool.SameParameter(nativeEdge) || !BRep_Tool.SameRange(nativeEdge))
            throw new ArgumentException("Arc-length UV sampling requires SameParameter and SameRange topology.", nameof(edge));
        double first = 0, last = 0;
        using var pcurve = BRep_Tool.CurveOnSurface(nativeEdge, data.Face, ref first, ref last);
        if (pcurve.IsNull()) throw new ArgumentException("The edge has no pcurve on the supplied face.", nameof(edge));
        using var adaptor = Handle_BRepAdaptor_Curve.Create(nativeEdge);
        using var curve = adaptor.AsAdaptor3d_Curve();
        using var sampler = new GCPnts_UniformAbscissa(curve, count, first, last, tolerance);
        if (!sampler.IsDone() || sampler.NbPoints() != count)
            throw new InvalidOperationException("3D arc-length sampling failed.");
        bool reversed = nativeEdge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED;
        var output = new SurfaceCurveSample[count];
        for (int index = 1; index <= count; ++index)
        {
            double parameter = sampler.Parameter(reversed ? count + 1 - index : index);
            using var point = new gp_Pnt();
            using var tangent = new gp_Vec();
            adaptor.D1(parameter, point, tangent);
            if (tangent.Magnitude() <= tolerance)
                throw new InvalidOperationException("The curve tangent is singular at a sample.");
            tangent.Normalize();
            if (reversed) tangent.Reverse();
            using var uv = pcurve.Value(parameter);
            output[index - 1] = new(parameter, new(uv.X(), uv.Y()),
                new(point.X(), point.Y(), point.Z()), new(tangent.X(), tangent.Y(), tangent.Z()));
        }
        return Array.AsReadOnly(output);
    }
}
