using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

public enum ScalarLawKind { Constant, Linear, Interpolated, BSpline, Smooth, Composite }
public enum LawDomainPolicy { Reject, Clamp }

public readonly record struct LawDomain(double First, double Last)
{
    internal void Validate()
    {
        if (!double.IsFinite(First) || !double.IsFinite(Last) || First >= Last || !double.IsFinite(Last - First))
            throw new ArgumentOutOfRangeException(nameof(LawDomain), "The domain must be finite and increasing.");
    }
}

public sealed record ScalarLawSample(double Parameter, double Value, double? FirstDerivative, double? SecondDerivative);
public sealed record ScalarLawJoin(double Parameter, double ValueJump, double? FirstDerivativeJump, double? SecondDerivativeJump);
public sealed record ScalarLawSpanDefinition(ScalarLawKind Kind, LawDomain DefinitionDomain, LawDomain ActiveDomain,
    int Degree, double FirstValue, double LastValue, double? FirstDerivative, double? LastDerivative,
    IReadOnlyList<double> Values, IReadOnlyList<double> Parameters, IReadOnlyList<int> Multiplicities);
public sealed record ScalarLawSamplingReport(IReadOnlyList<ScalarLawSample> Samples, double SampledMinimum,
    double SampledMaximum, double ConservativeLowerBound)
{
    public bool HasGlobalPositivityProof => ConservativeLowerBound > 0;
    public bool SamplesArePositive => SampledMinimum > 0;
}

/// <summary>Immutable bounded author data. Native laws are constructed for each evaluation or modeling call.</summary>
public sealed class ScalarLawDefinition
{
    private readonly ScalarLawSpanDefinition[] spans;

    private ScalarLawDefinition(ScalarLawKind kind, LawDomain domain, ScalarLawSpanDefinition[] spans)
    {
        domain.Validate();
        Kind = kind;
        Domain = domain;
        this.spans = spans;
    }

    public ScalarLawKind Kind { get; }
    public LawDomain Domain { get; }
    public IReadOnlyList<ScalarLawSpanDefinition> Spans => Array.AsReadOnly(spans.Select(span => span with
    {
        Values = Array.AsReadOnly(span.Values.ToArray()),
        Parameters = Array.AsReadOnly(span.Parameters.ToArray()),
        Multiplicities = Array.AsReadOnly(span.Multiplicities.ToArray())
    }).ToArray());

    private static ScalarLawDefinition Endpoints(ScalarLawKind kind, LawDomain domain,
        double first, double last, double firstDerivative = 0, double lastDerivative = 0)
    {
        domain.Validate();
        Finite([first, last, firstDerivative, lastDerivative]);
        return new(kind, domain, [new(kind, domain, domain, 0, first, last,
            kind == ScalarLawKind.Smooth ? firstDerivative : null, kind == ScalarLawKind.Smooth ? lastDerivative : null, [], [], [])]);
    }

    public static ScalarLawDefinition Constant(LawDomain domain, double value) => Endpoints(ScalarLawKind.Constant, domain, value, value);
    public static ScalarLawDefinition Linear(LawDomain domain, double first, double last) => Endpoints(ScalarLawKind.Linear, domain, first, last);
    public static ScalarLawDefinition Smooth(LawDomain domain, double first, double last,
        double firstDerivative = 0, double lastDerivative = 0) => Endpoints(ScalarLawKind.Smooth, domain, first, last, firstDerivative, lastDerivative);

    public static ScalarLawDefinition Interpolate(IEnumerable<double> parameters, IEnumerable<double> values,
        double? firstDerivative = null, double? lastDerivative = null)
    {
        double[] x = Copy(parameters), y = Copy(values);
        if (x.Length < 2 || x.Length != y.Length) throw new ArgumentException("Interpolation needs matching parameter/value arrays of length >= 2.");
        Increasing(x);
        Finite(y);
        if (firstDerivative.HasValue != lastDerivative.HasValue) throw new ArgumentException("Specify both endpoint derivatives or neither.");
        Finite([firstDerivative ?? 0, lastDerivative ?? 0]);
        var domain = new LawDomain(x[0], x[^1]);
        domain.Validate();
        return new(ScalarLawKind.Interpolated, domain, [new(ScalarLawKind.Interpolated, domain, domain, 0, 0, 0,
            firstDerivative, lastDerivative, Array.AsReadOnly(y), Array.AsReadOnly(x), [])]);
    }

