using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <remarks>
/// A selection is re-matched only when exactly one entity of the updated solid passes every invariant: the same surface or curve type,
/// the same normal or axis direction, the same adjacent plane normals (edges), a radius within a factor of <see cref="RadiusRatio"/>
/// (cylinders, tori, circles), and a centre within <see cref="RelativeWindow"/> of the old one in bounding-box coordinates. Two or more
/// such candidates (a split face, a row of like holes) are ambiguous, however much closer one of them is: bounding-box coordinates shift
/// when the solid is resized, so the nearest candidate is not evidence of identity. The match must also be mutual (no other old entity
/// passes the same invariants against it, which catches a deleted face beside a like one), and the plane, cylinder, line or circle it
/// lies on must carry no more entities than the old one did (which catches an uneven split).
/// </remarks>
public sealed partial class OcctGeometryKernel : ITopologyRematcher
{
    /// <summary>The largest distance, in bounding-box coordinates, between an old entity's centre and its re-matched one.</summary>
    internal const double RelativeWindow = 0.15;
    /// <summary>The largest ratio between an old and a re-matched radius.</summary>
    internal const double RadiusRatio = 2.0;
    /// <summary>The distance, relative to the bounding-box diagonal, within which two supports are the same surface or curve.</summary>
    private const double SupportTolerance = 1e-6;

    private enum SupportKind { Plane, Axis, Line, Circle }

    /// <summary>The surface or curve an entity lies on: a plane (normal, point), a cylinder (axis, point on it, radius), a line or a circle (axis, centre, radius).</summary>
    private sealed record Support(SupportKind Kind, Vector3d Direction, Vector3d Point, double Radius = 0);

    private interface IHasSupport { Support? Support { get; } }

    private sealed record FaceSignature(
        global::OCCT.GeomAbs_SurfaceType SurfaceType,
        Vector3d Normal,
        bool HasNormal,
        bool SignedNormal,
        Vector3d RelCenter,
        Vector3d AbsCenter,
        double Radius,
        Support? Support) : IHasSupport;

    private sealed record EdgeSignature(
        global::OCCT.GeomAbs_CurveType CurveType,
        Vector3d Direction,
        bool HasDirection,
        Vector3d RelMidpoint,
        Vector3d AbsMidpoint,
        ImmutableArray<Vector3d> AdjacentFaceNormals,
        double Radius,
        Support? Support) : IHasSupport;

    private static bool SimilarRadius(double a, double b) =>
        double.IsNaN(a) == double.IsNaN(b) && (double.IsNaN(a) || a > 1e-9 && b > 1e-9 && Math.Max(a, b) / Math.Min(a, b) <= RadiusRatio);

    private static Vector3d Of(global::OCCT.gp_Pnt p) => new(p.X(), p.Y(), p.Z());
    private static Vector3d Of(global::OCCT.gp_Dir d) => new Vector3d(d.X(), d.Y(), d.Z()).Normalized();

