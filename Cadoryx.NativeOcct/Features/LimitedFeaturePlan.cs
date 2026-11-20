using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum LimitedFeatureKind { Prism, DraftedPrism, Revolved, Pipe }
public enum LocalFeatureLimit { Extent, Until, FromUntil, UntilEnd, FromEnd, ThroughAll, UntilAndExtent }
public sealed record LocalSlidingConstraint(TopoDS_Shape ProfileEdge, TopoDS_Shape BaseFace);
public sealed record LimitedFeatureOptions
{
    public LimitedFeatureKind Kind { get; init; }
    public LocalFeatureLimit Limit { get; init; }
    public bool AddMaterial { get; init; } = true;
    public bool Modify { get; init; } = true;
    public double Extent { get; init; } = 1;
    public double DraftAngle { get; init; }
    public ModelPoint AxisOrigin { get; init; } = new(0, 0, 0);
    public ModelPoint Direction { get; init; } = new(0, 0, 1);
}

/// <summary>Owns an independent shared input graph. Each execution receives another private geometry copy.</summary>
public sealed partial class LimitedFeaturePlan : IDisposable
{
    private readonly AuthoringInputCopy inputs;
    private readonly SlidingPair[] sliding;
    private readonly int fromInput;
    private readonly int untilInput;
    private readonly int pathInput;
    private bool disposed;

    private LimitedFeaturePlan(AuthoringInputCopy inputs, SlidingPair[] sliding, LimitedFeatureOptions options,
        int fromInput, int untilInput, int pathInput)
    {
        this.inputs = inputs;
        this.sliding = sliding;
        Options = options;
        this.fromInput = fromInput;
        this.untilInput = untilInput;
        this.pathInput = pathInput;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public LimitedFeatureOptions Options { get; }
    public int InputCount => inputs.Inputs.Count;

    public static LimitedFeaturePlan Create(TopoDS_Shape basis, TopoDS_Shape profile, TopoDS_Shape supportFace,
        LimitedFeatureOptions options, TopoDS_Shape? from = null, TopoDS_Shape? until = null,
        TopoDS_Shape? spine = null, IEnumerable<LocalSlidingConstraint>? sliding = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.Kind) || !Enum.IsDefined(options.Limit)) throw new ArgumentOutOfRangeException(nameof(options));
        bool needsUntil = options.Limit is LocalFeatureLimit.Until or LocalFeatureLimit.FromUntil or
            LocalFeatureLimit.FromEnd or LocalFeatureLimit.UntilAndExtent;
        if (needsUntil != (until is not null) || (options.Limit == LocalFeatureLimit.FromUntil) != (from is not null))
            throw new ArgumentException("The selected mode requires exactly its From/Until inputs.");
        if ((options.Kind == LimitedFeatureKind.Pipe) != (spine is not null))
            throw new ArgumentException("Only a pipe feature requires a spine.");
        if (options.Kind == LimitedFeatureKind.Pipe && options.Limit is not
            (LocalFeatureLimit.Extent or LocalFeatureLimit.Until or LocalFeatureLimit.FromUntil))
            throw new ArgumentException("Pipe features support complete-spine, Until and From/Until modes.");
        if (options.Kind == LimitedFeatureKind.Revolved &&
            options.Limit is (LocalFeatureLimit.UntilEnd or LocalFeatureLimit.FromEnd))
            throw new ArgumentException("Prism end modes are not revolved feature modes.");
        if (options.Limit is LocalFeatureLimit.Extent or LocalFeatureLimit.UntilAndExtent)
            Require(double.IsFinite(options.Extent) && options.Extent > 0, "An extent must be finite and positive.");
        if (options.Kind == LimitedFeatureKind.Revolved &&
            options.Limit is (LocalFeatureLimit.Extent or LocalFeatureLimit.UntilAndExtent) && options.Extent > Math.Tau)
            throw new ArgumentOutOfRangeException(nameof(options), "Revolution extent cannot exceed one turn.");
        var source = new List<TopoDS_Shape> { basis, profile, supportFace };
        int Add(TopoDS_Shape? shape)
        {
            if (shape is null) return -1;
            int index = source.Count;
            source.Add(shape);
            return index;
        }
        int fromInput = Add(from), untilInput = Add(until), pathInput = Add(spine);
        var constraints = ScalarLawDefinition.Copy(sliding ?? [], 256);
        var pairs = new SlidingPair[constraints.Length];
        for (int index = 0; index < constraints.Length; ++index)
        {
            ArgumentNullException.ThrowIfNull(constraints[index]);
            pairs[index] = new(Add(constraints[index].ProfileEdge), Add(constraints[index].BaseFace));
        }
        var copied = AuthoringInputCopy.Create(source);
        try { return new(copied, pairs, options, fromInput, untilInput, pathInput); }
        catch { copied?.Dispose(); throw; }
    }

    public TopoDS_Shape CopyInput(int index)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if ((uint)index >= (uint)InputCount) throw new ArgumentOutOfRangeException(nameof(index));
        using var copied = AuthoringInputCopy.Create([inputs.Inputs[index]]);
        return new TopoDS_Shape(copied.Inputs[0]);
    }

    private void ValidateInputs(NativeFeatureInputGraph graph)
    {
        var support = graph.At(2);
        Require(support.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE, "Wrong input topology kind.");
        Require(graph.Topology[0].Contains(support) || graph.Topology[1].Contains(support),
            "The support face must belong to the base or profile.");
        if (fromInput >= 0) graph.At(fromInput);
        if (untilInput >= 0) graph.At(untilInput);
        Require(double.IsFinite(Options.DraftAngle), "Non-finite drafted-prism angle.");
        using var direction = NativeFeatureGeometry.Direction(Options.Direction);
        using var origin = NativeFeatureGeometry.Point(Options.AxisOrigin);
        var seen = new HashSet<(int Edge, int Face)>();
        foreach (var pair in sliding)
        {
            var edge = graph.At(pair.EdgeInput);
            var face = graph.At(pair.FaceInput);
            Require(edge.ShapeType() == TopAbs_ShapeEnum.TopAbs_EDGE && face.ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE,
                "Wrong sliding input topology kind.");
            Require(graph.Topology[1].Contains(edge) && graph.Topology[0].Contains(face),
                "Sliding requires a profile edge and a base face.");
            Require(seen.Add((graph.Index(1, edge), graph.Index(0, face))), "Duplicate sliding constraint.");
        }
        if (Options.Kind == LimitedFeatureKind.DraftedPrism)
        {
            Require(graph.At(1).ShapeType() == TopAbs_ShapeEnum.TopAbs_FACE, "Wrong drafted-prism profile kind.");
            Require(Math.Abs(Options.DraftAngle) < Math.PI / 2, "Invalid drafted-prism angle.");
        }
        if (Options.Kind == LimitedFeatureKind.Pipe)
            Require(graph.At(pathInput).ShapeType() == TopAbs_ShapeEnum.TopAbs_WIRE, "Wrong pipe spine topology kind.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        inputs?.Dispose();
    }

    private readonly record struct SlidingPair(int EdgeInput, int FaceInput);
}
