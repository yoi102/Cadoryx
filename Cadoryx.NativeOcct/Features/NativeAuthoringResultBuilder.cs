using System.Text;
using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

internal sealed class NativeAuthoringResultBuilder : IDisposable
{
    private sealed record Entry(int Argument, int Topology, TopAbs_ShapeEnum? SourceKind,
        AuthoringHistoryKind Kind, TopoDS_Shape? Shape, TopoDS_Shape? Source);

    private readonly AuthoringInputCopy inputs;
    private readonly List<NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher> domains = [];
    private readonly List<Entry> history = [];
    private TopoDS_Shape? shape;
    internal bool Ready { get; set; }
    internal bool Done { get; set; }
    internal int AlgorithmStatus { get; set; }
    internal double? ApproximationError { get; set; }
    internal int? ContinuityLimit { get; set; }
    internal string Message { get; set; } = "";
    internal IReadOnlyList<NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher> Domains => domains;

    internal NativeAuthoringResultBuilder(AuthoringInputCopy inputs)
    {
        this.inputs = inputs;
        try
        {
            foreach (var input in inputs.Inputs)
            {
                var map = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
                try
                {
                    TopExp.MapShapes(input, map);
                    if (map.Extent() > 1000000) throw new ArgumentException("Authoring History domains exceed their bounded limit.");
                    domains.Add(map);
                }
                catch { map?.Dispose(); throw; }
            }
        }
        catch { Dispose(); throw; }
    }

    internal void SetShape(TopoDS_Shape value)
    {
        var copy = new TopoDS_Shape(value);
        shape?.Dispose();
        shape = copy;
    }

    internal void ClearShape()
    {
        shape?.Dispose();
        shape = null;
    }

    internal void CaptureHistory(BRepBuilderAPI_MakeShape algorithm)
    {
        for (int argument = 0; argument < domains.Count; ++argument)
        {
            for (int index = 1; index <= domains[argument].Extent(); ++index)
            {
                using var source = domains[argument].FindKey(index);
                bool mapped = false;
                using var generated = algorithm.Generated(source);
                using var modified = algorithm.Modified(source);
                for (int item = 1; item <= generated.Size(); ++item)
                {
                    using var target = generated.Value(item);
                    Add(target, AuthoringHistoryKind.Generated, argument, index - 1, source.ShapeType(), source);
                    mapped = true;
                }
                for (int item = 1; item <= modified.Size(); ++item)
                {
                    using var target = modified.Value(item);
                    Add(target, AuthoringHistoryKind.Modified, argument, index - 1, source.ShapeType(), source);
                    mapped = true;
                }
                if (!mapped) Add(null, AuthoringHistoryKind.Unmapped, argument, index - 1, source.ShapeType(), source);
            }
        }
    }

    internal void Add(TopoDS_Shape? target, AuthoringHistoryKind kind, int argument = -1,
        int topology = -1, TopAbs_ShapeEnum? sourceKind = null, TopoDS_Shape? source = null)
    {
        if (history.Count >= 1000000) throw new ArgumentException("Authoring history exceeds the bounded result limit.");
        TopoDS_Shape? copiedTarget = null, copiedSource = null;
        try
        {
            if (target is not null && !target.IsNull()) copiedTarget = new(target);
            if (source is not null && !source.IsNull()) copiedSource = new(source);
            history.Add(new(argument, topology, sourceKind, kind, copiedTarget, copiedSource));
        }
        catch
        {
            copiedTarget?.Dispose();
            copiedSource?.Dispose();
            throw;
        }
    }

    internal AuthoringResult Publish(Guid planId)
    {
        if (Encoding.UTF8.GetByteCount(Message) >= 1048576)
            throw new InvalidOperationException("Authoring diagnostic exceeds the bounded limit.");
        using var final = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
        bool hasShape = shape is not null && !shape.IsNull();
        if (hasShape) TopExp.MapShapes(shape!, final);
        if (final.Extent() > 1000000) throw new ArgumentException("Authoring History domains exceed their bounded limit.");
        var items = new AuthoringHistoryItem[history.Count];
        var rows = new AuthoringHistoryDomainRow[history.Count];
        for (int index = 0; index < history.Count; ++index)
        {
            var entry = history[index];
            AuthoringSourceReference? reference = entry.Argument < 0 || entry.Topology < 0 ? null
                : new(planId, entry.Argument, entry.Topology,
                    entry.SourceKind ?? throw new InvalidOperationException("Missing authoring source kind."));
            items[index] = new(reference, entry.Kind, entry.Shape);
            int sourceIndex = -1, memberships = 0;
            var sourceIssues = AuthoringHistorySourceIssue.None;
            if (entry.Source is null) sourceIssues |= AuthoringHistorySourceIssue.NoSourceIdentity;
            else
            {
                foreach (var domain in domains)
                    if (domain.Contains(entry.Source)) ++memberships;
                if ((uint)entry.Argument >= (uint)domains.Count)
                    sourceIssues |= AuthoringHistorySourceIssue.InvalidArgument;
                else
                {
                    sourceIndex = domains[entry.Argument].FindIndex(entry.Source) - 1;
                    if (sourceIndex < 0) sourceIssues |= AuthoringHistorySourceIssue.OutsideCopiedArgument;
                    else if (sourceIndex != entry.Topology) sourceIssues |= AuthoringHistorySourceIssue.LegacyIndexDiffers;
                }
                if (entry.SourceKind != entry.Source.ShapeType()) sourceIssues |= AuthoringHistorySourceIssue.KindMismatch;
                if (memberships > 1) sourceIssues |= AuthoringHistorySourceIssue.MultipleArguments;
            }
            TopAbs_ShapeEnum? targetKind = null;
            int targetIndex = -1;
            var targetIssues = AuthoringHistoryTargetIssue.None;
            if (!hasShape) targetIssues |= AuthoringHistoryTargetIssue.NoFinalResult;
            if (entry.Shape is null) targetIssues |= AuthoringHistoryTargetIssue.NoShape;
            else
            {
                targetKind = entry.Shape.ShapeType();
                if (hasShape)
                {
                    targetIndex = final.FindIndex(entry.Shape) - 1;
                    if (targetIndex < 0) targetIssues |= AuthoringHistoryTargetIssue.OutsideFinalResult;
                }
            }
            rows[index] = new(index, entry.Argument, entry.Topology, entry.SourceKind, sourceIndex,
                memberships, sourceIssues, targetKind, targetIndex, targetIssues, entry.Kind);
        }
        var report = new AuthoringHistoryDomainReport(inputs.Report.TargetDomainId, final.Extent(), rows);
        var diagnostics = new AuthoringDiagnostics(Ready, Done, hasShape && NativeBrep.IsValid(shape!),
            hasShape && shape!.ShapeType() == TopAbs_ShapeEnum.TopAbs_SOLID, AlgorithmStatus,
            ApproximationError, ContinuityLimit, Message);
        var result = new AuthoringResult(planId, hasShape ? shape : null, diagnostics, items, inputs.Report, report);
        if (!hasShape) shape?.Dispose();
        shape = null;
        foreach (var entry in history) entry.Source?.Dispose();
        history.Clear();
        return result;
    }

    public void Dispose()
    {
        shape?.Dispose();
        shape = null;
        foreach (var entry in history)
        {
            entry.Shape?.Dispose();
            entry.Source?.Dispose();
        }
        history.Clear();
        foreach (var domain in domains) domain?.Dispose();
        domains.Clear();
    }
}
