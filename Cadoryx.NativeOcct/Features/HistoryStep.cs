using OCCT;

namespace Cadoryx.NativeOcct.Features;

/// <summary>
/// Where one native step put the members of its input: its own Modified, Generated and deleted records, chained step after step the
/// way <c>BRepTools_History.Merge</c> chains them. A member a step does not mention and does not delete is passed on as itself, so a
/// later step that works on it reports it again; nothing is matched by position or by geometry.
/// </summary>
public sealed class HistoryStep : IDisposable
{
    private readonly List<IDisposable> owned = [];
    private readonly Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> modified;
    private readonly Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> generated;
    private readonly Func<TopoDS_Shape, bool> deleted;

    private HistoryStep(Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> modified, Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>>? generated,
        Func<TopoDS_Shape, bool>? deleted)
    {
        this.modified = modified;
        this.generated = generated ?? (_ => []);
        this.deleted = deleted ?? (_ => false);
    }

    /// <summary>Every member stays itself.</summary>
    public static HistoryStep Identity() => new(_ => [], null, null);

    /// <summary>The records of an OCCT algorithm (Booleans, splitter, prism, draft, transformation, copy, filling).</summary>
    /// <remarks>Only members of <paramref name="inputs"/> are asked about: an algorithm may call a shape it never saw deleted, and such a shape
    /// (a member of another piece, say) is passed on.</remarks>
    public static HistoryStep Of(BRepBuilderAPI_MakeShape algorithm, params TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        var known = Known(inputs);
        var step = new HistoryStep(s => known.Contains(s) ? Members(algorithm.Modified(s)) : [], s => known.Contains(s) ? Members(algorithm.Generated(s)) : [],
            s => known.Contains(s) && algorithm.IsDeleted(s));
        step.owned.Add(known);
        return step;
    }

    /// <summary>The records of a native history object (same-domain unification, re-shaping), asked only about members of <paramref name="inputs"/>.</summary>
    public static HistoryStep Of(Handle_BRepTools_History history, params TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(history);
        var known = Known(inputs);
        var step = new HistoryStep(s => known.Contains(s) ? Members(history.Modified(s)) : [], s => known.Contains(s) ? Members(history.Generated(s)) : [],
            s => known.Contains(s) && history.IsRemoved(s));
        step.owned.Add(known);
        return step;
    }

    private static NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher Known(TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Length == 0) throw new ArgumentException("Name the shapes the algorithm worked on.", nameof(inputs));
        var known = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        foreach (var input in inputs) TopExp.MapShapes(input, known);
        return known;
    }

    /// <summary>
    /// A replacement the caller makes itself and knows exactly (a face rebuilt from its own surface, a piece built for one source face):
    /// the members listed are what <paramref name="replace"/> returns; every other member of the input has no record of its own.
    /// </summary>
    public static HistoryStep Replacing(Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> replace, Func<TopoDS_Shape, bool>? deleted = null)
    {
        ArgumentNullException.ThrowIfNull(replace);
        return new(replace, null, deleted);
    }

    /// <summary>Only the members of <paramref name="kept"/> go on (the pieces chosen after a split); every other member is deleted.</summary>
    public static HistoryStep Keeping(TopoDS_Shape kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(kept, members);
        var step = new HistoryStep(_ => [], null, s => !members.Contains(s));
        step.owned.Add(members);
        return step;
    }

    /// <summary>Members of the result of this step, as the next step reports them.</summary>
    public HistoryStep Then(HistoryStep next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var first = this;
        var chained = new HistoryStep(s => Through(first.Images(s), next.Images),
            s =>
            {
                var result = Through(first.generated(s), next.Images);
                result.AddRange(Through(first.Images(s), next.generated));
                return result;
            },
            s =>
            {
                if (first.deleted(s)) return true;
                var images = first.Images(s);
                try { return images.Count > 0 && images.All(next.deleted); }
                finally { foreach (var image in images) image.Dispose(); }
            });
        chained.owned.Add(first);
        chained.owned.Add(next);
        return chained;
    }

    /// <summary>Branches that each start from the same input (pieces made from separate copies of it): the records of all of them.</summary>
    public static HistoryStep Union(IReadOnlyList<HistoryStep> pieces)
    {
        ArgumentNullException.ThrowIfNull(pieces);
        if (pieces.Count == 0) throw new ArgumentException("Expected at least one branch.", nameof(pieces));
        var branches = pieces.ToArray();
        var union = new HistoryStep(s => branches.SelectMany(b => b.Images(s)).ToList(), s => branches.SelectMany(b => b.generated(s)).ToList(),
            s => branches.All(b => b.deleted(s)));
        union.owned.AddRange(branches);
        return union;
    }

    /// <summary>The members <paramref name="source"/> became: its modified images, or itself when the step neither modified nor deleted it.</summary>
    public IReadOnlyList<TopoDS_Shape> Images(TopoDS_Shape source)
    {
        var images = modified(source);
        if (images.Count > 0 || deleted(source)) return images;
        return [new TopoDS_Shape(source)];
    }

    /// <summary>The result with these records, for <see cref="MappedHistoryModeling"/>; it owns this step, so the algorithms the records come from
    /// must be owned by the step (<see cref="Owns"/>).</summary>
    public MappedShape Map(TopoDS_Shape result) => new MappedShape(result, Images, generated, deleted).Owns(this);

    /// <summary>Keeps <paramref name="items"/> (the algorithms whose records this step reads) until the step is disposed.</summary>
    public HistoryStep Owns(params IDisposable[] items)
    {
        owned.AddRange(items);
        return this;
    }

    public void Dispose()
    {
        foreach (var item in owned) item.Dispose();
        owned.Clear();
    }

    private static List<TopoDS_Shape> Through(IReadOnlyList<TopoDS_Shape> shapes, Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> next)
    {
        var result = new List<TopoDS_Shape>();
        foreach (var shape in shapes)
            using (shape)
                result.AddRange(next(shape));
        return result;
    }

    private static List<TopoDS_Shape> Members(NCollection_List_TopoDS_Shape list)
    {
        using (list)
        {
            var result = new List<TopoDS_Shape>(list.Size());
            for (int index = 1; index <= list.Size(); ++index)
                using (var member = list.Value(index))
                    result.Add(new TopoDS_Shape(member));
            return result;
        }
    }
}
