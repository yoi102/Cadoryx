using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using static Cadoryx.NativeOcct.Features.NativeContourDiscovery;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

internal static partial class NativeContourFillet
{
    private static void CopyFaults(BRepFilletAPI_MakeFillet algorithm, NativeFeatureInputGraph graph,
        TopologySnapshotIdentity identity, NativeFeatureResultBuilder result)
    {
        int contours = algorithm.NbFaultyContours(), vertices = algorithm.NbFaultyVertices();
        Require(contours is >= 0 and <= 256 && vertices is >= 0 and <= 100000, "Fillet fault count exceeds the limit.");
        TopologySelection? Selection(int index) => index < 0 ? null : new(identity, index);
        for (int index = 1; index <= contours; ++index)
        {
            int contour = algorithm.FaultyContour(index);
            Require(contour > 0 && contour <= algorithm.NbContours(), "Invalid faulty contour index.");
            using var edge = algorithm.Edge(contour, 1);
            int source = graph.Index(0, edge);
            result.Faults.Add(new(LocalFeatureFaultKind.Contour, contour - 1, Selection(source), (int)algorithm.StripeStatus(contour)));
            result.Add(edge, LocalFeatureHistoryKind.ProblemShape, 0, source, contour - 1, TopAbs_ShapeEnum.TopAbs_EDGE);
        }
        for (int index = 1; index <= vertices; ++index)
        {
            using var vertex = algorithm.FaultyVertex(index);
            int source = graph.Index(0, vertex);
            result.Faults.Add(new(LocalFeatureFaultKind.Vertex, null, Selection(source), -1));
            result.Add(vertex, LocalFeatureHistoryKind.ProblemShape, 0, source, sourceKind: TopAbs_ShapeEnum.TopAbs_VERTEX);
        }
        if (algorithm.HasResult())
        {
            using var partial = algorithm.BadShape();
            if (!partial.IsNull())
            {
                result.Partial = true;
                result.Add(partial, LocalFeatureHistoryKind.Partial);
            }
        }
    }

    private static void Simulate(BRepFilletAPI_MakeFillet algorithm, NativeFeatureResultBuilder result)
    {
        for (int contour = 1; contour <= algorithm.NbContours(); ++contour)
        {
            algorithm.Simulate(contour);
            int surfaces = algorithm.NbSurf(contour);
            Require(surfaces is >= 0 and <= 65536, "Too many simulated fillet patches.");
            for (int patch = 1; patch <= surfaces; ++patch)
            {
                using var sections = algorithm.Sect(contour, patch);
                if (sections.IsNull()) continue;
                Require(sections.Length() <= 65536 && result.Sections.Count + sections.Length() <= 65536, "Too many simulated sections.");
                for (int ordinal = sections.Lower(); ordinal <= sections.Upper(); ++ordinal)
                {
                    using var section = sections.Value(ordinal);
                    using var circle = new gp_Circ();
                    double first = 0, last = 0;
                    section.Get(circle, ref first, ref last);
                    double radius = circle.Radius();
                    Positive(radius, nameof(contour));
                    Require(double.IsFinite(first) && double.IsFinite(last), "Invalid simulated circle parameters.");
                    using var center = circle.Location();
                    using var axis = circle.Axis();
                    using var normal = axis.Direction();
                    using var xAxis = circle.XAxis();
                    using var xDirection = xAxis.Direction();
                    result.Sections.Add(new(contour - 1, patch - 1, ordinal - sections.Lower(),
                        new(center.X(), center.Y(), center.Z()), new(normal.X(), normal.Y(), normal.Z()),
                        new(xDirection.X(), xDirection.Y(), xDirection.Z()), radius, first, last));
                }
            }
        }
    }
}
