using OCCT;

namespace Cadoryx.NativeOcct.Topology;

/// <summary>Owns an independent boundary wire and copied provenance within its source snapshot.</summary>
public sealed class FreeTopologyBoundary : IDisposable
{
    internal FreeTopologyBoundary(TopoDS_Shape wire, bool closed, double length, double? area,
        double? gap, IReadOnlyList<TopologySelection> edges)
        => (Wire, IsClosed, Length, PlanarArea, EndpointGap, SourceEdges) = (wire, closed, length, area, gap, edges);

    public TopoDS_Shape Wire { get; }
    public bool IsClosed { get; }
    public double Length { get; }
    public double? PlanarArea { get; }
    public double? EndpointGap { get; }
    public IReadOnlyList<TopologySelection> SourceEdges { get; }
    public void Dispose() => Wire.Dispose();
}

public sealed partial class TopologySnapshot
{
    public IReadOnlyList<FreeTopologyBoundary> ExtractFreeBoundaries()
    {
        ThrowIfDisposed();
        var wires = FindBoundaries();
        var result = new List<FreeTopologyBoundary>();
        try
        {
            foreach (var wire in wires)
            {
                var selected = new List<TopologySelection>();
                using (var edges = new TopExp_Explorer(wire, TopAbs_ShapeEnum.TopAbs_EDGE))
                {
                    while (edges.More())
                    {
                        using var edge = edges.Current();
                        int index = members.FindIndex(edge) - 1;
                        if (index >= 0) selected.Add(Select(index));
                        edges.Next();
                    }
                }
                bool closed = BRep_Tool.IsClosed(wire);
                using var length = new GProp_GProps();
                BRepGProp.LinearProperties(wire, length);
                using var first = new TopoDS_Vertex();
                using var last = new TopoDS_Vertex();
                TopExp.Vertices(wire, first, last);
                double? gap = null;
                if (!first.IsNull() && !last.IsNull())
                {
                    using var start = BRep_Tool.Pnt(first);
                    using var end = BRep_Tool.Pnt(last);
                    double measured = start.Distance(end);
                    if (measured >= 0) gap = measured;
                }
                double? area = null;
                if (closed)
                {
                    // MakeFace can attach pcurves. Measure an independent copy.
                    using var copy = NativeShapeCopy.DeepCopy(wire);
                    using var planarWire = TopoDSFunctions.Wire(copy);
                    using var planar = new BRepBuilderAPI_MakeFace(planarWire, true);
                    if (planar.IsDone())
                    {
                        using var face = planar.Face();
                        if (NativeBrep.IsValid(face))
                        {
                            using var properties = new GProp_GProps();
                            BRepGProp.SurfaceProperties(face, properties);
                            double measured = Math.Abs(properties.Mass());
                            if (double.IsFinite(measured)) area = measured;
                        }
                    }
                }
                var independent = NativeShapeCopy.DeepCopy(wire);
                try { result.Add(new(independent, closed, length.Mass(), area, gap, selected.AsReadOnly())); }
                catch { independent?.Dispose(); throw; }
            }
            return result.AsReadOnly();
        }
        catch { foreach (var boundary in result) boundary?.Dispose(); throw; }
        finally { foreach (var wire in wires) wire?.Dispose(); }
    }

    private List<TopoDS_Wire> FindBoundaries()
    {
        var result = new List<TopoDS_Wire>();
        try
        {
            using var shell = new TopoDS_Shell();
            using var builder = new BRep_Builder();
            builder.MakeShell(shell);
            bool hasFaces = false;
            using (var faces = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_FACE))
            {
                while (faces.More())
                {
                    using var face = faces.Current();
                    builder.Add(shell, face);
                    hasFaces = true;
                    faces.Next();
                }
            }
            if (hasFaces)
            {
                using var free = new ShapeAnalysis_FreeBounds(shell, false, true, false);
                using var closed = free.GetClosedWires();
                using var open = free.GetOpenWires();
                AppendWires(closed, result);
                AppendWires(open, result);
            }
            using var wires = new TopExp_Explorer(shape, TopAbs_ShapeEnum.TopAbs_WIRE, TopAbs_ShapeEnum.TopAbs_FACE);
            while (wires.More())
            {
                using var wire = wires.Current();
                AddOwnedWire(result, TopoDSFunctions.Wire(wire));
                wires.Next();
            }
            return result;
        }
        catch { foreach (var wire in result) wire?.Dispose(); throw; }
    }

    private static void AppendWires(TopoDS_Shape group, List<TopoDS_Wire> result)
    {
        using var wires = new TopExp_Explorer(group, TopAbs_ShapeEnum.TopAbs_WIRE);
        while (wires.More())
        {
            using var wire = wires.Current();
            AddOwnedWire(result, TopoDSFunctions.Wire(wire));
            wires.Next();
        }
    }

    private static void AddOwnedWire(List<TopoDS_Wire> wires, TopoDS_Wire wire)
    {
        try { wires.Add(wire); }
        catch { wire?.Dispose(); throw; }
    }
}
