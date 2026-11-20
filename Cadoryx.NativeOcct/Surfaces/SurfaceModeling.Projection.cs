using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static TopoDS_Shape ProjectShape(TopoDS_Shape face, TopoDS_Shape edgeOrWire,
        SurfaceProjectionOptions? options = null)
    {
        options ??= new();
        using var data = FaceData.Create(face);
        NativeTopology.RequireShape(edgeOrWire);
        SketchModeling.ValidateTolerance(options.Tolerance3d, nameof(options.Tolerance3d));
        SketchModeling.ValidateTolerance(options.Tolerance2d, nameof(options.Tolerance2d));
        if (edgeOrWire.ShapeType() is not (TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_WIRE))
            throw new ArgumentException("Normal projection requires an edge or wire.", nameof(edgeOrWire));
        if (!double.IsFinite(options.MaximumDistance) || options.MaximumDegree is < 2 or > 25 ||
            options.MaximumSegments is < 1 or > 10000 || options.Continuity is < FreeformContinuity.C0 or > FreeformContinuity.C2)
            throw new ArgumentException("Invalid normal projection controls.", nameof(options));
        using var source = CopySurfaceTopology(edgeOrWire);
        using var target = CopySurfaceTopology(data.Face);
        using var projector = new BRepOffsetAPI_NormalProjection(target);
        projector.Add(source);
        projector.SetParams(options.Tolerance3d, options.Tolerance2d, UvContinuity(options.Continuity),
            options.MaximumDegree, options.MaximumSegments);
        projector.SetMaxDistance(options.MaximumDistance);
        projector.SetLimit(options.LimitToFace);
        projector.Compute3d(true);
        projector.Build();
        if (!projector.IsDone()) throw new ArgumentException("Normal projection failed.");
        var result = projector.Projection();
        if (!result.IsNull()) return result;
        result?.Dispose();
        throw new InvalidOperationException("The surface operation returned null topology.");
    }

    public static IReadOnlyList<SurfacePointSolution> ProjectPoint(TopoDS_Shape face, ModelPoint point,
        bool limitToFace = true, double tolerance = 1e-7)
        => ProjectPoints(face, [point], limitToFace, tolerance);

    public static IReadOnlyList<SurfacePointSolution> ProjectPoints(TopoDS_Shape face,
        IReadOnlyList<ModelPoint> points, bool limitToFace = true, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count > 100000) throw new ArgumentOutOfRangeException(nameof(points));
        var inputs = points.ToArray();
        foreach (var point in inputs)
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z))
                throw new ArgumentOutOfRangeException(nameof(points), "Point coordinates must be finite.");
        using var data = FaceData.Create(face);
        using var transform = data.Location.Transformation();
        using var inverse = transform.Inverted();
        var bounds = data.Bounds;
        var values = new List<SurfacePointSolution>();
        for (int index = 0; index < inputs.Length; ++index)
        {
            var input = inputs[index];
            using var world = new gp_Pnt(input.X, input.Y, input.Z);
            using var local = world.Transformed(inverse);
            using var projector = new GeomAPI_ProjectPointOnSurf(local, data.Surface,
                bounds.FirstU, bounds.LastU, bounds.FirstV, bounds.LastV, tolerance);
            for (int solution = 1; solution <= projector.NbPoints(); ++solution)
            {
                double u = 0, v = 0;
                projector.Parameters(solution, ref u, ref v);
                var uv = new SketchPoint2d(u, v);
                var state = data.State(uv, tolerance);
                if (limitToFace && state is not (SurfaceDomainState.Inside or SurfaceDomainState.Boundary)) continue;
                using var surfacePoint = data.Surface.Value(u, v);
                using var point = surfacePoint.Transformed(transform);
                values.Add(new(index, uv, new(point.X(), point.Y(), point.Z()), point.Distance(world), state));
            }
        }
        return Array.AsReadOnly(values.OrderBy(value => value.SourceIndex).ThenBy(value => value.Distance)
            .ThenBy(value => value.Uv.X).ThenBy(value => value.Uv.Y).ToArray());
    }
}
