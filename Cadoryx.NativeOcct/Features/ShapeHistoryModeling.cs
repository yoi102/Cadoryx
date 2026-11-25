using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public static class ShapeHistoryModeling
{
    public static LocalFeatureResult Transform(TopologySnapshot source, gp_Trsf transform)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(transform);
        Require(double.IsFinite(transform.ScaleFactor()) && Math.Abs(transform.ScaleFactor()) > 1e-12,
            "Topology history needs a finite, non-singular transformation.");
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var algorithm = new BRepBuilderAPI_Transform(graph.At(0), transform, true, false);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Transform) { Ready = true };
        if (!algorithm.IsDone()) result.Fail("OCCT exact transformation did not complete.");
        else
        {
            using var shape = algorithm.Shape();
            result.SetShape(shape);
            result.Done = true;
            using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            TopExp.MapShapes(shape, final);
            Require(final.Extent() <= 100000, "Result topology exceeds the history limit.");
            if (NativeFeatureHistory.HasStableDiagnosticMap(final, shape))
            {
                result.GroupSupport |= LocalFeatureGroupSupport.Evolution;
                var topology = graph.Topology[0];
                for (int index = 1; index <= topology.Extent(); ++index)
                {
                    using var before = topology.FindKey(index);
                    if (!NativeFeatureHistory.IsTracked(before)) continue;
                    using var after = algorithm.ModifiedShape(before);
                    Require(!after.IsNull() && before.ShapeType() == after.ShapeType() && final.Contains(after),
                        "Transformation omitted a native source/result correspondence.");
                    using var canonical = final.FindKey(final.FindIndex(after));
                    result.Add(canonical, LocalFeatureHistoryKind.Modified, 0, index - 1, sourceKind: before.ShapeType());
                }
                result.Message = "Exact transformation history captured for every face, edge and vertex.";
            }
            else result.Message = "Valid transformed geometry; diagnostic copy order unproven, history unavailable.";
        }
        return result.Publish(Guid.NewGuid(), source.Identity, source.Fingerprint);
    }

    public static LocalFeatureResult Compound(IReadOnlyList<TopologySnapshot> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count is < 1 or > 256) throw new ArgumentException("Expected one to 256 snapshots.", nameof(inputs));
        using var graph = new NativeFeatureInputGraph(NativeFeatureHistory.InputShapes(inputs));
        using var compound = new TopoDS_Compound();
        using var builder = new BRep_Builder();
        builder.MakeCompound(compound);
        for (int index = 0; index < graph.Count; ++index) builder.Add(compound, graph.At(index));
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Compound) { Ready = true, Done = true };
        result.SetShape(compound);
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(compound, final);
        Require(final.Extent() <= 100000, "Result topology exceeds the history limit.");
        if (NativeFeatureHistory.HasStableDiagnosticMap(final, compound))
        {
            result.GroupSupport |= LocalFeatureGroupSupport.Evolution;
            for (int argument = 0; argument < graph.Count; ++argument)
            {
                var topology = graph.Topology[argument];
                for (int index = 1; index <= topology.Extent(); ++index)
                {
                    using var before = topology.FindKey(index);
                    if (!NativeFeatureHistory.IsTracked(before)) continue;
                    Require(final.Contains(before), "Compound omitted an actual input member.");
                    using var canonical = final.FindKey(final.FindIndex(before));
                    result.Add(canonical, LocalFeatureHistoryKind.Unchanged, argument, index - 1, sourceKind: before.ShapeType());
                }
            }
            result.Message = "Compound native membership history captured for every ordered source argument.";
        }
        else result.Message = "Valid compound geometry; diagnostic copy order unproven, history unavailable.";
        return result.Publish(Guid.NewGuid());
    }
}
