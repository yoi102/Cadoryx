using OCCT;

namespace Cadoryx.NativeOcct.Topology;

/// <summary>
/// The placed sub-shapes of a shape by what they are made of, whatever their place and their direction: the answer to "where
/// in this shape is the solid, face or edge that this other shape is made of". What the shape is made of is listed in one
/// native call (a shape set keeps every sub-shape once, without its place); the placed sub-shapes are read through the wrapper
/// only for the kinds of shape that are asked for. Asking every sub-shape of every part for what it is made of, once for each
/// shape to find, took 21 s of a 14 MB STEP import (2026-12-04, <see cref="Xde.XdeDocument.ReadStep(string)"/>).
/// </summary>
public sealed class PlacedSubShapes : IDisposable
{
    private readonly TopoDS_Shape shape;
    private readonly TopTools_ShapeSet members = new();
    private readonly TopLoc_Location nowhere = new();
    private readonly Dictionary<TopAbs_ShapeEnum, Dictionary<int, List<TopoDS_Shape>>> placed = [];

    public PlacedSubShapes(TopoDS_Shape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);
        if (shape.IsNull()) throw new ArgumentException("A non-null OCCT shape is required.", nameof(shape));
        this.shape = new TopoDS_Shape(shape);
        members.Add(this.shape);
    }

    /// <summary>How many placed sub-shapes were read through the wrapper.</summary>
    public int Read { get; private set; }

    /// <summary>
    /// The placed sub-shapes made of what <paramref name="made"/> is made of, in the order the shape holds them; the same
    /// sub-shape in the same place is told once. The shapes belong to this object.
    /// </summary>
    public IReadOnlyList<TopoDS_Shape> Find(TopoDS_Shape made)
    {
        ArgumentNullException.ThrowIfNull(made);
        if (made.IsNull()) return [];
        int member = Member(made);
        if (member == 0) return [];
        var kind = made.ShapeType();
        if (!placed.TryGetValue(kind, out var byMember)) placed.Add(kind, byMember = Placed(kind));
        return byMember.TryGetValue(member, out var found) ? found : [];
    }

    // The set's own number of what the shape is made of; 0 when this shape holds nothing made of it.
    private int Member(TopoDS_Shape made)
    {
        using var bare = made.Located(nowhere);
        return members.Index(bare);
    }

    private Dictionary<int, List<TopoDS_Shape>> Placed(TopAbs_ShapeEnum kind)
    {
        var result = new Dictionary<int, List<TopoDS_Shape>>();
        using var map = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        if (kind == TopAbs_ShapeEnum.TopAbs_COMPOUND) MapCompounds(shape, map); else TopExp.MapShapes(shape, kind, map);
        for (int index = 1; index <= map.Extent(); index++)
        {
            var member = map.FindKey(index);
            int key = Member(member);
            if (!result.TryGetValue(key, out var list)) result.Add(key, list = []);
            list.Add(member); Read++;
        }
        return result;
    }

    // The explorer does not enter a compound it has found, and a compound may hold compounds.
    private static void MapCompounds(TopoDS_Shape shape, NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher map)
    {
        if (shape.ShapeType() != TopAbs_ShapeEnum.TopAbs_COMPOUND) return;
        map.Add(shape);
        using var children = new TopoDS_Iterator(shape, true, true);
        for (; children.More(); children.Next()) { using var child = children.Value(); MapCompounds(child, map); }
    }

    public void Dispose()
    {
        foreach (var byMember in placed.Values) foreach (var list in byMember.Values) foreach (var member in list) member?.Dispose();
        placed.Clear();
        members.Dispose(); nowhere.Dispose(); shape.Dispose();
    }
}
