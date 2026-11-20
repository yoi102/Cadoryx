using OCCT;

namespace Cadoryx.NativeOcct.Topology;

/// <summary>Owns unique topology values and zero-based item-to-ancestor relations.</summary>
public sealed class TopologyAdjacency : IDisposable
{
    private readonly TopoDS_Shape[] _items;
    private readonly TopoDS_Shape[] _ancestors;
    private readonly int[] _offsets;
    private readonly int[] _ancestorIndices;
    private bool _disposed;

    internal TopologyAdjacency(TopAbs_ShapeEnum itemKind, TopAbs_ShapeEnum ancestorKind,
        TopoDS_Shape[] items, TopoDS_Shape[] ancestors, int[] offsets, int[] ancestorIndices)
    {
        ItemKind = itemKind;
        AncestorKind = ancestorKind;
        _items = items;
        _ancestors = ancestors;
        _offsets = offsets;
        _ancestorIndices = ancestorIndices;
        Items = Array.AsReadOnly(items);
        Ancestors = Array.AsReadOnly(ancestors);
    }

    public TopAbs_ShapeEnum ItemKind { get; }
    public TopAbs_ShapeEnum AncestorKind { get; }
    public IReadOnlyList<TopoDS_Shape> Items { get; }
    public IReadOnlyList<TopoDS_Shape> Ancestors { get; }
    public int RelationCount => _ancestorIndices.Length;

    public ReadOnlyMemory<int> GetAncestorIndices(int itemIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(itemIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(itemIndex, _items.Length);
        return _ancestorIndices.AsMemory(_offsets[itemIndex], _offsets[itemIndex + 1] - _offsets[itemIndex]);
    }

    public IReadOnlyList<int> GetItemIndices(int ancestorIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(ancestorIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ancestorIndex, _ancestors.Length);
        var result = new List<int>();
        for (int itemIndex = 0; itemIndex < _items.Length; ++itemIndex)
        {
            for (int relation = _offsets[itemIndex]; relation < _offsets[itemIndex + 1]; ++relation)
            {
                if (_ancestorIndices[relation] != ancestorIndex) continue;
                result.Add(itemIndex);
                break;
            }
        }
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var item in _items) item?.Dispose();
        foreach (var ancestor in _ancestors) ancestor?.Dispose();
        GC.SuppressFinalize(this);
    }
}

public static class NativeAdjacency
{
    public static TopologyAdjacency GetTopologyAdjacency(this TopoDS_Shape shape,
        TopAbs_ShapeEnum itemKind, TopAbs_ShapeEnum ancestorKind)
    {
        if (itemKind < TopAbs_ShapeEnum.TopAbs_COMPOUND || itemKind > TopAbs_ShapeEnum.TopAbs_VERTEX)
            throw new ArgumentOutOfRangeException(nameof(itemKind));
        if (ancestorKind < TopAbs_ShapeEnum.TopAbs_COMPOUND || ancestorKind > TopAbs_ShapeEnum.TopAbs_VERTEX)
            throw new ArgumentOutOfRangeException(nameof(ancestorKind));
        if (itemKind <= ancestorKind)
            throw new ArgumentException("The item kind must be lower-level than the ancestor kind.", nameof(itemKind));
        NativeTopology.RequireShape(shape);
        using var items = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var ancestors = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        using var adjacency = new NCollection_IndexedDataMap_TopoDS_Shape_NCollection_List_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(shape, itemKind, items);
        TopExp.MapShapes(shape, ancestorKind, ancestors);
        TopExp.MapShapesAndUniqueAncestors(shape, itemKind, ancestorKind, adjacency, false);
        var itemValues = new TopoDS_Shape[items.Extent()];
        var ancestorValues = new TopoDS_Shape[ancestors.Extent()];
        var offsets = new int[checked(itemValues.Length + 1)];
        var indices = new List<int>();
        try
        {
            for (int index = 0; index < itemValues.Length; ++index)
                itemValues[index] = items.FindKey(index + 1);
            for (int index = 0; index < ancestorValues.Length; ++index)
                ancestorValues[index] = ancestors.FindKey(index + 1);
            for (int index = 0; index < itemValues.Length; ++index)
            {
                var item = itemValues[index];
                if (adjacency.Contains(item))
                {
                    using var related = adjacency.FindFromKey(item);
                    for (int relation = 1; relation <= related.Size(); ++relation)
                    {
                        using var ancestor = related.Value(relation);
                        int ancestorIndex = ancestors.FindIndex(ancestor);
                        if (ancestorIndex <= 0)
                            throw new InvalidOperationException("OCCT returned an ancestor outside the indexed topology map.");
                        _ = checked(indices.Count + 1);
                        indices.Add(ancestorIndex - 1);
                    }
                }
                offsets[index + 1] = indices.Count;
            }
            // FindKey/Value return independent TopoDS value wrappers. These
            // owners survive disposal of all three temporary native maps.
            return new(itemKind, ancestorKind, itemValues, ancestorValues, offsets, indices.ToArray());
        }
        catch
        {
            foreach (var item in itemValues) item?.Dispose();
            foreach (var ancestor in ancestorValues) ancestor?.Dispose();
            throw;
        }
    }
}
