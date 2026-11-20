using Shape = OCCT.TopoDS_Shape;
using ShapeKind = OCCT.TopAbs_ShapeEnum;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum AuthoringHistoryKind { Modified, Generated, FirstSection, LastSection, SimulatedSection, Unmapped, CompatibleSection, InputSnapshot, CurveSpan, SurfacePatch }
public readonly record struct AuthoringSourceReference(Guid PlanId, int ArgumentIndex, int TopologyIndex, ShapeKind Kind);
public sealed record AuthoringHistoryItem(AuthoringSourceReference? Source, AuthoringHistoryKind Kind, Shape? Shape) : IDisposable
{ public void Dispose() => Shape?.Dispose(); }
public sealed record AuthoringDiagnostics(bool Ready, bool AlgorithmDone, bool ShapeIsValid, bool IsSolid,
    int AlgorithmStatus, double? ApproximationError, int? ContinuityLimit, string Message);

/// <summary>Owns independent result/history shapes. Algorithm completion and geometry validity are separate.</summary>
public sealed class AuthoringResult : IDisposable
{
    internal AuthoringResult(Guid planId, Shape? shape, AuthoringDiagnostics diagnostics, AuthoringHistoryItem[] history, AuthoringInputCopyReport? inputCopy, AuthoringHistoryDomainReport? historyDomains)
    { PlanId = planId; Shape = shape; Diagnostics = diagnostics; History = Array.AsReadOnly(history); InputCopy = inputCopy; HistoryDomains = historyDomains; }
    public Guid PlanId { get; }
    public Shape? Shape { get; }
    public AuthoringDiagnostics Diagnostics { get; }
    public IReadOnlyList<AuthoringHistoryItem> History { get; }
    public AuthoringInputCopyReport? InputCopy { get; }
    public AuthoringHistoryDomainReport? HistoryDomains { get; }
    public IReadOnlyList<Shape> SimulatedSections => History.Where(h => h.Kind == AuthoringHistoryKind.SimulatedSection && h.Shape is not null).Select(h => h.Shape!).ToArray();
    public Shape? FirstSection => History.FirstOrDefault(h => h.Kind == AuthoringHistoryKind.FirstSection)?.Shape;
    public Shape? LastSection => History.FirstOrDefault(h => h.Kind == AuthoringHistoryKind.LastSection)?.Shape;
    public Shape RequireShape()
    {
        if (!Diagnostics.AlgorithmDone || !Diagnostics.ShapeIsValid || Shape is null)
            throw new InvalidOperationException($"Authoring result is not accepted: {Diagnostics.Message}");
        _ = Shape.IsNull(); return Shape;
    }
    public void Dispose() { Shape?.Dispose(); foreach (var item in History) item?.Dispose(); }
}