    public static ScalarLawDefinition BSpline(IEnumerable<double> poles, IEnumerable<double> knots,
        IEnumerable<int> multiplicities, int degree)
    {
        double[] p = Copy(poles), k = Copy(knots);
        int[] m = Copy(multiplicities);
        if (degree is < 1 or > 25 || p.Length < degree + 1 || k.Length < 2 || k.Length != m.Length)
            throw new ArgumentException("Invalid B-spline dimensions or degree.");
        Finite(p);
        Increasing(k);
        for (int index = 0; index < m.Length; ++index)
            if (m[index] < 1 || m[index] > degree + (index == 0 || index == m.Length - 1 ? 1 : 0))
                throw new ArgumentException("Invalid knot multiplicity.");
        if (m.Sum(value => (long)value) != p.Length + degree + 1L) throw new ArgumentException("Invalid multiplicity sum.");
        int start = 0, end = m.Length - 1, sum = m[0];
        while (sum < degree + 1) sum += m[++start];
        sum = m[^1];
        while (sum < degree + 1) sum += m[--end];
        var domain = new LawDomain(k[start], k[end]);
        domain.Validate();
        return new(ScalarLawKind.BSpline, domain, [new(ScalarLawKind.BSpline, domain, domain, degree, 0, 0, null, null,
            Array.AsReadOnly(p), Array.AsReadOnly(k), Array.AsReadOnly(m))]);
    }

    public static ScalarLawDefinition Composite(IEnumerable<ScalarLawDefinition> pieces)
    {
        var copied = Copy(pieces, 256);
        if (copied.Length == 0) throw new ArgumentException("A composite requires at least one span.");
        var result = new List<ScalarLawSpanDefinition>();
        for (int index = 0; index < copied.Length; ++index)
        {
            ArgumentNullException.ThrowIfNull(copied[index]);
            if (index > 0 && copied[index - 1].Domain.Last != copied[index].Domain.First)
                throw new ArgumentException("Piece domains must be exactly consecutive.");
            foreach (var span in copied[index].spans)
            {
                double first = Math.Max(span.ActiveDomain.First, copied[index].Domain.First);
                double last = Math.Min(span.ActiveDomain.Last, copied[index].Domain.Last);
                if (first < last) result.Add(span with { ActiveDomain = new(first, last) });
            }
            if (result.Count > 256) throw new ArgumentException("At most 256 elementary spans are supported.");
        }
        return new(ScalarLawKind.Composite, new(copied[0].Domain.First, copied[^1].Domain.Last), result.ToArray());
    }

    public ScalarLawDefinition Trim(LawDomain domain)
    {
        domain.Validate();
        if (domain.First < Domain.First || domain.Last > Domain.Last) throw new ArgumentOutOfRangeException(nameof(domain));
        return new(Kind, domain, (ScalarLawSpanDefinition[])spans.Clone());
    }

    public ScalarLawDefinition MapDomain(LawDomain domain)
    {
        domain.Validate();
        double ratio = (domain.Last - domain.First) / (Domain.Last - Domain.First);
        if (!double.IsFinite(ratio) || ratio <= 0) throw new ArgumentOutOfRangeException(nameof(domain));
        double Map(double parameter) => domain.First + (parameter - Domain.First) * ratio;
        var mapped = spans.Select(span =>
        {
            var definition = new LawDomain(Map(span.DefinitionDomain.First), Map(span.DefinitionDomain.Last));
            double firstDerivative = (span.FirstDerivative ?? 0) / ratio;
            double lastDerivative = (span.LastDerivative ?? 0) / ratio;
            double[] parameters = span.Parameters.Select(Map).ToArray();
            Finite([definition.First, definition.Last, firstDerivative, lastDerivative]);
            Finite(parameters);
            return span with
            {
                DefinitionDomain = definition,
                ActiveDomain = new(Map(span.ActiveDomain.First), Map(span.ActiveDomain.Last)),
                FirstDerivative = span.FirstDerivative.HasValue ? firstDerivative : null,
                LastDerivative = span.LastDerivative.HasValue ? lastDerivative : null,
                Parameters = Array.AsReadOnly(parameters)
            };
        }).ToArray();
        return new(Kind, domain, mapped);
    }

