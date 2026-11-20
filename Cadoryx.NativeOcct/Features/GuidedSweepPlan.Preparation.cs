using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Sketches;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public sealed partial class GuidedSweepPlan
{
    public static AuthoringResult PrepareOffsetCurves(TopoDS_Shape wire, double tolerance = 1e-10,
        int maximumSegments = 64, int maximumDegree = 11)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (maximumSegments is < 1 or > 512 || maximumDegree is < 2 or > 25)
            throw new ArgumentOutOfRangeException(nameof(maximumSegments));
        using var graph = AuthoringInputCopy.Create([wire]);
        using var source = TopoDSFunctions.Wire(graph.Inputs[0]);
        Require(NativeBrep.IsValid(source), "Guided curve preparation requires a valid source wire.");
        using var result = new NativeAuthoringResultBuilder(graph);
        result.Ready = true;
        using var builder = new BRepBuilderAPI_MakeWire();
        using var correspondence = Handle_BRepTools_ReShape.Create();
        using var visited = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        double maximumError = 0;
        int convertedCount = 0;
        using var explorer = new BRepTools_WireExplorer(source);
        for (; explorer.More(); explorer.Next())
        {
            using var edge = explorer.Current();
            Require(!visited.Contains(edge), "A guided wire repeats an edge identity.");
            visited.Add(edge);
            using var oriented = edge.Oriented(TopAbs_Orientation.TopAbs_FORWARD);
            using var forward = TopoDSFunctions.Edge(oriented);
            using var location = new TopLoc_Location();
            double first = 0, last = 0;
            using var curve = BRep_Tool.Curve(forward, location, ref first, ref last);
            Require(!curve.IsNull() && double.IsFinite(first) && double.IsFinite(last) && first < last,
                "A guided curve preparation edge has no finite regular 3D curve.");
            if (!IsOffsetCurve(curve))
            {
                builder.Add(edge);
                continue;
            }
            using var finite = Handle_Geom_TrimmedCurve.Create(curve, first, last);
            using var finiteCurve = finite.AsGeom_Curve();
            using var approximation = new GeomConvert_ApproxCurve(finiteCurve, tolerance,
                GeomAbs_Shape.GeomAbs_C2, maximumSegments, maximumDegree);
            Require(approximation.IsDone(), "Native offset-curve conversion did not satisfy its declared approximation tolerance.");
            double error = approximation.MaxError();
            Require(double.IsFinite(error) && error >= 0 && error <= tolerance,
                "Native offset-curve conversion did not satisfy its declared approximation tolerance.");
            using var converted = approximation.Curve();
            Require(!converted.IsNull(), "Native offset-curve conversion has no curve.");
            using var transform = location.Transformation();
            using var transformed = location.IsIdentity() ? converted.AsGeom_Geometry() : converted.Transformed(transform);
            var spline = Handle_Geom_BSplineCurve.DownCast(transformed);
            Require(spline.FirstParameter() == first && spline.LastParameter() == last,
                "Native offset-curve conversion changed the supplied parameter interval.");
            using var a = new TopoDS_Vertex();
            using var b = new TopoDS_Vertex();
            TopExp.Vertices(forward, a, b);
            Require(!a.IsNull() && !b.IsNull(), "A guided offset edge has no explicit endpoint identities.");
            using var splineCurve = spline.Share();
            using var rebuilt = new BRepBuilderAPI_MakeEdge(splineCurve.AsGeom_Curve(), a, b, first, last);
            Require(rebuilt.IsDone(), "The converted guided edge could not retain its source vertices.");
            using var replacement = rebuilt.Edge();
            replacement.Orientation(edge.Orientation());
            correspondence.Replace(edge, replacement);
            builder.Add(replacement);
            maximumError = Math.Max(maximumError, error);
            ++convertedCount;
        }
        int sourceEdges = 0;
        using (var edges = new TopExp_Explorer(source, TopAbs_ShapeEnum.TopAbs_EDGE))
            for (; edges.More(); edges.Next()) ++sourceEdges;
        Require(visited.Extent() == sourceEdges && builder.IsDone(), "A disconnected or repeated guided wire is not accepted.");
        using var prepared = builder.Wire();
        prepared.Orientation(source.Orientation());
        result.SetShape(prepared);
        var topology = result.Domains[0];
        for (int index = 1; index <= topology.Extent(); ++index)
        {
            using var original = topology.FindKey(index);
            using var target = original.ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE
                ? new TopoDS_Shape(prepared) : correspondence.Apply(original);
            result.Add(target, AuthoringHistoryKind.Modified, 0, index - 1, original.ShapeType(), original);
        }
        result.Add(source, AuthoringHistoryKind.InputSnapshot, 0);
        result.Done = true;
        result.ApproximationError = maximumError;
        result.Message = convertedCount > 0
            ? "Native offset curves converted within the reported approximation tolerance; author inputs are unchanged."
            : "Independent source wire copied; no offset-curve approximation was required.";
        return result.Publish(Guid.NewGuid());
    }

    private static bool IsOffsetCurve(Handle_Geom_Curve curve)
    {
        var basis = curve.Share();
        try
        {
            while (true)
            {
                var trimmed = Handle_Geom_TrimmedCurve.DownCast(basis);
                if (trimmed.IsNull()) break;
                var next = trimmed.BasisCurve();
                basis?.Dispose();
                basis = next;
            }
            var offset = Handle_Geom_OffsetCurve.DownCast(basis);
            return !offset.IsNull();
        }
        finally { basis?.Dispose(); }
    }
}
