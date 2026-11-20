using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    public static IReadOnlyList<SurfaceCurveIntersection> IntersectCurve(TopoDS_Shape face,
        TopoDS_Shape edge, double tolerance = 1e-7)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var data = FaceData.Create(face);
        NativeTopology.RequireShape(edge);
        using var nativeEdge = TopoDSFunctions.Edge(edge);
        double first = 0, last = 0;
        using var curve = BRep_Tool.Curve(nativeEdge, ref first, ref last);
        if (curve.IsNull()) throw new ArgumentException("Curve/surface intersection requires a 3D curve.", nameof(edge));
        using var boundedCurve = Handle_Geom_TrimmedCurve.Create(curve, first, last, true, false);
        using var bounded = boundedCurve.Share();
        using var worldSurface = BRep_Tool.Surface(data.Face);
        var bounds = data.Bounds;
        using var trimmedSurface = Handle_Geom_RectangularTrimmedSurface.Create(worldSurface,
            bounds.FirstU, bounds.LastU, bounds.FirstV, bounds.LastV);
        using var surface = trimmedSurface.Share();
        using var intersector = new GeomAPI_IntCS(bounded.AsGeom_Curve(), surface.AsGeom_Surface());
        if (!intersector.IsDone()) throw new ArgumentException("Curve/surface intersection failed.");
        var values = new List<SurfaceCurveIntersection>();
        for (int index = 1; index <= intersector.NbPoints(); ++index)
        {
            double u = 0, v = 0, parameter = 0;
            intersector.Parameters(index, ref u, ref v, ref parameter);
            var uv = new SketchPoint2d(u, v);
            var state = data.State(uv, tolerance);
            if (state is not (SurfaceDomainState.Inside or SurfaceDomainState.Boundary)) continue;
            if (parameter < first - tolerance || parameter > last + tolerance) continue;
            using var point = intersector.Point(index);
            var value = new ModelPoint(point.X(), point.Y(), point.Z());
            values.Add(new(SurfaceIntersectionKind.Point, new(parameter, parameter), value, value, uv, uv, state));
        }
        using var common = new BRepAlgoAPI_Common();
        using var arguments = new NCollection_List_TopoDS_Shape();
        using var tools = new NCollection_List_TopoDS_Shape();
        using var appendedEdge = arguments.Append(nativeEdge);
        using var appendedFace = tools.Append(data.Face);
        common.SetArguments(arguments);
        common.SetTools(tools);
        common.SetNonDestructive(true);
        common.SetFuzzyValue(tolerance);
        common.Build();
        if (!common.IsDone() || common.HasErrors())
            throw new ArgumentException("Coincident interval clipping failed.");
        using var transform = data.Location.Transformation();
        using var inverse = transform.Inverted();

        SketchPoint2d UvAt(gp_Pnt world)
        {
            using var local = world.Transformed(inverse);
            using var projection = new GeomAPI_ProjectPointOnSurf(local, data.Surface,
                bounds.FirstU, bounds.LastU, bounds.FirstV, bounds.LastV, tolerance);
            if (projection.NbPoints() <= 0)
                throw new ArgumentException("An intersection witness could not be mapped to UV.");
            double u = 0, v = 0;
            projection.LowerDistanceParameters(ref u, ref v);
            return new(u, v);
        }

        using var overlaps = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var result = common.Shape();
        TopExp.MapShapes(result, TopAbs_ShapeEnum.TopAbs_EDGE, overlaps);
        for (int index = 1; index <= overlaps.Extent(); ++index)
        {
            using var item = overlaps.FindKey(index);
            using var overlap = TopoDSFunctions.Edge(item);
            double start = 0, end = 0;
            using var segment = BRep_Tool.Curve(overlap, ref start, ref end);
            if (segment.IsNull() || start >= end) continue;
            using var a = segment.Value(start);
            using var b = segment.Value(end);
            using var midpoint = segment.Value((start + end) / 2);
            var uv0 = UvAt(a);
            var uv1 = UvAt(b);
            var mid = UvAt(midpoint);
            values.Add(new(SurfaceIntersectionKind.CoincidentInterval, new(start, end),
                new(a.X(), a.Y(), a.Z()), new(b.X(), b.Y(), b.Z()), uv0, uv1, data.State(mid, tolerance)));
        }
        return Array.AsReadOnly(values.OrderBy(value => value.CurveParameters.First).ToArray());
    }
}
