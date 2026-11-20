using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum DraftPropagation { SelectedFaceOnly, NativeTangentChain }
public sealed record FaceDraftProgram(TopologySelection Face, double Angle, ModelPoint PullDirection,
    ModelPoint NeutralPlaneOrigin, ModelPoint NeutralPlaneNormal, DraftPropagation Propagation = DraftPropagation.NativeTangentChain);

public sealed class FaceDraftRecipe
{
    private FaceDraftRecipe(TopologySnapshot source, FaceDraftProgram[] programs)
    {
        Source = source.Identity;
        SourceFingerprint = source.Fingerprint;
        Programs = Array.AsReadOnly(programs);
    }

    public Guid Id { get; } = Guid.NewGuid();
    public TopologySnapshotIdentity Source { get; }
    public string SourceFingerprint { get; }
    public IReadOnlyList<FaceDraftProgram> Programs { get; }

    public static FaceDraftRecipe Create(TopologySnapshot source, IEnumerable<FaceDraftProgram> programs)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        var copied = ScalarLawDefinition.Copy(programs, 256);
        if (copied.Length == 0) throw new ArgumentException("At least one draft face is required.");
        foreach (var program in copied)
        {
            ArgumentNullException.ThrowIfNull(program);
            NativeFeatureHistory.Select(source, program.Face, TopAbs_ShapeEnum.TopAbs_FACE);
            if (!Enum.IsDefined(program.Propagation) || !double.IsFinite(program.Angle) || Math.Abs(program.Angle) <= 1e-4 || Math.Abs(program.Angle) >= Math.PI / 2)
                throw new ArgumentOutOfRangeException(nameof(programs), "Draft angles must exceed the kernel no-op threshold and remain below pi/2.");
        }
        return new(source, copied);
    }

    public LocalFeatureResult Preflight(TopologySnapshot source) => Execute(source, false);
    public LocalFeatureResult Build(TopologySnapshot source) => Execute(source, true);

    private LocalFeatureResult Execute(TopologySnapshot source, bool build)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        if (source.Identity != Source || TopologySnapshot.ComputeFingerprint(source.Shape) != SourceFingerprint)
            throw new ArgumentException("Foreign, changed or stale draft source.");
        using var graph = new NativeFeatureInputGraph([source.Shape]);
        using var result = new NativeFeatureResultBuilder(LocalFeatureOperation.FaceDraft);
        var affected = new HashSet<int>();
        foreach (var program in Programs)
        {
            using var face = graph.Subshape(0, program.Face.Index, TopAbs_ShapeEnum.TopAbs_FACE);
            using var direction = NativeFeatureGeometry.Direction(program.PullDirection);
            using var origin = NativeFeatureGeometry.Point(program.NeutralPlaneOrigin);
            using var normal = NativeFeatureGeometry.Direction(program.NeutralPlaneNormal);
        }
        try
        {
            for (int index = 0; index < Programs.Count; ++index)
            {
                var program = Programs[index];
                using var selected = graph.Subshape(0, program.Face.Index, TopAbs_ShapeEnum.TopAbs_FACE);
                using var face = TopoDSFunctions.Face(selected);
                using var direction = NativeFeatureGeometry.Direction(program.PullDirection);
                using var origin = NativeFeatureGeometry.Point(program.NeutralPlaneOrigin);
                using var normal = NativeFeatureGeometry.Direction(program.NeutralPlaneNormal);
                using var plane = new gp_Pln(origin, normal);
                using var probe = new BRepOffsetAPI_DraftAngle(graph.At(0));
                probe.Add(face, direction, program.Angle, plane, true);
                if (!probe.AddDone())
                {
                    Failure(probe, graph, result, index);
                    return result.Publish(Id, Source, SourceFingerprint);
                }
                probe.Build();
                if (!probe.IsDone())
                {
                    Failure(probe, graph, result, index);
                    return result.Publish(Id, Source, SourceFingerprint);
                }
                using var connected = probe.ConnectedFaces(face);
                Require(connected.Size() <= 1000000, "Draft propagation list exceeds the bounded limit.");
                if (connected.IsEmpty())
                {
                    using var appended = connected.Append(face);
                }
                for (int ordinal = 1; ordinal <= connected.Size(); ++ordinal)
                {
                    using var member = connected.Value(ordinal);
                    int sourceIndex = graph.Index(0, member);
                    Require(sourceIndex >= 0, "Draft propagation escaped the source correspondence.");
                    Require(program.Propagation != DraftPropagation.SelectedFaceOnly || sourceIndex == program.Face.Index,
                        "Draft would propagate beyond the explicitly selected face.");
                    Require(affected.Add(sourceIndex), "Per-face draft programs overlap through tangent propagation.");
                    result.Add(member, LocalFeatureHistoryKind.AffectedFace, 0, sourceIndex, index, TopAbs_ShapeEnum.TopAbs_FACE);
                }
            }
            using var algorithm = new BRepOffsetAPI_DraftAngle(graph.At(0));
            for (int index = 0; index < Programs.Count; ++index)
            {
                var program = Programs[index];
                using var selected = graph.Subshape(0, program.Face.Index, TopAbs_ShapeEnum.TopAbs_FACE);
                using var face = TopoDSFunctions.Face(selected);
                using var direction = NativeFeatureGeometry.Direction(program.PullDirection);
                using var origin = NativeFeatureGeometry.Point(program.NeutralPlaneOrigin);
                using var normal = NativeFeatureGeometry.Direction(program.NeutralPlaneNormal);
                using var plane = new gp_Pln(origin, normal);
                algorithm.Add(face, direction, program.Angle, plane, true);
                if (!algorithm.AddDone())
                {
                    Failure(algorithm, graph, result, index);
                    return result.Publish(Id, Source, SourceFingerprint);
                }
            }
            using (var modified = algorithm.ModifiedFaces())
            {
                Require(modified.Size() <= 1000000, "Effective draft face list exceeds the bounded limit.");
                for (int ordinal = 1; ordinal <= modified.Size(); ++ordinal)
                {
                    using var face = modified.Value(ordinal);
                    Require(affected.Contains(graph.Index(0, face)), "Effective draft faces exceed the preflight acceptance set.");
                }
            }
            result.Ready = true;
            if (build)
            {
                algorithm.Build();
                result.Done = algorithm.IsDone();
                if (result.Done)
                {
                    using var shape = algorithm.Shape();
                    result.SetShape(shape);
                    NativeFeatureHistory.Capture(algorithm, graph, result);
                    result.Message = "Per-face draft built with verified tangent-propagation correspondence.";
                }
                else Failure(algorithm, graph, result, -1);
            }
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { result.Fail(error.Message); }
        return result.Publish(Id, Source, SourceFingerprint);
    }

    private void Failure(BRepOffsetAPI_DraftAngle algorithm, NativeFeatureInputGraph graph, NativeFeatureResultBuilder result, int program)
    {
        using var problem = algorithm.ProblematicShape();
        int status = (int)algorithm.Status();
        int index = graph.Index(0, problem);
        result.Faults.Add(new(LocalFeatureFaultKind.DraftFace, program < 0 ? null : program,
            index < 0 ? null : new(Source, index), status));
        result.Add(problem, LocalFeatureHistoryKind.ProblemShape, 0, index, program, problem.IsNull() ? null : problem.ShapeType());
        result.Fail("Draft addition/build failed; the problematic shape and SDK status are preserved.", status);
    }
}