    public ScalarLawSample Evaluate(double parameter, LawDomainPolicy policy = LawDomainPolicy.Reject)
        => EvaluateMany([parameter], policy).Samples[0];

    public ScalarLawSamplingReport EvaluateMany(IEnumerable<double> parameters, LawDomainPolicy policy = LawDomainPolicy.Reject)
    {
        if (!Enum.IsDefined(policy)) throw new ArgumentOutOfRangeException(nameof(policy));
        double[] input = Copy(parameters);
        if (input.Length == 0) throw new ArgumentException("At least one parameter is required.");
        Finite(input);
        for (int index = 0; index < input.Length; ++index)
        {
            if (policy == LawDomainPolicy.Clamp) input[index] = Math.Clamp(input[index], Domain.First, Domain.Last);
            else if (input[index] < Domain.First || input[index] > Domain.Last) throw new ArgumentOutOfRangeException(nameof(parameters));
        }
        using var law = BuildNative();
        var samples = input.Select(law.Sample).ToArray();
        return new(Array.AsReadOnly(samples), samples.Min(sample => sample.Value), samples.Max(sample => sample.Value), law.LowerBound);
    }

    public ScalarLawSamplingReport Sample(int count = 129)
    {
        if (count is < 2 or > 65536) throw new ArgumentOutOfRangeException(nameof(count));
        return EvaluateMany(Enumerable.Range(0, count).Select(index => index == count - 1 ? Domain.Last
            : Domain.First + (Domain.Last - Domain.First) * (index / (double)(count - 1))));
    }

    public IReadOnlyList<ScalarLawJoin> InspectJoins()
    {
        var joins = new List<ScalarLawJoin>();
        for (int index = 1; index < spans.Length; ++index)
        {
            double parameter = spans[index].ActiveDomain.First;
            if (parameter <= Domain.First || parameter >= Domain.Last) continue;
            var left = new ScalarLawDefinition(spans[index - 1].Kind,
                new(spans[index - 1].ActiveDomain.First, parameter), [spans[index - 1]]).Evaluate(parameter);
            var right = new ScalarLawDefinition(spans[index].Kind,
                new(parameter, spans[index].ActiveDomain.Last), [spans[index]]).Evaluate(parameter);
            joins.Add(new(parameter, right.Value - left.Value,
                right.FirstDerivative - left.FirstDerivative, right.SecondDerivative - left.SecondDerivative));
        }
        return joins.AsReadOnly();
    }

    internal NativeScalarLaw BuildNative()
    {
        if (spans.Sum(span => (long)span.Values.Count + span.Parameters.Count) > 65536 ||
            spans.Sum(span => (long)span.Multiplicities.Count) > 65536)
            throw new ArgumentException("The law exceeds the bounded numeric buffer limit.");
        return NativeScalarLaw.Build(spans, Domain);
    }

    internal static T[] Copy<T>(IEnumerable<T> input, int maximum = 65536)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.TryGetNonEnumeratedCount(out int count) && count > maximum) throw new ArgumentException("Input exceeds the bounded limit.");
        var result = new List<T>();
        foreach (T value in input)
        {
            if (result.Count == maximum) throw new ArgumentException("Input exceeds the bounded limit.");
            result.Add(value);
        }
        return result.ToArray();
    }

    private static void Finite(IEnumerable<double> values)
    {
        if (values.Any(value => !double.IsFinite(value))) throw new ArgumentOutOfRangeException(nameof(values), "Values must be finite.");
    }

    private static void Increasing(double[] values)
    {
        Finite(values);
        for (int index = 1; index < values.Length; ++index)
            if (values[index] <= values[index - 1]) throw new ArgumentException("Parameters must strictly increase.");
    }
}
