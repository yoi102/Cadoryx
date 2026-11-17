using System.Security.Cryptography;
using System.Text;
using OCCT;

namespace Cadoryx.NativeOcct;

public readonly record struct TopologySnapshotIdentity(Guid SnapshotId, long Revision);
public readonly record struct TopologySelection(TopologySnapshotIdentity Source, int Index);

public sealed record TopologySnapshotItem(TopologySelection Selection, TopAbs_ShapeEnum Kind,
    int Orientation, int? ParentIndex, double? Tolerance);

public enum TopologyFindingKind
{
    Validation, ToleranceOutlier, DisconnectedWire, WireOrdering, EndpointGap, DegenerateEdge,
    WireIntersection, ShellOrientation, DisconnectedShell, SmallAreaFace, StripFace, SingularFace,
    WireGap3d, WireGap2d, SewingFreeEdge, SewingMultipleEdge, SewingContiguousEdge, NotApplicable, RemovedHole
}

/// <summary>Status 3 denotes unavailable measurement. WireGap2d uses UV units and has no scalar length limit.</summary>
public sealed record TopologyFinding(TopologyFindingKind Kind, TopologySelection? Source,
    TopologySelection? Related, int Status, double Value, double Limit);

public sealed record TopologySnapshotMetrics(bool IsValid, int TopologyCount, double MaximumTolerance,
    double? Area, double? Volume, double MaximumEndpointGap);

public sealed record TopologyToleranceDistribution(TopAbs_ShapeEnum Kind, int Count, double Minimum,
    double Maximum, double Mean, IReadOnlyList<TopologySelection> Outliers);

public sealed record TopologyInspectionOptions(double Tolerance = 1e-7, double SmallLength = 1e-4,
    double SmallArea = 1e-8, double ToleranceOutlier = 1e-3);

/// <summary>An independent geometry graph with selections bound to one identity and revision.</summary>
public sealed partial class TopologySnapshot : IDisposable
{
    private readonly TopoDS_Shape shape;
    private readonly TopTools_IndexedMapOfShape members;
    private bool disposed;

    internal TopoDS_Shape Shape { get { ThrowIfDisposed(); return shape; } }
    public TopologySnapshotIdentity Identity { get; }
    public string Fingerprint { get; }
    public string Unit { get; }
    public TopologyInspectionOptions Options { get; }
    public IReadOnlyList<TopologySnapshotItem> Topology { get; }
    public IReadOnlyList<TopologyFinding> Findings { get; }
    public IReadOnlyList<TopologyToleranceDistribution> Tolerances { get; }
    public TopologySnapshotMetrics Metrics { get; }

    private TopologySnapshot(TopoDS_Shape owned, string unit, TopologySnapshotIdentity identity,
        TopologyInspectionOptions options)
    {
        shape = owned;
        Unit = unit;
        Identity = identity;
        Options = options;
        members = new();
        try
        {
            Fingerprint = ComputeFingerprint(owned);
            TopExp.MapShapes(owned, members);
            Topology = ReadTopology();
            (Metrics, Findings) = Inspect();
            Tolerances = Array.AsReadOnly(Topology.Where(item => item.Tolerance.HasValue).GroupBy(item => item.Kind)
                .Select(group => new TopologyToleranceDistribution(group.Key, group.Count(),
                    group.Min(item => item.Tolerance!.Value), group.Max(item => item.Tolerance!.Value),
                    group.Average(item => item.Tolerance!.Value), Array.AsReadOnly(group
                        .Where(item => item.Tolerance > options.ToleranceOutlier)
                        .Select(item => item.Selection).ToArray()))).ToArray());
        }
        catch { members?.Dispose(); throw; }
    }

