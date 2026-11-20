using OCCT;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Sketches;


internal static class NativeSketchTopology
{
    internal static TopoDS_Shape BuildWire(IReadOnlyList<SketchCurve2d> curves, SketchPlane plane, double tolerance)
    {
        // Build every authored edge before making private topology and increasing its vertex tolerance.
        var edges = new List<TopoDS_Shape>();
        try
        {
            foreach (var curve in curves)
            {
                var edge = curve.ToEdge(plane);
                try { edges.Add(edge); }
                catch { edge?.Dispose(); throw; }
            }
            return BuildWire(edges, tolerance);
        }
        finally { foreach (var edge in edges) edge?.Dispose(); }
    }

    internal static TopoDS_Shape BuildWire(IReadOnlyList<TopoDS_Shape> edges, double tolerance)
    {
        using var builder = new BRepBuilderAPI_MakeWire();
        using var topology = new BRep_Builder();
        foreach (var input in edges)
        {
            using var copy = new BRepBuilderAPI_Copy(input, false, false);
            using var copied = copy.Shape();
            using var edge = TopoDSFunctions.Edge(copied);
            using var vertices = new TopExp_Explorer(edge, TopAbs_ShapeEnum.TopAbs_VERTEX);
            while (vertices.More())
            {
                using var member = vertices.Current();
                using var vertex = TopoDSFunctions.Vertex(member);
                topology.UpdateVertex(vertex, tolerance);
                vertices.Next();
            }
            builder.Add(edge);
            if (!builder.IsDone()) throw new InvalidOperationException("The sketch edges cannot be connected within tolerance.");
        }
        return builder.Wire();
    }

    internal static TopoDS_Shape CreateFace(TopoDS_Shape outer, IReadOnlyList<TopoDS_Shape> holes)
    {
        using var outerWire = TopoDSFunctions.Wire(outer);
        using var builder = new BRepBuilderAPI_MakeFace(outerWire, false);
        foreach (var hole in holes)
        {
            using var innerWire = TopoDSFunctions.Wire(hole);
            builder.Add(innerWire);
        }
        if (!builder.IsDone()) throw new InvalidOperationException("OCCT could not build the sketch face with holes.");
        var face = builder.Face();
        try
        {
            if (!NativeBrep.IsValid(face)) throw new InvalidOperationException("The sketch face contains invalid or intersecting boundaries.");
            return face;
        }
        catch { face?.Dispose(); throw; }
    }

    internal static bool Contains(TopoDS_Shape wire, SketchPoint2d point, double tolerance)
    {
        using var local = NativeSketchCurve.Point(point);
        using var plane = SketchPlane.XY.BuildNative();
        using var typed = TopoDSFunctions.Wire(wire);
        using var builder = new BRepBuilderAPI_MakeFace(plane, typed, true);
        if (!builder.IsDone()) throw new InvalidOperationException("OCCT could not build the containment face.");
        using var face = builder.Face();
        using var world = new gp_Pnt(local.X(), local.Y(), 0);
        using var classifier = new BRepClass_FaceClassifier(face, world, tolerance);
        return classifier.State() == TopAbs_State.TopAbs_IN;
    }

    internal static TopoDS_Shape OffsetPlanarWire(TopoDS_Shape wire, double distance, double altitude, PlanarOffsetJoin join)
    {
        NativeTopology.RequireShape(wire);
        if (!double.IsFinite(distance) || !double.IsFinite(altitude) || !Enum.IsDefined(join))
            throw new ArgumentOutOfRangeException(nameof(distance), "Planar-offset distance, altitude, or join type is invalid.");
        using var typed = TopoDSFunctions.Wire(wire);
        using var builder = new BRepOffsetAPI_MakeOffset(typed, (GeomAbs_JoinType)join, false);
        builder.Perform(distance, altitude);
        if (!builder.IsDone()) throw new InvalidOperationException("OCCT planar-wire offset did not complete.");
        var result = builder.Shape();
        try
        {
            if (result.IsNull()) throw new InvalidOperationException("OCCT planar-wire offset did not complete.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }
}
