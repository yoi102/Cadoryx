using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum ContourChamferMode { Classic, ConstantThroat, ConstantThroatPenetration }
public enum ChamferDimensions { Symmetric, TwoDistances, DistanceAngle }
public sealed record ChamferContourProgram(TopologySelection Seed, TopologySelection SupportFace,
    ChamferDimensions Dimensions, double First, double Second = 0);

public sealed class ContourChamferRecipe
{
    private ContourChamferRecipe(TopologySnapshot source, ChamferContourProgram[] programs, ContourChamferMode mode)
    {
        Source = source.Identity;
        SourceFingerprint = source.Fingerprint;
        Programs = Array.AsReadOnly(programs);
        Mode = mode;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public TopologySnapshotIdentity Source { get; }
    public string SourceFingerprint { get; }
    public ContourChamferMode Mode { get; }
    public IReadOnlyList<ChamferContourProgram> Programs { get; }

    public static ContourChamferRecipe Create(TopologySnapshot source, IEnumerable<ChamferContourProgram> programs,
        ContourChamferMode mode = ContourChamferMode.Classic)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var copied = ScalarLawDefinition.Copy(programs, 256);
        foreach (var program in copied)
        {
            ArgumentNullException.ThrowIfNull(program);
            NativeFeatureHistory.Select(source, program.Seed, TopAbs_ShapeEnum.TopAbs_EDGE);
            NativeFeatureHistory.Select(source, program.SupportFace, TopAbs_ShapeEnum.TopAbs_FACE);
            NativeContourDiscovery.Positive(program.First, nameof(programs));
            if (!Enum.IsDefined(program.Dimensions)) throw new ArgumentOutOfRangeException(nameof(programs));
            if (mode == ContourChamferMode.ConstantThroat && program.Dimensions != ChamferDimensions.Symmetric ||
                mode == ContourChamferMode.ConstantThroatPenetration && program.Dimensions != ChamferDimensions.TwoDistances)
                throw new ArgumentException("Throat and penetration use their distinct dimension programs.");
            if (program.Dimensions != ChamferDimensions.Symmetric) NativeContourDiscovery.Positive(program.Second, nameof(programs));
            if (program.Dimensions == ChamferDimensions.DistanceAngle && program.Second >= Math.PI / 2)
                throw new ArgumentOutOfRangeException(nameof(programs));
        }
        return new(source, copied, mode);
    }

    public ContourChamferRecipe Replace(TopologySnapshot source, int index, ChamferContourProgram program)
    {
        Validate(source);
        if ((uint)index >= (uint)Programs.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var copied = Programs.ToArray();
        copied[index] = program;
        return Create(source, copied, Mode);
    }

    public ContourChamferRecipe Remove(TopologySnapshot source, int index)
    {
        Validate(source);
        if ((uint)index >= (uint)Programs.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return Create(source, Programs.Where((_, ordinal) => ordinal != index), Mode);
    }

    public LocalFeatureResult Discover(TopologySnapshot source) => Execute(source, false);
    public LocalFeatureResult Build(TopologySnapshot source) => Execute(source, true);

    private void Validate(TopologySnapshot source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        if (source.Identity != Source || TopologySnapshot.ComputeFingerprint(source.Shape) != SourceFingerprint)
            throw new ArgumentException("Foreign, changed or stale chamfer source.");
    }

    private LocalFeatureResult Execute(TopologySnapshot source, bool build)
    {
        Validate(source);
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.Chamfer);
        using var algorithm = new BRepFilletAPI_MakeChamfer(graph.At(0));
        algorithm.SetMode((ChFiDS_ChamfMode)Mode);
        foreach (var program in Programs)
        {
            using var selectedEdge = graph.Subshape(0, program.Seed.Index, TopAbs_ShapeEnum.TopAbs_EDGE);
            using var selectedFace = graph.Subshape(0, program.SupportFace.Index, TopAbs_ShapeEnum.TopAbs_FACE);
            using var edge = TopoDSFunctions.Edge(selectedEdge);
            using var face = TopoDSFunctions.Face(selectedFace);
            using var members = new NCollection_IndexedMap_TopoDS_Shape_TopTools_ShapeMapHasher();
            TopExp.MapShapes(face, members);
            Require(members.Contains(edge), "The chamfer support face must contain its seed edge.");
            Require(algorithm.Contour(edge) == 0, "Conflicting chamfer programs on one tangent contour.");
            switch (program.Dimensions)
            {
                case ChamferDimensions.Symmetric:
                    algorithm.Add(program.First, edge);
                    break;
                case ChamferDimensions.TwoDistances:
                    algorithm.Add(program.First, program.Second, edge, face);
                    break;
                case ChamferDimensions.DistanceAngle:
                    algorithm.AddDA(program.First, program.Second, edge, face);
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(Programs));
            }
            Require(algorithm.Contour(edge) > 0, "The seed is not an eligible chamfer contour.");
        }
        NativeContourDiscovery.Copy(algorithm, graph, Programs.Select(program => program.Seed.Index).ToArray(), source.Identity, result);
        result.Ready = true;
        try
        {
            if (build)
            {
                if (Programs.Count == 0)
                {
                    result.SetShape(graph.At(0));
                    result.Done = true;
                }
                else
                {
                    algorithm.Build();
                    result.Done = algorithm.IsDone();
                    if (result.Done)
                    {
                        using var shape = algorithm.Shape();
                        result.SetShape(shape);
                        NativeFeatureHistory.Capture(algorithm, graph, result);
                        result.Message = "Chamfer uses the explicit support and OCCT dimension mode.";
                    }
                    else result.Fail("The chamfer dimensions failed on this source.");
                }
            }
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { result.Fail(error.Message); }
        return result.Publish(Id, Source, SourceFingerprint);
    }
}
