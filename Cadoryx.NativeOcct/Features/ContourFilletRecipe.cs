using OCCT;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Features;

public enum FilletRepresentation { Rational, QuasiAngular, Polynomial }
public enum FilletContinuity { C0, C1, C2 }
public readonly record struct FilletRadiusSample(double Parameter, double Radius);
public readonly record struct FilletVertexRadius(TopologySelection Vertex, double Radius);

public sealed record ContourFilletOptions
{
    public FilletRepresentation Representation { get; init; }
    public FilletContinuity Continuity { get; init; } = FilletContinuity.C1;
    public double TangentTolerance { get; init; } = 1e-2;
    public double Tolerance3d { get; init; } = 1e-4;
    public double Tolerance2d { get; init; } = 1e-5;
    public double Approximation3d { get; init; } = 1e-4;
    public double Approximation2d { get; init; } = 1e-5;
    public double Deflection { get; init; } = 1e-2;
    public double AngularTolerance { get; init; } = 1e-2;

    internal void Validate()
    {
        if (!Enum.IsDefined(Representation) || !Enum.IsDefined(Continuity)) throw new ArgumentException("Undefined fillet representation or continuity.");
        foreach (double value in new[] { TangentTolerance, Tolerance3d, Tolerance2d, Approximation3d, Approximation2d, Deflection, AngularTolerance })
            NativeContourDiscovery.Positive(value, nameof(ContourFilletOptions));
    }
}

public sealed class FilletContourProgram
{
    private FilletContourProgram(TopologySelection seed, double? radius, ScalarLawDefinition? law,
        FilletRadiusSample[] samples, FilletVertexRadius[] vertices)
    {
        Seed = seed;
        ConstantRadius = radius;
        Law = law;
        Samples = Array.AsReadOnly(samples);
        VertexRadii = Array.AsReadOnly(vertices);
    }

    public TopologySelection Seed { get; }
    public double? ConstantRadius { get; }
    public ScalarLawDefinition? Law { get; }
    public IReadOnlyList<FilletRadiusSample> Samples { get; }
    public IReadOnlyList<FilletVertexRadius> VertexRadii { get; }

    public static FilletContourProgram Constant(TopologySelection seed, double radius)
    {
        NativeContourDiscovery.Positive(radius, nameof(radius));
        return new(seed, radius, null, [], []);
    }

    public static FilletContourProgram FromLaw(TopologySelection seed, ScalarLawDefinition law)
    {
        ArgumentNullException.ThrowIfNull(law);
        if (law.Domain != new LawDomain(0, 1)) throw new ArgumentException("Contour laws use normalized [0,1] parameters.");
        if (!law.Sample().HasGlobalPositivityProof) throw new ArgumentException("The radius law needs a positive conservative control bound.");
        return new(seed, null, law, [], []);
    }

    public static FilletContourProgram Sampled(TopologySelection seed, IEnumerable<FilletRadiusSample> samples)
    {
        var copied = ScalarLawDefinition.Copy(samples);
        if (copied.Length < 2 || copied[0].Parameter != 0 || copied[^1].Parameter != 1)
            throw new ArgumentException("Radius samples must cover the complete [0,1] contour.");
        for (int index = 0; index < copied.Length; ++index)
        {
            NativeContourDiscovery.Positive(copied[index].Radius, nameof(samples));
            if (!double.IsFinite(copied[index].Parameter) || (index > 0 && copied[index].Parameter <= copied[index - 1].Parameter))
                throw new ArgumentException("Radius sample parameters must strictly increase.");
        }
        return new(seed, null, null, copied, []);
    }

    public FilletContourProgram WithVertexRadii(IEnumerable<FilletVertexRadius> vertices)
    {
        var copied = ScalarLawDefinition.Copy(vertices);
        foreach (var vertex in copied) NativeContourDiscovery.Positive(vertex.Radius, nameof(vertices));
        if (copied.Select(vertex => vertex.Vertex).Distinct().Count() != copied.Length) throw new ArgumentException("Duplicate vertex constraints.");
        return new(Seed, ConstantRadius, Law, Samples.ToArray(), copied);
    }
}

public sealed class ContourFilletRecipe
{
    private ContourFilletRecipe(TopologySnapshotIdentity source, string fingerprint, FilletContourProgram[] programs, ContourFilletOptions options)
    {
        Source = source;
        SourceFingerprint = fingerprint;
        Programs = Array.AsReadOnly(programs);
        Options = options;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public TopologySnapshotIdentity Source { get; }
    public string SourceFingerprint { get; }
    public ContourFilletOptions Options { get; }
    public IReadOnlyList<FilletContourProgram> Programs { get; }

    public static ContourFilletRecipe Create(TopologySnapshot source, IEnumerable<FilletContourProgram> programs, ContourFilletOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        options ??= new();
        options.Validate();
        var copied = ScalarLawDefinition.Copy(programs, 256);
        foreach (var program in copied)
        {
            ArgumentNullException.ThrowIfNull(program);
            NativeFeatureHistory.Select(source, program.Seed, TopAbs_ShapeEnum.TopAbs_EDGE);
            foreach (var vertex in program.VertexRadii) NativeFeatureHistory.Select(source, vertex.Vertex, TopAbs_ShapeEnum.TopAbs_VERTEX);
        }
        return new(source.Identity, source.Fingerprint, copied, options);
    }

    public ContourFilletRecipe Replace(TopologySnapshot source, int index, FilletContourProgram program)
    {
        Validate(source);
        if ((uint)index >= (uint)Programs.Count) throw new ArgumentOutOfRangeException(nameof(index));
        var copied = Programs.ToArray();
        copied[index] = program;
        return Create(source, copied, Options);
    }

    public ContourFilletRecipe Remove(TopologySnapshot source, int index)
    {
        Validate(source);
        if ((uint)index >= (uint)Programs.Count) throw new ArgumentOutOfRangeException(nameof(index));
        return Create(source, Programs.Where((_, ordinal) => ordinal != index), Options);
    }

    public LocalFeatureResult Discover(TopologySnapshot source) => Execute(source, 0);
    public LocalFeatureResult Simulate(TopologySnapshot source) => Execute(source, 1);
    public LocalFeatureResult Build(TopologySnapshot source) => Execute(source, 2);

    private void Validate(TopologySnapshot source)
    {
        ArgumentNullException.ThrowIfNull(source);
        source.ThrowIfDisposed();
        if (source.Identity != Source || source.Fingerprint != SourceFingerprint) throw new ArgumentException("Foreign or stale contour source.");
        if (TopologySnapshot.ComputeFingerprint(source.Shape) != SourceFingerprint) throw new InvalidOperationException("The frozen contour source was changed.");
    }

    private LocalFeatureResult Execute(TopologySnapshot source, int action)
    {
        Validate(source);
        if (Programs.Sum(program => (long)program.Samples.Count) > 65536 || Programs.Sum(program => (long)program.VertexRadii.Count) > 65536)
            throw new ArgumentException("Recipe exceeds bounded radius buffers.");
        Options.Validate();
        return NativeContourFillet.Execute(source, Programs, Options, action, Id);
    }
}