    public Task<ExactTopologySelection?> RematchAsync(
        DocumentId documentId,
        FeatureId featureId,
        GeometryAssetRef oldSource,
        GeometryAssetRef newSource,
        ExactTopologySelection oldSelection,
        IAssetStore assets,
        CancellationToken token = default) => Run(() =>
    {
        token.ThrowIfCancellationRequested();
        if (oldSelection.Kind is not (HistoryShapeKind.Face or HistoryShapeKind.Edge)) return null;
        if (oldSource.Kind != BodyKind.Solid || newSource.Kind != BodyKind.Solid) return null;
        using var holdOld = assets.Acquire(oldSource.AssetId);
        using var holdNew = assets.Acquire(newSource.AssetId);
        using var oldShape = OcctGeometryBridge.ReadShape(oldSource, assets);
        using var newShape = OcctGeometryBridge.ReadShape(newSource, assets);
        using var oldMap = TopologySnapshot.Create(oldShape);
        using var newMap = TopologySnapshot.Create(newShape);

        if (oldSelection.FullTopologyIndex < 0 || oldSelection.FullTopologyIndex >= oldMap.Topology.Count) return null;
        var expectedKind = oldSelection.Kind == HistoryShapeKind.Face
            ? global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE
            : global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
        if (oldMap.Topology[oldSelection.FullTopologyIndex].Kind != expectedKind) return null;

        var oldBounds = oldSource.Bounds;
        var newBounds = newSource.Bounds;
        double tolerance = SupportTolerance * Math.Max(1.0, Math.Max((oldBounds.Max - oldBounds.Min).Length, (newBounds.Max - newBounds.Min).Length));

        if (oldSelection.Kind == HistoryShapeKind.Face)
        {
            var olds = DescribeFaces(oldMap, oldBounds, token);
            var news = DescribeFaces(newMap, newBounds, token);
            if (!olds.TryGetValue(oldSelection.FullTopologyIndex, out var target)) return null;
            if (Unique(news, c => FaceMatches(target, c)) is not { } index) return null;
            // Mutual: the re-matched face must not equally well descend from another old face (a deleted face beside a like one).
            if (Unique(olds, o => FaceMatches(o, news[index])) != oldSelection.FullTopologyIndex) return null;
            // A face whose surface now carries more faces than before was split, however unevenly.
            if (Siblings(news, news[index].Support, tolerance) > Siblings(olds, target.Support, tolerance)) return null;
            return new ExactTopologySelection(
                documentId, featureId, newSource.Revision, newSource.AssetId,
                newMap.Fingerprint, index, HistoryShapeKind.Face, HistoryAdapterVersion);
        }
        else
        {
            var olds = DescribeEdges(oldShape, oldMap, oldBounds, token);
            var news = DescribeEdges(newShape, newMap, newBounds, token);
            if (!olds.TryGetValue(oldSelection.FullTopologyIndex, out var target)) return null;
            if (Unique(news, c => EdgeMatches(target, c)) is not { } index) return null;
            if (Unique(olds, o => EdgeMatches(o, news[index])) != oldSelection.FullTopologyIndex) return null;
            if (Siblings(news, news[index].Support, tolerance) > Siblings(olds, target.Support, tolerance)) return null;
            return new ExactTopologySelection(
                documentId, featureId, newSource.Revision, newSource.AssetId,
                newMap.Fingerprint, index, HistoryShapeKind.Edge, HistoryAdapterVersion);
        }
    }, token);

    /// <summary>The one entity <paramref name="matches"/> accepts; null when none or several do.</summary>
    private static int? Unique<T>(Dictionary<int, T> entities, Func<T, bool> matches)
    {
        int? found = null;
        foreach (var (index, entity) in entities)
        {
            if (!matches(entity)) continue;
            if (found is not null) return null;
            found = index;
        }
        return found;
    }

    private static int Siblings<T>(Dictionary<int, T> entities, Support? support, double tolerance) where T : IHasSupport =>
        support is null ? 0 : entities.Values.Count(e => e.Support is { } other && SameSupport(support, other, tolerance));

    private static bool FaceMatches(FaceSignature old, FaceSignature cand)
    {
        if (cand.SurfaceType != old.SurfaceType) return false;
        if (old.HasNormal)
        {
            if (!cand.HasNormal) return false;
            double dot = cand.Normal.Dot(old.Normal);
            if ((old.SignedNormal ? dot : Math.Abs(dot)) < 0.999) return false;
        }
        return SimilarRadius(cand.Radius, old.Radius) && (cand.RelCenter - old.RelCenter).Length <= RelativeWindow;
    }

    private static bool EdgeMatches(EdgeSignature old, EdgeSignature cand)
    {
        if (cand.CurveType != old.CurveType) return false;
        if (old.HasDirection)
        {
            if (!cand.HasDirection) return false;
            if (Math.Abs(cand.Direction.Dot(old.Direction)) < 0.999) return false;
        }
        return MatchAdjacentNormals(old.AdjacentFaceNormals, cand.AdjacentFaceNormals) &&
            SimilarRadius(cand.Radius, old.Radius) && (cand.RelMidpoint - old.RelMidpoint).Length <= RelativeWindow;
    }

