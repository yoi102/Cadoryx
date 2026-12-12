using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : ITopologyRematcher
{
    private sealed record FaceSignature(
        global::OCCT.GeomAbs_SurfaceType SurfaceType,
        Vector3d Normal,
        bool HasNormal,
        bool SignedNormal,
        Vector3d RelCenter,
        Vector3d AbsCenter);

    private sealed record EdgeSignature(
        global::OCCT.GeomAbs_CurveType CurveType,
        Vector3d Direction,
        bool HasDirection,
        Vector3d RelMidpoint,
        Vector3d AbsMidpoint,
        ImmutableArray<Vector3d> AdjacentFaceNormals);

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
        double diag = Math.Max(1.0, (newBounds.Max - newBounds.Min).Length);

        if (oldSelection.Kind == HistoryShapeKind.Face)
        {
            using var oldSub = oldMap.CopySubshape(oldMap.Select(oldSelection.FullTopologyIndex));
            if (DescribeFace(oldSub, oldBounds) is not { } target) return null;
            var candidates = new List<(int Index, double Score, double RelDist)>();
            for (int i = 0; i < newMap.Topology.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (newMap.Topology[i].Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE) continue;
                using var candSub = newMap.CopySubshape(newMap.Select(i));
                if (DescribeFace(candSub, newBounds) is not { } cand) continue;
                if (cand.SurfaceType != target.SurfaceType) continue;
                if (target.HasNormal)
                {
                    if (!cand.HasNormal) continue;
                    double dot = cand.Normal.Dot(target.Normal);
                    double aligned = target.SignedNormal ? dot : Math.Abs(dot);
                    if (aligned < 0.999) continue;
                }
                double relDist = (cand.RelCenter - target.RelCenter).Length;
                if (relDist > 0.15) continue;
                double absDist = (cand.AbsCenter - target.AbsCenter).Length;
                double score = relDist + 0.001 * Math.Min(1.0, absDist / diag);
                candidates.Add((i, score, relDist));
            }
            if (candidates.Count == 0) return null;
            candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
            if (candidates.Count > 1 && candidates[1].Score - candidates[0].Score <= 1e-4) return null;
            return new ExactTopologySelection(
                documentId, featureId, newSource.Revision, newSource.AssetId,
                newMap.Fingerprint, candidates[0].Index, HistoryShapeKind.Face, HistoryAdapterVersion);
        }
        else
        {
            var oldEdgeFaces = BuildEdgeAdjacentFaceNormals(oldShape, oldMap, token);
            using var oldSub = oldMap.CopySubshape(oldMap.Select(oldSelection.FullTopologyIndex));
            if (DescribeEdge(oldSub, oldBounds, oldEdgeFaces.GetValueOrDefault(oldSelection.FullTopologyIndex)) is not { } target) return null;
            var newEdgeFaces = BuildEdgeAdjacentFaceNormals(newShape, newMap, token);
            var candidates = new List<(int Index, double Score)>();
            for (int i = 0; i < newMap.Topology.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (newMap.Topology[i].Kind != global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE) continue;
                using var candSub = newMap.CopySubshape(newMap.Select(i));
                if (DescribeEdge(candSub, newBounds, newEdgeFaces.GetValueOrDefault(i)) is not { } cand) continue;
                if (cand.CurveType != target.CurveType) continue;
                if (target.HasDirection)
                {
                    if (!cand.HasDirection) continue;
                    if (Math.Abs(cand.Direction.Dot(target.Direction)) < 0.999) continue;
                }
                if (!MatchAdjacentNormals(target.AdjacentFaceNormals, cand.AdjacentFaceNormals)) continue;
                double relDist = (cand.RelMidpoint - target.RelMidpoint).Length;
                if (relDist > 0.15) continue;
                double absDist = (cand.AbsMidpoint - target.AbsMidpoint).Length;
                double score = relDist + 0.001 * Math.Min(1.0, absDist / diag);
                candidates.Add((i, score));
            }
            if (candidates.Count == 0) return null;
            candidates.Sort((a, b) => a.Score.CompareTo(b.Score));
            if (candidates.Count > 1 && candidates[1].Score - candidates[0].Score <= 1e-4) return null;
            return new ExactTopologySelection(
                documentId, featureId, newSource.Revision, newSource.AssetId,
                newMap.Fingerprint, candidates[0].Index, HistoryShapeKind.Edge, HistoryAdapterVersion);
        }
    }, token);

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
            if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {
                var n = new Vector3d(eval.Normal.X, eval.Normal.Y, eval.Normal.Z);
                if (n.Length > 1e-9) { normal = n.Normalized(); hasNormal = true; signed = true; }
            }
            else if (surf.SurfaceType is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus)
            {
                using var f = global::OCCT.TopoDSFunctions.Face(face);
                using var adaptor = global::OCCT.Handle_BRepAdaptor_Surface.Create(f, true);
                if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder)
                {
                    using var cyl = adaptor.Cylinder(); using var ax = cyl.Axis(); using var dir = ax.Direction();
                    normal = new Vector3d(dir.X(), dir.Y(), dir.Z()).Normalized(); hasNormal = true;
                }
                else if (surf.SurfaceType == global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
                {
                    using var cone = adaptor.Cone(); using var ax = cone.Axis(); using var dir = ax.Direction();
                    normal = new Vector3d(dir.X(), dir.Y(), dir.Z()).Normalized(); hasNormal = true;
                }
                else
                {
                    using var torus = adaptor.Torus(); using var ax = torus.Axis(); using var dir = ax.Direction();
                    normal = new Vector3d(dir.X(), dir.Y(), dir.Z()).Normalized(); hasNormal = true;
                }
            }
            return new FaceSignature(surf.SurfaceType, normal, hasNormal, signed, RelativePosition(center, bounds), center);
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
            var start = new Vector3d(p0.X(), p0.Y(), p0.Z());
            var mid = new Vector3d(pm.X(), pm.Y(), pm.Z());
            var end = new Vector3d(p1.X(), p1.Y(), p1.Z());
            var kind = curve.GetType();
            Vector3d dir = Vector3d.Zero; bool hasDir = false;
            if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_Line)
            {
                var dv = end - start;
                if (dv.Length > 1e-9) { dir = dv.Normalized(); hasDir = true; }
            }
            else if (kind == global::OCCT.GeomAbs_CurveType.GeomAbs_Circle)
            {
                using var c = curve.Circle(); using var ax = c.Axis(); using var d = ax.Direction();
                dir = new Vector3d(d.X(), d.Y(), d.Z()).Normalized(); hasDir = true;
            }
            return new EdgeSignature(kind, dir, hasDir, RelativePosition(mid, bounds), mid,
                adjacentNormals.IsDefault ? [] : adjacentNormals);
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
