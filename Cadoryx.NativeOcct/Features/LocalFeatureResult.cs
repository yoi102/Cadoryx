using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum LocalFeatureHistoryKind
{
    Modified, Generated, FirstCap, LastCap, Lateral, Contact, TangentContact, SurfacePatch,
    ContourEdge, AffectedFace, ProblemShape, Partial, Unchanged, Deleted, Unmapped, Limit, PreLimitShape
}

[Flags]
public enum LocalFeatureGroupSupport { None = 0, Caps = 1, Laterals = 2, Contacts = 4, Patches = 8, Evolution = 16 }
public enum LocalFeatureOperation { Fillet, Chamfer, FaceDraft, ShellDraft, Prism, DraftedPrism, Revolved, Pipe, LinearRibSlot, RevolutionRibSlot, Hole, Boolean, Transform, Compound, Defeature, Offset }
public enum LocalFeatureFaultKind { Contour, Vertex, DraftFace }

public readonly record struct LocalFeatureReference(Guid PlanId, int ArgumentIndex, int TopologyIndex, TopAbs_ShapeEnum Kind);
public sealed record LocalFeatureHistoryItem(LocalFeatureReference? Source, LocalFeatureHistoryKind Kind,
    int? Group, TopoDS_Shape? Shape, int? ResultTopologyIndex = null) : IDisposable
{
    public void Dispose() => Shape?.Dispose();
}

public sealed record LocalFeatureContour(int Index, int ProgramIndex, TopologySelection Seed,
    TopologySelection? FirstVertex, TopologySelection? LastVertex, bool IsClosed, bool IsClosedAndTangent,
    double Length, double? LawProbeError, int LawSampleCount);
public sealed record LocalFeatureContourEdge(int ContourIndex, int Ordinal, TopologySelection Edge,
    TopologySelection? FirstVertex, TopologySelection? LastVertex, double? FirstParameter, double? LastParameter);
public sealed record FilletSection(int ContourIndex, int PatchIndex, int Ordinal, ModelPoint Center,
    ModelPoint Normal, ModelPoint XDirection, double Radius, double FirstParameter, double LastParameter);
public sealed record LocalFeatureFault(LocalFeatureFaultKind Kind, int? ContourIndex, TopologySelection? Source, int Status);
public sealed record LocalFeatureDiagnostics(LocalFeatureOperation Operation, bool Ready, bool AlgorithmDone,
    bool ShapeIsValid, bool HasPartialResult, int AlgorithmStatus, bool HasComposedHistory,
    LocalFeatureGroupSupport GroupSupport, string Message);

/// <summary>Owns result and history values. RequireShape accepts completed valid geometry.</summary>
public sealed class LocalFeatureResult : IDisposable
{
    private bool disposed;

    internal LocalFeatureResult(Guid id, TopologySnapshotIdentity? source, string? fingerprint,
        TopoDS_Shape? shape, LocalFeatureDiagnostics diagnostics, LocalFeatureHistoryItem[] history,
        LocalFeatureContour[] contours, LocalFeatureContourEdge[] edges, FilletSection[] sections, LocalFeatureFault[] faults)
    {
        PlanId = id;
        Source = source;
        SourceFingerprint = fingerprint;
        Shape = shape;
        Diagnostics = diagnostics;
        History = Array.AsReadOnly(history);
        Contours = Array.AsReadOnly(contours);
        ContourEdges = Array.AsReadOnly(edges);
        SimulatedSections = Array.AsReadOnly(sections);
        Faults = Array.AsReadOnly(faults);
        ResultFingerprint = shape is null ? null : TopologySnapshot.ComputeFingerprint(shape);
    }

    public Guid PlanId { get; }
    public TopologySnapshotIdentity? Source { get; }
    public string? SourceFingerprint { get; }
    internal string? ResultFingerprint { get; }
    public TopoDS_Shape? Shape { get; }
    public LocalFeatureDiagnostics Diagnostics { get; }
    public IReadOnlyList<LocalFeatureHistoryItem> History { get; }
    public IReadOnlyList<LocalFeatureContour> Contours { get; }
    public IReadOnlyList<LocalFeatureContourEdge> ContourEdges { get; }
    public IReadOnlyList<FilletSection> SimulatedSections { get; }
    public IReadOnlyList<LocalFeatureFault> Faults { get; }

    public IReadOnlyList<TopoDS_Shape> GetGroup(LocalFeatureHistoryKind kind)
    {
        ThrowIfDisposed();
        return Array.AsReadOnly(History.Where(item => item.Kind == kind && item.Shape is not null).Select(item => item.Shape!).ToArray());
    }

    public TopoDS_Shape RequireShape()
    {
        ThrowIfDisposed();
        if (!Diagnostics.AlgorithmDone || !Diagnostics.ShapeIsValid || Shape is null)
            throw new InvalidOperationException($"Local feature is not an accepted valid result: {Diagnostics.Message}");
        Shape.IsNull();
        return Shape;
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { Shape?.Dispose(); }
        finally { foreach (var item in History) item?.Dispose(); }
    }
}
