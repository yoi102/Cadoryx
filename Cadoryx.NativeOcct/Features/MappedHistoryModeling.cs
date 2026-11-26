using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

/// <summary>What a native algorithm made of its inputs, and where it says each input member went.</summary>
public sealed class MappedShape(TopoDS_Shape shape, Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> images,
    Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>>? generated = null, Func<TopoDS_Shape, bool>? deleted = null) : IDisposable
{
    private readonly List<IDisposable> owned = [];
    public TopoDS_Shape Shape => shape;
    internal Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> Images => images;
    internal Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>>? Generated => generated;
    /// <summary>The members the algorithm says it removed; without it a member that is gone is unmapped, never deleted.</summary>
    internal Func<TopoDS_Shape, bool>? Deleted => deleted;
    /// <summary>Keeps the algorithm alive until the history has been read.</summary>
    public MappedShape Owns(params IDisposable[] items)
    {
        owned.AddRange(items);
        return this;
    }
    public void Dispose()
    {
        shape.Dispose();
        foreach (var item in owned) item.Dispose();
    }
}

/// <summary>History of algorithms that report replacements of members (sewing, healing, thickening) instead of the usual shape history.</summary>
public static class MappedHistoryModeling
{
    /// <summary>The algorithm works on private copies of the inputs. A member without an image that is not in the result either is unmapped, never guessed.</summary>
    public static LocalFeatureResult Build(IReadOnlyList<TopologySnapshot> sources, Func<IReadOnlyList<TopoDS_Shape>, MappedShape> algorithm)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(algorithm);
        if (sources.Count is < 1 or > 256) throw new ArgumentException("Expected one to 256 snapshots.", nameof(sources));
        using var graph = new NativeFeatureInputGraph(NativeFeatureHistory.InputShapes(sources));
        var inputs = Enumerable.Range(0, graph.Count).Select(graph.At).ToArray();
        using var built = algorithm(inputs);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Offset) { Ready = true };
        result.SetShape(built.Shape);
        result.Done = true;
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(built.Shape, final);
        Require(final.Extent() <= 100000, "Result topology exceeds the history limit.");
        if (NativeFeatureHistory.HasStableDiagnosticMap(final, built.Shape))
        {
            NCollection_List_TopoDS_Shape List(TopoDS_Shape source, Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>>? find)
            {
                var list = new NCollection_List_TopoDS_Shape();
                if (find is null) return list;
                foreach (var image in find(source))
                    using (image)
                        if (!image.IsNull() && !image.IsSame(source) && final.Contains(image)) using (list.Append(image)) { }
                return list;
            }
            NativeFeatureHistory.Capture(graph, result, s => List(s, built.Generated), s => List(s, built.Images), s => built.Deleted?.Invoke(s) ?? false);
            result.NormalizeFinalHistory();
            result.Message = "Replacements reported by the native algorithm, checked against the final output.";
        }
        else result.Message = "Valid geometry; diagnostic copy order unproven, history unavailable.";
        return result.Publish(Guid.NewGuid(), sources[0].Identity, sources[0].Fingerprint);
    }
}
