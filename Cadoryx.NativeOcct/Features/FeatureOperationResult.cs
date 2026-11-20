using OCCT;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum FeatureGlueMode { Off, Shift, Full }
public enum FeatureBooleanOperation { Fuse, Cut, Common, Section }
public enum FeatureHistoryKind { Modified, Generated }

public sealed record FeatureModelingOptions
{
    public double FuzzyTolerance { get; init; }
    public bool RunParallel { get; init; }
    public bool NonDestructive { get; init; } = true;
    public FeatureGlueMode Glue { get; init; }
    public bool RepairInputs { get; init; }
    public bool UnifyResult { get; init; }
}

public sealed record FeatureOperationDiagnostics(bool Succeeded, bool Recovered, int ErrorCount,
    int WarningCount, int FaultyShapeCount, bool ResultIsValid, string StageMessage);

public sealed record FeatureHistoryItem(int SourceIndex, FeatureHistoryKind Kind, TopoDS_Shape Shape) : IDisposable
{
    public void Dispose() => Shape.Dispose();
}

public sealed class FeatureOperationResult : IDisposable
{
    internal FeatureOperationResult(TopoDS_Shape? shape, FeatureOperationDiagnostics diagnostics,
        FeatureHistoryItem[] history, int[] deleted)
    {
        Shape = shape;
        Diagnostics = diagnostics;
        History = Array.AsReadOnly(history);
        DeletedSourceIndices = Array.AsReadOnly(deleted);
    }

    public TopoDS_Shape? Shape { get; }
    public FeatureOperationDiagnostics Diagnostics { get; }
    public IReadOnlyList<FeatureHistoryItem> History { get; }
    public IReadOnlyList<int> DeletedSourceIndices { get; }
    public IReadOnlyList<FeatureHistoryItem> Modified => History.Where(item => item.Kind == FeatureHistoryKind.Modified).ToArray();
    public IReadOnlyList<FeatureHistoryItem> Generated => History.Where(item => item.Kind == FeatureHistoryKind.Generated).ToArray();

    public TopoDS_Shape RequireShape()
        => Diagnostics.Succeeded && Shape is not null ? Shape
            : throw new InvalidOperationException($"Feature operation failed: {Diagnostics.StageMessage}");

    public void Dispose()
    {
        Shape?.Dispose();
        foreach (var item in History) item?.Dispose();
    }
}
