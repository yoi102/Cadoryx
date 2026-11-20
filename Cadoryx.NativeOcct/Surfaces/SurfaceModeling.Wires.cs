using OCCT;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public static partial class SurfaceModeling
{
    private readonly record struct SurfaceTopologyState(bool Valid, int Edges, int Missing,
        int Inconsistent, double Tolerance);

    private static SurfaceTopologyState InspectSurfaceTopology(TopoDS_Shape shape)
    {
        bool valid = NativeBrep.IsValid(shape);
        using var map = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, TopAbs_ShapeEnum.TopAbs_EDGE, map);
        int missing = 0, inconsistent = 0;
        double tolerance = 0;
        for (int index = 1; index <= map.Extent(); ++index)
        {
            using var member = map.FindKey(index);
            using var edge = TopoDSFunctions.Edge(member);
            if (!BRep_Tool.Degenerated(edge))
            {
                double first = 0, last = 0;
                using var curve = BRep_Tool.Curve(edge, ref first, ref last);
                if (curve.IsNull()) ++missing;
            }
            if (!BRep_Tool.SameParameter(edge) || !BRep_Tool.SameRange(edge) || !BRepLib.CheckSameRange(edge))
                ++inconsistent;
            tolerance = Math.Max(tolerance, BRep_Tool.Tolerance(edge));
        }
        using var vertices = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_VERTEX);
        while (vertices.More())
        {
            using var member = vertices.Current();
            using var vertex = TopoDSFunctions.Vertex(member);
            tolerance = Math.Max(tolerance, BRep_Tool.Tolerance(vertex));
            vertices.Next();
        }
        return new(valid, map.Extent(), missing, inconsistent, tolerance);
    }

    private static TopoDS_Shape CopySurfaceTopology(TopoDS_Shape source)
    {
        using var copier = new BRepBuilderAPI_Copy(source, false, false);
        using var builder = new BRep_Builder();
        using var edgeBuilder = new ShapeBuild_Edge();
        using var edges = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(source, TopAbs_ShapeEnum.TopAbs_EDGE, edges);
        for (int index = 1; index <= edges.Extent(); ++index)
        {
            using var item = edges.FindKey(index);
            using var from = TopoDSFunctions.Edge(item);
            using var modified = copier.ModifiedShape(item);
            using var to = TopoDSFunctions.Edge(modified);
            edgeBuilder.CopyPCurves(to, from);
            using var location = new TopLoc_Location();
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(from, location, ref first, ref last);
            if (!curve.IsNull())
            {
                using var geometry = curve.Copy();
                var copied = Handle_Geom_Curve.DownCast(geometry);
                builder.UpdateEdge(to, copied, location, BRep_Tool.Tolerance(from));
            }
        }
        return copier.Shape();
    }

    public static TopoDS_Shape CreateWire(TopoDS_Shape face,
        IReadOnlyList<TopoDS_Shape> edges, double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(edges);
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        using var data = FaceData.Create(face);
        if (edges.Count is < 1 or > 100000) throw new ArgumentException("A surface wire requires edges.", nameof(edges));
        using var copies = new NCollection_List_TopoDS_Shape();
        using var topology = new BRep_Builder();
        foreach (var input in edges)
        {
            NativeTopology.RequireShape(input);
            using var edge = TopoDSFunctions.Edge(input);
            double first = 0, last = 0;
            using var pcurve = BRep_Tool.CurveOnSurface(edge, data.Face, ref first, ref last);
            if (pcurve.IsNull()) throw new ArgumentException("An input edge has no pcurve on the supplied face.", nameof(edges));
            using var copied = CopySurfaceTopology(edge);
            using var vertices = new TopExp_Explorer(copied, TopAbs_ShapeEnum.TopAbs_VERTEX);
            while (vertices.More())
            {
                using var member = vertices.Current();
                using var vertex = TopoDSFunctions.Vertex(member);
                topology.UpdateVertex(vertex, tolerance);
                vertices.Next();
            }
            using var appended = copies.Append(copied);
        }
        using var builder = new BRepBuilderAPI_MakeWire();
        builder.Add(copies);
        if (!builder.IsDone()) throw new ArgumentException("The surface edges do not form a connected wire.");
        var result = builder.Wire();
        try
        {
            if (InspectSurfaceTopology(result).Edges != edges.Count)
                throw new ArgumentException("Some surface edges were disconnected or duplicated.");
            return result;
        }
        catch { result?.Dispose(); throw; }
    }

    public static TopoDS_Shape LiftLoop(TopoDS_Shape face, SketchCurveChain2d loop,
        double tolerance = 1e-7)
    {
        ArgumentNullException.ThrowIfNull(loop);
        var edges = new List<TopoDS_Shape>();
        try
        {
            foreach (var curve in loop.Curves)
            {
                var edge = LiftCurve(face, curve, tolerance: tolerance);
                try { edges.Add(edge); }
                catch { edge?.Dispose(); throw; }
            }
            return CreateWire(face, edges, tolerance);
        }
        finally { foreach (var edge in edges) edge?.Dispose(); }
    }
}
