using OCCT;

namespace Cadoryx.NativeOcct.Topology;

public sealed partial class TopologySnapshot
{
    private void InspectWire(TopoDS_Wire wire, TopoDS_Face face, List<TopologyFinding> findings, ref double maximumGap)
    {
        int wireIndex = members.FindIndex(wire) - 1;
        var edges = new List<TopoDS_Edge>();
        try
        {
            using (var traversal = new BRepTools_WireExplorer(wire))
            {
                while (traversal.More())
                {
                    AddOwnedEdge(edges, traversal.Current());
                    traversal.Next();
                }
            }
            // Damaged chains may have edges outside the connected traversal.
            if (edges.Count != wire.NbChildren())
            {
                foreach (var edge in edges) edge?.Dispose();
                edges.Clear();
                using var children = new TopoDS_Iterator(wire);
                while (children.More())
                {
                    using var child = children.Value();
                    AddOwnedEdge(edges, TopoDSFunctions.Edge(child));
                    children.Next();
                }
            }
            using var order = new ShapeAnalysis_WireOrder(true, Options.Tolerance);
            var endpoints = new List<(ModelPoint Start, ModelPoint End)>();
            bool endpointsKnown = true;
            foreach (var edge in edges)
            {
                if (BRep_Tool.Degenerated(edge))
                    AddFinding(findings, TopologyFindingKind.DegenerateEdge, members.FindIndex(edge) - 1, wireIndex, 1, 0, Options.SmallLength);
                try
                {
                    using var curve = Handle_BRepAdaptor_Curve.Create(edge);
                    using var first = curve.Value(curve.FirstParameter());
                    using var last = curve.Value(curve.LastParameter());
                    var start = new ModelPoint(first.X(), first.Y(), first.Z());
                    var end = new ModelPoint(last.X(), last.Y(), last.Z());
                    if (edge.Orientation() == TopAbs_Orientation.TopAbs_REVERSED) (start, end) = (end, start);
                    endpoints.Add((start, end));
                    using var startXyz = new gp_XYZ(start.X, start.Y, start.Z);
                    using var endXyz = new gp_XYZ(end.X, end.Y, end.Z);
                    order.Add(startXyz, endXyz);
                }
                catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
                {
                    endpointsKnown = false;
                }
            }
            if (endpointsKnown && edges.Count > 0)
            {
                order.Perform(wire.Closed());
                if (order.IsDone())
                {
                    order.SetChains(Options.Tolerance);
                    if (order.NbChains() > 1)
                        AddFinding(findings, TopologyFindingKind.DisconnectedWire, wireIndex, -1, 1, order.NbChains(), 1);
                    for (int index = 1; index <= order.NbEdges(); ++index)
                    {
                        int ordered = order.Ordered(index);
                        if (ordered != index)
                            AddFinding(findings, TopologyFindingKind.WireOrdering,
                                members.FindIndex(edges[Math.Abs(ordered) - 1]) - 1, wireIndex,
                                ordered < 0 ? 2 : 1, index - 1, Math.Abs(ordered) - 1);
                    }
                }
                else AddFinding(findings, TopologyFindingKind.WireOrdering, wireIndex, -1, 3, 0, 0);
                int endIndex = endpoints.Count + (wire.Closed() ? 1 : 0);
                for (int index = 1; index < endIndex; ++index)
                {
                    int next = index % endpoints.Count;
                    var a = endpoints[index - 1].End;
                    var b = endpoints[next].Start;
                    using var previousPoint = new gp_Pnt(a.X, a.Y, a.Z);
                    using var nextPoint = new gp_Pnt(b.X, b.Y, b.Z);
                    double gap = previousPoint.Distance(nextPoint);
                    maximumGap = Math.Max(maximumGap, gap);
                    if (gap > Options.Tolerance)
                        AddFinding(findings, TopologyFindingKind.EndpointGap, members.FindIndex(edges[index - 1]) - 1,
                            members.FindIndex(edges[next]) - 1, 1, gap, Options.Tolerance);
                }
            }
            else AddFinding(findings, TopologyFindingKind.EndpointGap, wireIndex, -1, 3, 0, Options.Tolerance);

            using var analysis = Handle_ShapeAnalysis_Wire.Create(wire, face, Options.Tolerance);
            using var data = analysis.WireData();
            for (int index = wire.Closed() ? 1 : 2; index <= analysis.NbEdges(); ++index)
            {
                int previous = index > 1 ? index - 1 : analysis.NbEdges();
                using var first = data.Edge(previous);
                using var second = data.Edge(index);
                int firstIndex = members.FindIndex(first) - 1, secondIndex = members.FindIndex(second) - 1;
                bool gap3d = analysis.CheckGap3d(index);
                bool unavailable3d = analysis.LastCheckStatus(ShapeExtend_Status.ShapeExtend_FAIL);
                AddFinding(findings, TopologyFindingKind.WireGap3d, firstIndex, secondIndex,
                    unavailable3d ? 3 : gap3d ? 1 : 0, unavailable3d ? 0 : analysis.MinDistance3d(), Options.Tolerance);
                bool gap2d = analysis.CheckGap2d(index);
                bool unavailable2d = analysis.LastCheckStatus(ShapeExtend_Status.ShapeExtend_FAIL);
                AddFinding(findings, TopologyFindingKind.WireGap2d, firstIndex, secondIndex,
                    unavailable2d ? 3 : gap2d ? 1 : 0, unavailable2d ? 0 : analysis.MinDistance2d(), 0);
            }
            if (face.IsNull() || edges.Count > 512)
            {
                AddFinding(findings, TopologyFindingKind.WireIntersection, wireIndex, -1, 3, 0, 0);
                return;
            }
            for (int firstIndex = 1; firstIndex <= analysis.NbEdges(); ++firstIndex)
            {
                using var first = data.Edge(firstIndex);
                int sourceIndex = members.FindIndex(first) - 1;
                if (analysis.CheckSelfIntersectingEdge(firstIndex))
                    AddFinding(findings, TopologyFindingKind.WireIntersection, sourceIndex, -1, 1, 0, 0);
                else if (analysis.LastCheckStatus(ShapeExtend_Status.ShapeExtend_FAIL))
                    AddFinding(findings, TopologyFindingKind.WireIntersection, sourceIndex, -1, 3, 0, 0);
                for (int secondIndex = firstIndex + 1; secondIndex <= analysis.NbEdges(); ++secondIndex)
                {
                    bool intersection = analysis.CheckIntersectingEdges(firstIndex, secondIndex);
                    if (intersection || analysis.LastCheckStatus(ShapeExtend_Status.ShapeExtend_FAIL))
                    {
                        using var second = data.Edge(secondIndex);
                        AddFinding(findings, TopologyFindingKind.WireIntersection, sourceIndex,
                            members.FindIndex(second) - 1, intersection ? 1 : 3, 0, 0);
                    }
                }
            }
        }
        finally { foreach (var edge in edges) edge?.Dispose(); }
    }

    private static void AddOwnedEdge(List<TopoDS_Edge> edges, TopoDS_Edge edge)
    {
        try { edges.Add(edge); }
        catch { edge?.Dispose(); throw; }
    }
}
