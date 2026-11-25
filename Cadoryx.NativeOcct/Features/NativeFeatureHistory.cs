using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

internal static class NativeFeatureHistory
{
    internal static void Select(TopologySnapshot source, TopologySelection selection, TopAbs_ShapeEnum kind)
    {
        source.Validate(selection);
        Require(source.Topology[selection.Index].Kind == kind, $"Expected a {kind} selection.");
    }

    internal static bool IsTracked(TopoDS_Shape shape)
        => shape.ShapeType() is TopAbs_ShapeEnum.TopAbs_FACE or TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_VERTEX;

    internal static TopoDS_Shape[] InputShapes(IReadOnlyList<TopologySnapshot> inputs)
    {
        var shapes = new TopoDS_Shape[inputs.Count];
        for (int index = 0; index < shapes.Length; ++index)
        {
            ArgumentNullException.ThrowIfNull(inputs[index]);
            shapes[index] = inputs[index].Shape;
        }
        return shapes;
    }

    internal static bool HasStableDiagnosticMap(NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher original,
        TopoDS_Shape shape)
    {
        var correspondence = new List<TopoDS_Shape>();
        try
        {
            using var copied = NativeShapeCopy.DeepCopy(shape, correspondence);
            using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            TopExp.MapShapes(copied, final);
            if (final.Extent() != original.Extent() || correspondence.Count != original.Extent()) return false;
            for (int index = 1; index <= original.Extent(); ++index)
            {
                using var before = original.FindKey(index);
                using var after = final.FindKey(index);
                if (!after.IsSame(correspondence[index - 1]) || after.Orientation() != before.Orientation()) return false;
            }
            return true;
        }
        finally { foreach (var member in correspondence) member?.Dispose(); }
    }

    internal static void Capture(BRepBuilderAPI_MakeShape algorithm, NativeFeatureInputGraph graph, NativeFeatureResultBuilder result)
        => Capture(graph, result, algorithm.Generated, algorithm.Modified, algorithm.IsDeleted);

    internal static void Capture(Handle_BRepTools_History history, NativeFeatureInputGraph graph, NativeFeatureResultBuilder result)
        => Capture(graph, result, history.Generated, history.Modified, history.IsRemoved);

    internal static void Capture(BOPAlgo_BuilderShape algorithm, NativeFeatureInputGraph graph, NativeFeatureResultBuilder result)
        => Capture(graph, result, algorithm.Generated, algorithm.Modified, algorithm.IsDeleted);

    internal static void Capture(NativeFeatureInputGraph graph, NativeFeatureResultBuilder result,
        Func<TopoDS_Shape, NCollection_List_TopoDS_Shape> generatedShapes,
        Func<TopoDS_Shape, NCollection_List_TopoDS_Shape> modifiedShapes, Func<TopoDS_Shape, bool> isDeleted)
    {
        result.GroupSupport |= LocalFeatureGroupSupport.Evolution;
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        if (!result.Shape.IsNull()) TopExp.MapShapes(result.Shape, final);
        for (int argument = 0; argument < graph.Count; ++argument)
        {
            var topology = graph.Topology[argument];
            for (int index = 1; index <= topology.Extent(); ++index)
            {
                using var source = topology.FindKey(index);
                if (!IsTracked(source)) continue;
                bool mapped = false;
                using (var generated = generatedShapes(source))
                {
                    Require(generated.Size() <= 1000000, "Generated history list exceeds the bounded limit.");
                    for (int relation = 1; relation <= generated.Size(); ++relation)
                    {
                        using var member = generated.Value(relation);
                        result.Add(member, LocalFeatureHistoryKind.Generated, argument, index - 1, sourceKind: source.ShapeType());
                        mapped = true;
                    }
                }
                using (var modified = modifiedShapes(source))
                {
                    Require(modified.Size() <= 1000000, "Modified history list exceeds the bounded limit.");
                    for (int relation = 1; relation <= modified.Size(); ++relation)
                    {
                        using var member = modified.Value(relation);
                        result.Add(member, LocalFeatureHistoryKind.Modified, argument, index - 1, sourceKind: source.ShapeType());
                        mapped = true;
                    }
                }
                if (final.Contains(source))
                    result.Add(source, LocalFeatureHistoryKind.Unchanged, argument, index - 1, sourceKind: source.ShapeType());
                else if (!mapped)
                    result.Add(null, isDeleted(source) ? LocalFeatureHistoryKind.Deleted : LocalFeatureHistoryKind.Unmapped,
                        argument, index - 1, sourceKind: source.ShapeType());
            }
        }
    }
}
