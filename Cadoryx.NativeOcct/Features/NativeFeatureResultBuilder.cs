using System.Text;
using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

/// <summary>Accumulates owned native values until the complete result can be transferred to its caller.</summary>
internal sealed class NativeFeatureResultBuilder(LocalFeatureOperation operation) : IDisposable
{
    private readonly List<HistoryEntry> history = [];
    private TopoDS_Shape? shape;
    internal bool Ready { get; set; }
    internal bool Done { get; set; }
    internal bool Partial { get; set; }
    internal int AlgorithmStatus { get; set; }
    internal bool Composed { get; set; }
    internal LocalFeatureGroupSupport GroupSupport { get; set; }
    internal string Message { get; set; } = "";
    internal List<LocalFeatureContour> Contours { get; } = [];
    internal List<LocalFeatureContourEdge> ContourEdges { get; } = [];
    internal List<FilletSection> Sections { get; } = [];
    internal List<LocalFeatureFault> Faults { get; } = [];

    internal TopoDS_Shape Shape => shape ?? throw new InvalidOperationException("No local-feature result geometry.");

    internal void SetShape(TopoDS_Shape value)
    {
        var copy = new TopoDS_Shape(value);
        shape?.Dispose();
        shape = copy;
    }

    internal void Add(TopoDS_Shape? member, LocalFeatureHistoryKind kind, int argument = -1,
        int topology = -1, int group = -1, TopAbs_ShapeEnum? sourceKind = null)
    {
        Require(history.Count < 1000000, "Local feature history exceeds the bounded limit.");
        TopoDS_Shape? copied = member is null || member.IsNull() ? null : new(member);
        try { history.Add(new(argument, topology, sourceKind, kind, group, copied)); }
        catch { copied?.Dispose(); throw; }
    }

    internal void Fail(string message, int status = -1)
    {
        shape?.Dispose();
        shape = null;
        Done = false;
        AlgorithmStatus = status;
        Message = message;
    }

    internal void NormalizeFinalHistory()
    {
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        if (shape is not null && !shape.IsNull()) TopExp.MapShapes(shape, final);
        for (int index = 0; index < history.Count; ++index)
        {
            var entry = history[index];
            if (entry.Shape is null) continue;
            int target = final.FindIndex(entry.Shape);
            if (target == 0) continue;
            var member = final.FindKey(target);
            entry.Shape.Dispose();
            history[index] = entry with { Shape = member };
        }
    }

    /// <summary>An offset "generates" the image of each face, edge and vertex; the only image of the same kind is that member, moved.</summary>
    internal void PromoteOffsetImages()
    {
        var images = history.Where(e => e.Kind == LocalFeatureHistoryKind.Generated && e.Shape is not null && e.Shape.ShapeType() == e.SourceKind)
            .GroupBy(e => (e.Argument, e.Topology)).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
        images.ExceptWith(history.Where(e => e.Kind != LocalFeatureHistoryKind.Generated).Select(e => (e.Argument, e.Topology)));
        for (int index = 0; index < history.Count; ++index)
        {
            var entry = history[index];
            if (entry.Kind == LocalFeatureHistoryKind.Generated && entry.Shape is not null && entry.Shape.ShapeType() == entry.SourceKind &&
                images.Contains((entry.Argument, entry.Topology))) history[index] = entry with { Kind = LocalFeatureHistoryKind.Modified };
            // The algorithm calls an edge deleted whenever it keeps no record of it, although the offset may well have one there.
            if (entry.Kind == LocalFeatureHistoryKind.Deleted && entry.SourceKind != TopAbs_ShapeEnum.TopAbs_FACE) history[index] = entry with { Kind = LocalFeatureHistoryKind.Unmapped };
        }
    }

    internal void AddProfileLaterals(NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher final)
    {
        using var laterals = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        foreach (var entry in history)
        {
            if (entry.Argument != 1 || entry.SourceKind != TopAbs_ShapeEnum.TopAbs_EDGE ||
                entry.Kind != LocalFeatureHistoryKind.Generated || entry.Shape is null ||
                entry.Shape.ShapeType() != TopAbs_ShapeEnum.TopAbs_FACE) continue;
            int target = final.FindIndex(entry.Shape);
            if (target == 0) continue;
            using var canonical = final.FindKey(target);
            laterals.Add(canonical);
        }
        for (int index = 1; index <= laterals.Extent(); ++index)
        {
            using var face = laterals.FindKey(index);
            Add(face, LocalFeatureHistoryKind.Lateral);
        }
    }

    internal LocalFeatureResult Publish(Guid id, TopologySnapshotIdentity? source = null, string? fingerprint = null)
    {
        foreach (int count in new[] { history.Count, Contours.Count, ContourEdges.Count, Sections.Count, Faults.Count })
            Require(count <= 1000000, "Local feature count exceeds its bounded contract.");
        Require(Encoding.UTF8.GetByteCount(Message) < 1048576, "Local feature message exceeds its bounded contract.");
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        bool hasShape = shape is not null && !shape.IsNull();
        if (hasShape) TopExp.MapShapes(shape!, final);
        bool valid = hasShape && NativeBrep.IsValid(shape!);
        var rows = new LocalFeatureHistoryItem[history.Count];
        for (int index = 0; index < rows.Length; ++index)
        {
            var entry = history[index];
            LocalFeatureReference? origin = null;
            if (entry.Argument >= 0 && entry.Topology >= 0)
            {
                if (entry.SourceKind is not { } kind) throw new InvalidOperationException("Missing native source topology kind.");
                origin = new(id, entry.Argument, entry.Topology, kind);
            }
            int target = entry.Shape is null ? -1 : final.FindIndex(entry.Shape) - 1;
            rows[index] = new(origin, entry.Kind, entry.Group < 0 ? null : entry.Group, entry.Shape, target < 0 ? null : target);
        }
        var result = new LocalFeatureResult(id, source, fingerprint, hasShape ? shape : null,
            new(operation, Ready, Done, valid, Partial, AlgorithmStatus, Composed, GroupSupport, Message),
            rows, Contours.ToArray(), ContourEdges.ToArray(), Sections.ToArray(), Faults.ToArray());
        if (!hasShape) shape?.Dispose();
        shape = null;
        history.Clear();
        return result;
    }

    public void Dispose()
    {
        try { shape?.Dispose(); }
        finally { foreach (var entry in history) entry.Shape?.Dispose(); }
        shape = null;
        history.Clear();
    }

    private sealed record HistoryEntry(int Argument, int Topology, TopAbs_ShapeEnum? SourceKind,
        LocalFeatureHistoryKind Kind, int Group, TopoDS_Shape? Shape);
}
