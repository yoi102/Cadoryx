using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

internal static class NativeContourDiscovery
{
    internal static void Copy(BRepFilletAPI_LocalOperation algorithm, NativeFeatureInputGraph graph,
        IReadOnlyList<int> seeds, TopologySnapshotIdentity identity, NativeFeatureResultBuilder result)
    {
        int count = algorithm.NbContours();
        Require(count is >= 0 and <= 256, "Too many finishing contours.");
        TopologySelection? Selection(int index) => index < 0 ? null : new(identity, index);
        for (int contour = 1; contour <= count; ++contour)
        {
            int program = -1;
            for (int index = 0; index < seeds.Count; ++index)
            {
                using var source = graph.Subshape(0, seeds[index], TopAbs_ShapeEnum.TopAbs_EDGE);
                using var edge = TopoDSFunctions.Edge(source);
                if (algorithm.Contour(edge) != contour) continue;
                program = index;
                break;
            }
            Require(program >= 0, "An unassigned contour has no source provenance.");
            using var firstVertex = algorithm.FirstVertex(contour);
            using var lastVertex = algorithm.LastVertex(contour);
            bool closed = algorithm.Closed(contour);
            result.Contours.Add(new(contour - 1, program, new(identity, seeds[program]),
                Selection(graph.Index(0, firstVertex)), Selection(graph.Index(0, lastVertex)),
                closed, algorithm.ClosedAndTangent(contour), algorithm.Length(contour), null, 0));
            int edges = algorithm.NbEdges(contour);
            Require(edges is > 0 and <= 100000, "Invalid contour edge count.");
            for (int ordinal = 1; ordinal <= edges; ++ordinal)
            {
                using var edge = algorithm.Edge(contour, ordinal);
                using var first = new TopoDS_Vertex();
                using var last = new TopoDS_Vertex();
                TopExp.Vertices(edge, first, last, true);
                int index = graph.Index(0, edge);
                Require(index >= 0, "A contour edge is outside the source correspondence.");
                double a = first.IsNull() ? -1 : algorithm.RelativeAbscissa(contour, first);
                double b = last.IsNull() ? -1 : algorithm.RelativeAbscissa(contour, last);
                if (ordinal == edges && closed && !last.IsNull() && last.IsSame(firstVertex)) b = 1;
                result.ContourEdges.Add(new(contour - 1, ordinal - 1, new(identity, index),
                    Selection(graph.Index(0, first)), Selection(graph.Index(0, last)), a >= 0 ? a : null, b >= 0 ? b : null));
                result.Add(edge, LocalFeatureHistoryKind.ContourEdge, 0, index, contour - 1, TopAbs_ShapeEnum.TopAbs_EDGE);
            }
        }
    }

    internal static void Positive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(name, "A local-feature value must be finite and positive.");
    }
}