    private static Dictionary<int, FaceSignature> DescribeFaces(TopologySnapshot map, Bounds3d bounds, CancellationToken token)
    {
        var faces = new Dictionary<int, FaceSignature>();
        for (int i = 0; i < map.Topology.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (map.Topology[i].Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE) continue;
            using var face = map.CopySubshape(map.Select(i));
            if (DescribeFace(face, bounds) is { } signature) faces[i] = signature;
        }
        return faces;
    }

    private static Dictionary<int, EdgeSignature> DescribeEdges(Shape shape, TopologySnapshot map, Bounds3d bounds, CancellationToken token)
    {
        var adjacent = BuildEdgeAdjacentFaceNormals(shape, map, token);
        var edges = new Dictionary<int, EdgeSignature>();
        for (int i = 0; i < map.Topology.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (map.Topology[i].Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE) continue;
            using var edge = map.CopySubshape(map.Select(i));
            if (DescribeEdge(edge, bounds, adjacent.GetValueOrDefault(i)) is { } signature) edges[i] = signature;
        }
        return edges;
    }

    /// <summary>Whether two supports are the same plane, cylinder, line or circle.</summary>
    private static bool SameSupport(Support a, Support b, double tolerance)
    {
        if (a.Kind != b.Kind || Math.Abs(a.Direction.Dot(b.Direction)) < 1 - 1e-9) return false;
        var offset = b.Point - a.Point;
        return a.Kind switch
        {
            SupportKind.Plane => Math.Abs(offset.Dot(a.Direction)) <= tolerance,
            SupportKind.Axis => (offset - a.Direction * offset.Dot(a.Direction)).Length <= tolerance && Math.Abs(a.Radius - b.Radius) <= tolerance,
            SupportKind.Line => (offset - a.Direction * offset.Dot(a.Direction)).Length <= tolerance,
            _ => offset.Length <= tolerance && Math.Abs(a.Radius - b.Radius) <= tolerance
        };
    }

    private static Vector3d RelativePosition(Vector3d p, Bounds3d bb)
    {
        var size = bb.Max - bb.Min;
        double rx = size.X > 1e-6 ? (p.X - bb.Min.X) / size.X : 0.5;
        double ry = size.Y > 1e-6 ? (p.Y - bb.Min.Y) / size.Y : 0.5;
        double rz = size.Z > 1e-6 ? (p.Z - bb.Min.Z) / size.Z : 0.5;
        return new(rx, ry, rz);
    }

    private static FaceSignature? DescribeFace(Shape face, Bounds3d bounds)
    {
        try
        {
            var surf = face.GetFaceSurfaceSnapshot();
            double u = Mid(surf.FirstUParameter, surf.LastUParameter);
            double v = Mid(surf.FirstVParameter, surf.LastVParameter);
            var eval = face.EvaluateFace(u, v);
            var center = new Vector3d(eval.Point.X, eval.Point.Y, eval.Point.Z);
            Vector3d normal = Vector3d.Zero;
            bool hasNormal = false, signed = false;
            double radius = double.NaN;
            Support? support = null;
            if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {
                var n = new Vector3d(eval.Normal.X, eval.Normal.Y, eval.Normal.Z);
                if (n.Length > 1e-9) { normal = n.Normalized(); hasNormal = true; signed = true; support = new(SupportKind.Plane, normal, center); }
            }
            else if (surf.SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus)
            {
                using var f = global::OCCT.TopoDSFunctions.Face(face);
                using var adaptor = global::OCCT.Handle_BRepAdaptor_Surface.Create(f, true);
                if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
                {
                    using var cyl = adaptor.Cylinder(); using var ax = cyl.Axis(); using var dir = ax.Direction(); using var at = ax.Location();
                    normal = Of(dir); hasNormal = true;
                    radius = cyl.Radius();
                    support = new(SupportKind.Axis, normal, Of(at), radius);
                }
                else if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
                {
                    using var cone = adaptor.Cone(); using var ax = cone.Axis(); using var dir = ax.Direction();
                    normal = Of(dir); hasNormal = true;
                }
                else
                {
                    using var torus = adaptor.Torus(); using var ax = torus.Axis(); using var dir = ax.Direction();
                    normal = Of(dir); hasNormal = true;
                    radius = torus.MajorRadius();
                }
            }
            return new FaceSignature(surf.SurfaceType, normal, hasNormal, signed, RelativePosition(center, bounds), center, radius, support);
        }
        catch { return null; }
    }

