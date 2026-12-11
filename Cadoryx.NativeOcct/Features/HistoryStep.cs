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
    /// <summary>The images of a member (new wrappers the caller disposes) and whether the step removed it; one pass, so a chain costs its length.</summary>
    private readonly Func<TopoDS_Shape, (List<TopoDS_Shape> Images, bool Deleted)> trace;
    private readonly Func<TopoDS_Shape, List<TopoDS_Shape>> generated;

    private HistoryStep(Func<TopoDS_Shape, (List<TopoDS_Shape> Images, bool Deleted)> trace, Func<TopoDS_Shape, List<TopoDS_Shape>>? generated)
    {
        this.trace = trace;
        this.generated = generated ?? (_ => []);
    }

    /// <summary>A step of records: the modified members, or the member itself when it is neither modified nor deleted.</summary>
    private static HistoryStep Recorded(Func<TopoDS_Shape, List<TopoDS_Shape>> modified, Func<TopoDS_Shape, List<TopoDS_Shape>>? generated,
        Func<TopoDS_Shape, bool>? deleted) => new(s =>
        {
            var images = modified(s);
            if (images.Count > 0) return (images, false);
            return deleted?.Invoke(s) == true ? (images, true) : ([new TopoDS_Shape(s)], false);
        }, generated);

    /// <summary>Every member stays itself.</summary>
    public static HistoryStep Identity() => Recorded(_ => [], null, null);

    /// <summary>The records of an OCCT algorithm (Booleans, splitter, prism, draft, transformation, copy, filling).</summary>
    /// <remarks>Only members of <paramref name="inputs"/> are asked about: an algorithm may call a shape it never saw deleted, and such a shape
    /// (a member of another piece, say) is passed on.</remarks>
    public static HistoryStep Of(BRepBuilderAPI_MakeShape algorithm, params TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(algorithm);
        var known = Known(inputs);
        var step = Recorded(s => known.Contains(s) ? Members(algorithm.Modified(s)) : [], s => known.Contains(s) ? Members(algorithm.Generated(s)) : [],
            s => known.Contains(s) && algorithm.IsDeleted(s));
        step.owned.Add(known);
        return step;
    }

    /// <summary>The records of a native history object (same-domain unification, re-shaping), asked only about members of <paramref name="inputs"/>.</summary>
    public static HistoryStep Of(Handle_BRepTools_History history, params TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(history);
        var known = Known(inputs);
        var step = Recorded(s => known.Contains(s) ? Members(history.Modified(s)) : [], s => known.Contains(s) ? Members(history.Generated(s)) : [],
            s => known.Contains(s) && history.IsRemoved(s));
        step.owned.Add(known);
        return step;
    }

    private static NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher Known(TopoDS_Shape[] inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Length == 0) throw new ArgumentException("Name the shapes the algorithm worked on.", nameof(inputs));
        var known = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        try
        {
            foreach (var input in inputs) TopExp.MapShapes(input, known);
            return known;
        }
        catch { known.Dispose(); throw; }
    }

    /// <summary>
    /// A replacement the caller makes itself and knows exactly (a face rebuilt from its own surface, a piece built for one source face):
    /// the members listed are what <paramref name="replace"/> returns; every other member of the input has no record of its own.
    /// </summary>
    public static HistoryStep Replacing(Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> replace)
    {
        ArgumentNullException.ThrowIfNull(replace);
        return Recorded(s => [.. replace(s)], null, null);
    }

    /// <summary>Only the members of <paramref name="kept"/> go on (the pieces chosen after a split); every other member is deleted.</summary>
    public static HistoryStep Keeping(TopoDS_Shape kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        TopExp.MapShapes(kept, members);
        var step = Recorded(_ => [], null, s => !members.Contains(s));
        step.owned.Add(members);
        return step;
    }

    /// <summary>Members of the result of this step, as the next step reports them.</summary>
    public HistoryStep Then(HistoryStep next)
    {
        ArgumentNullException.ThrowIfNull(next);
        var first = this;
        var chained = new HistoryStep(s =>
            {
                var (images, deleted) = first.trace(s);
                var result = new List<TopoDS_Shape>();
                bool removed = images.Count > 0;
                int index = 0;
                try
                {
                    for (; index < images.Count; index++)
                    {
                        using var image = images[index];
                        var (later, gone) = next.trace(image);
                        result.AddRange(later);
                        removed &= gone;
                    }
                    return (result, deleted || removed);
                }
                catch
                {
                    for (int i = index + 1; i < images.Count; i++) images[i]?.Dispose();
                    foreach (var item in result) item?.Dispose();
                    throw;
                }
            },
            s =>
            {
                var result = Through(first.generated(s), next.Images);
                try
                {
                    result.AddRange(Through(first.trace(s).Images, next.generated));
                    return result;
                }
                catch
                {
                    foreach (var item in result) item?.Dispose();
                    throw;
                }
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
        var union = new HistoryStep(s =>
            {
                var result = new List<TopoDS_Shape>();
                bool deleted = true;
                foreach (var branch in branches)
                {
                    var (images, gone) = branch.trace(s);
                    result.AddRange(images);
                    deleted &= gone;
                }
                return (result, deleted);
            },
            s => branches.SelectMany(b => b.generated(s)).ToList());
        union.owned.AddRange(branches);
        return union;
    }

    /// <summary>The members <paramref name="source"/> became: its modified images, or itself when the step neither modified nor deleted it.</summary>
    public IReadOnlyList<TopoDS_Shape> Images(TopoDS_Shape source) => trace(source).Images;

    private bool Deleted(TopoDS_Shape source)
    {
        var (images, deleted) = trace(source);
        foreach (var image in images) image.Dispose();
        return deleted;
    }

    /// <summary>The result with these records, for <see cref="MappedHistoryModeling"/>; it owns this step, so the algorithms the records come from
    /// must be owned by the step (<see cref="Owns"/>).</summary>
    public MappedShape Map(TopoDS_Shape result) => new MappedShape(result, Images, s => generated(s), Deleted).Owns(this);

    /// <summary>Keeps <paramref name="items"/> (the algorithms whose records this step reads) until the step is disposed.</summary>
    public HistoryStep Owns(params IDisposable[] items)
    {
        owned.AddRange(items);
        return this;
    }

    public void Dispose()
    {
        Exception? failure = null;
        foreach (var item in owned)
        {
            try { item?.Dispose(); }
            catch (Exception error) { failure ??= error; }
        }
        owned.Clear();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static List<TopoDS_Shape> Through(IReadOnlyList<TopoDS_Shape> shapes, Func<TopoDS_Shape, IReadOnlyList<TopoDS_Shape>> next)
    {
        var result = new List<TopoDS_Shape>();
        int index = 0;
        try
        {
            for (; index < shapes.Count; index++)
                using (var shape = shapes[index])
                    result.AddRange(next(shape));
            return result;
        }
        catch
        {
            for (int i = index + 1; i < shapes.Count; i++) shapes[i]?.Dispose();
            foreach (var item in result) item?.Dispose();
            throw;
        }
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
