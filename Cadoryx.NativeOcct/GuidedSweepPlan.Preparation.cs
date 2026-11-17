using OCCT;
using static Cadoryx.NativeOcct.NativeFeatureInputGraph;

namespace Cadoryx.NativeOcct;

public sealed partial class GuidedSweepPlan
{
    public static AuthoringResult PrepareOffsetCurves(TopoDS_Shape wire, double tolerance = 1e-10,
        int maximumSegments = 64, int maximumDegree = 11)
    {
        SketchModeling.ValidateTolerance(tolerance, nameof(tolerance));
        if (maximumSegments is < 1 or > 512 || maximumDegree is < 2 or > 25)
            throw new ArgumentOutOfRangeException(nameof(maximumSegments));
        using var graph = AuthoringInputCopy.Create([wire]);
        using var source = TKBRep.TopoDS_Wire(graph.Inputs[0]);
        Require(NativeBrep.IsValid(source), "Guided curve preparation requires a valid source wire.");
        using var result = new NativeAuthoringResultBuilder(graph);
        result.Ready = true;
        using var builder = new BRepBuilderAPI_MakeWire();
        using var correspondence = new BRepTools_ReShape();
        using var visited = new TopTools_IndexedMapOfShape();
        double maximumError = 0;
        int convertedCount = 0;
        using var explorer = new BRepTools_WireExplorer(source);
        for (; explorer.More(); explorer.Next())
        {
            using var edge = explorer.Current();
            Require(!visited.Contains(edge), "A guided wire repeats an edge identity.");
            visited.Add(edge);
            using var oriented = edge.Oriented(TopAbs_Orientation.TopAbs_FORWARD);
            using var forward = TKBRep.TopoDS_Edge(oriented);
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
            using var finite = new Geom_TrimmedCurve(curve, first, last);
            using var finiteCurve = finite.Share();
            using var approximation = new GeomConvert_ApproxCurve(finiteCurve, tolerance,
                GeomAbs_Shape.GeomAbs_C2, maximumSegments, maximumDegree);
            Require(approximation.IsDone(), "Native offset-curve conversion did not satisfy its declared approximation tolerance.");
            double error = approximation.MaxError();
            Require(double.IsFinite(error) && error >= 0 && error <= tolerance,
                "Native offset-curve conversion did not satisfy its declared approximation tolerance.");
            using var converted = approximation.Curve();
            Require(!converted.IsNull(), "Native offset-curve conversion has no curve.");
            using var transform = location.Transformation();
            using var transformed = location.IsIdentity() ? converted.Share() : converted.Transformed(transform);
            var spline = OcctHandles.DownCast<Geom_BSplineCurve>(transformed);
            Require(spline.FirstParameter() == first && spline.LastParameter() == last,
                "Native offset-curve conversion changed the supplied parameter interval.");
            using var a = new TopoDS_Vertex();
            using var b = new TopoDS_Vertex();
            TopExp.Vertices(forward, a, b);
            Require(!a.IsNull() && !b.IsNull(), "A guided offset edge has no explicit endpoint identities.");
            using var splineCurve = spline.Share();
            using var rebuilt = new BRepBuilderAPI_MakeEdge(splineCurve, a, b, first, last);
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

    private static bool IsOffsetCurve(Geom_Curve curve)
    {
        var basis = curve.Share();
        try
        {
            while (true)
            {
                var trimmed = OcctHandles.DownCast<Geom_TrimmedCurve>(basis);
                if (trimmed.IsNull()) break;
                var next = trimmed.BasisCurve();
                basis?.Dispose();
                basis = next;
            }
            var offset = OcctHandles.DownCast<Geom_OffsetCurve>(basis);
            return !offset.IsNull();
        }
        finally { basis?.Dispose(); }
    }
}