    public static TopologySnapshot Create(TopoDS_Shape source, string unit = "mm", long revision = 0,
        TopologyInspectionOptions? options = null)
    {
        NativeTopology.RequireShape(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(unit);
        ArgumentOutOfRangeException.ThrowIfNegative(revision);
        options ??= new();
        RequirePositive(options.Tolerance);
        RequirePositive(options.SmallLength);
        RequirePositive(options.SmallArea);
        RequirePositive(options.ToleranceOutlier);
        return Own(NativeShapeCopy.DeepCopy(source), unit, new(Guid.NewGuid(), revision), options);
    }

    internal static TopologySnapshot Own(TopoDS_Shape owned, string unit,
        TopologySnapshotIdentity identity, TopologyInspectionOptions options)
    {
        try { return new(owned, unit, identity, options); }
        catch { owned?.Dispose(); throw; }
    }

    public TopologySelection Select(int index)
    {
        ThrowIfDisposed();
        if ((uint)index >= (uint)Topology.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return new(Identity, index);
    }

    public TopoDS_Shape CopyShape()
    {
        ThrowIfDisposed();
        return NativeShapeCopy.DeepCopy(shape);
    }

    public TopoDS_Shape CopySubshape(TopologySelection selection)
    {
        Validate(selection);
        using var member = members.FindKey(selection.Index + 1);
        return NativeShapeCopy.DeepCopy(member);
    }

    internal void Validate(TopologySelection selection)
    {
        ThrowIfDisposed();
        if (selection.Source != Identity) throw new ArgumentException("Foreign or stale topology selection.", nameof(selection));
        if ((uint)selection.Index >= (uint)Topology.Count) throw new ArgumentOutOfRangeException(nameof(selection));
    }

    public static string ComputeFingerprint(TopoDS_Shape shape)
    {
        NativeTopology.RequireShape(shape);
        string serialized;
        using (var stream = new OCCT_MemoryStream())
        {
            BRepTools.Write(shape, stream, false, false, TopTools_FormatVersion.TopTools_FormatVersion_CURRENT);
            serialized = stream.Text();
        }
        int count = Encoding.UTF8.GetByteCount(serialized);
        if (count > 268435456) throw new ArgumentException("Portable topology identity exceeds the 256 MiB bound.", nameof(shape));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(serialized)));
    }

    private IReadOnlyList<TopologySnapshotItem> ReadTopology()
    {
        int[] parents = Enumerable.Repeat(-1, members.Extent()).ToArray();
        for (int index = 1; index <= members.Extent(); ++index)
        {
            using var parent = members.FindKey(index);
            using var children = new TopoDS_Iterator(parent);
            while (children.More())
            {
                using var child = children.Value();
                int childIndex = members.FindIndex(child);
                if (childIndex > 0 && parents[childIndex - 1] < 0) parents[childIndex - 1] = index - 1;
                children.Next();
            }
        }
        var result = new TopologySnapshotItem[parents.Length];
        for (int index = 0; index < result.Length; ++index)
        {
            using var member = members.FindKey(index + 1);
            bool hasTolerance = member.ShapeType() is TopAbs_ShapeEnum.TopAbs_FACE or TopAbs_ShapeEnum.TopAbs_EDGE or TopAbs_ShapeEnum.TopAbs_VERTEX;
            result[index] = new(new(Identity, index), member.ShapeType(), (int)member.Orientation(),
                parents[index] < 0 ? null : parents[index], hasTolerance ? ReadTolerance(member) : null);
        }
        return Array.AsReadOnly(result);
    }

    private static double ReadTolerance(TopoDS_Shape member)
    {
        switch (member.ShapeType())
        {
            case TopAbs_ShapeEnum.TopAbs_VERTEX:
                using (var vertex = TKBRep.TopoDS_Vertex(member)) return BRep_Tool.Tolerance(vertex);
            case TopAbs_ShapeEnum.TopAbs_EDGE:
                using (var edge = TKBRep.TopoDS_Edge(member)) return BRep_Tool.Tolerance(edge);
            case TopAbs_ShapeEnum.TopAbs_FACE:
                using (var face = TKBRep.TopoDS_Face(member)) return BRep_Tool.Tolerance(face);
            default: return 0;
        }
    }

    private static void RequirePositive(double value)
    {
        if (!double.IsFinite(value) || value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "Inspection thresholds must be finite and positive.");
    }

    internal void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(disposed, this);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        try { members?.Dispose(); }
        finally { shape?.Dispose(); }
        GC.SuppressFinalize(this);
    }
}