    private static EdgeSignature? DescribeEdge(Shape edgeShape, Bounds3d bounds, ImmutableArray<Vector3d> adjacentNormals)
    {
        try
        {
            using var edge = global::OCCT.TopoDSFunctions.Edge(edgeShape);
            if (global::OCCT.BRep_Tool.Degenerated(edge)) return null;
            using var curve = global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
            double first = curve.FirstParameter(), last = curve.LastParameter();
            if (!double.IsFinite(first) || !double.IsFinite(last) || last <= first) return null;
            using var p0 = curve.Value(first);
            using var pm = curve.Value(0.5 * (first + last));
            using var p1 = curve.Value(last);
            var start = Of(p0);
            var mid = Of(pm);
            var end = Of(p1);
            var kind = curve.GetType();
            Vector3d dir = Vector3d.Zero; bool hasDir = false; double radius = double.NaN;
            Support? support = null;
            if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_Line)
            {
                var dv = end - start;
                if (dv.Length > 1e-9) { dir = dv.Normalized(); hasDir = true; support = new(SupportKind.Line, dir, start); }
            }
            else if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_Circle)
            {
                using var c = curve.Circle(); using var ax = c.Axis(); using var d = ax.Direction(); using var at = c.Location();
                dir = Of(d); hasDir = true;
                radius = c.Radius();
                support = new(SupportKind.Circle, dir, Of(at), radius);
            }
            return new EdgeSignature(kind, dir, hasDir, RelativePosition(mid, bounds), mid,
                adjacentNormals.IsDefault ? [] : adjacentNormals, radius, support);
        }
        catch { return null; }
    }
    private static Dictionary<int, ImmutableArray<Vector3d>> BuildEdgeAdjacentFaceNormals(Shape shape, TopologySnapshot map, CancellationToken token)
    {
        var builders = new Dictionary<int, List<Vector3d>>();
        using var members = new global::OCCT.NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        global::OCCT.TopExp.MapShapes(shape, members);
        for (int i = 0; i < map.Topology.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            if (map.Topology[i].Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE) continue;
            using var face = map.CopySubshape(map.Select(i));
            Vector3d? normal = null;
            try
            {
                var surf = face.GetFaceSurfaceSnapshot();
                if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
                {
                    var ev = face.EvaluateFace(Mid(surf.FirstUParameter, surf.LastUParameter), Mid(surf.FirstVParameter, surf.LastVParameter));
                    var n = new Vector3d(ev.Normal.X, ev.Normal.Y, ev.Normal.Z);
                    if (n.Length > 1e-9) normal = n.Normalized();
                }
            }
            catch { }
            if (normal is not { } faceNormal) continue;
            using var explorer = new global::OCCT.TopExp_Explorer(face, global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE, global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
            for (; explorer.More(); explorer.Next())
            {
                using var edge = explorer.Current();
                int idx = members.FindIndex(edge) - 1;
                if (idx < 0 || idx >= map.Topology.Count) continue;
                if (!builders.TryGetValue(idx, out var list)) builders[idx] = list = [];
                if (list.All(existing => existing.Dot(faceNormal) < 0.9999)) list.Add(faceNormal);
            }
        }
        return builders.ToDictionary(kv => kv.Key, kv => kv.Value.ToImmutableArray());
    }

    private static bool MatchAdjacentNormals(ImmutableArray<Vector3d> target, ImmutableArray<Vector3d> candidate)
    {
        if (target.IsDefaultOrEmpty) return true;
        if (candidate.IsDefault || candidate.Length < target.Length) return false;
        if (target.Length == 1) return candidate.Any(c => c.Dot(target[0]) >= 0.999);
        if (target.Length == 2 && candidate.Length == 2)
        {
            return (candidate[0].Dot(target[0]) >= 0.999 && candidate[1].Dot(target[1]) >= 0.999)
                || (candidate[0].Dot(target[1]) >= 0.999 && candidate[1].Dot(target[0]) >= 0.999);
        }
        foreach (var t in target)
            if (!candidate.Any(c => c.Dot(t) >= 0.999)) return false;
        return true;
    }
}
