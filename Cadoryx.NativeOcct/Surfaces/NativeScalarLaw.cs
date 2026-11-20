using OCCT;
using static Cadoryx.NativeOcct.Features.NativeFeatureInputGraph;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.NativeOcct.Surfaces;

internal sealed class NativeScalarLaw : IDisposable
{
    private readonly Handle_Law_Function[] spans;
    private readonly double[] ends;

    private NativeScalarLaw(Handle_Law_Function function, Handle_Law_Function[] spans, double[] ends, double lower)
        => (Function, this.spans, this.ends, LowerBound) = (function, spans, ends, lower);

    internal Handle_Law_Function Function { get; }
    internal double LowerBound { get; }

    internal void RequireContinuous(double tolerance)
    {
        for (int index = 1; index < spans.Length; ++index)
            Require(Math.Abs(spans[index - 1].Value(ends[index - 1]) - spans[index].Value(ends[index - 1])) <= tolerance,
                "A swept scale law must be positionally continuous at each composite join.");
    }

    internal static NativeScalarLaw Build(IReadOnlyList<ScalarLawSpanDefinition> definitions, LawDomain domain)
    {
        domain.Validate();
        Require(definitions.Count is >= 1 and <= 256, "Scalar law requires one to 256 spans.");
        Require(domain.First >= definitions[0].ActiveDomain.First && domain.Last <= definitions[^1].ActiveDomain.Last,
            "The active domain lies outside the law definition.");
        foreach (var definition in definitions)
            foreach (double value in definition.Values.Concat(definition.Parameters))
                Require(double.IsFinite(value), "Law data must be finite.");
        var spans = new List<Handle_Law_Function>();
        var ends = new List<double>();
        Handle_Law_Function? function = null;
        try
        {
            using var composite = Handle_Law_Composite.Create(domain.First, domain.Last, 1e-12);
            using var laws = new NCollection_List_opencascade__handle_Law_Function();
            double lower = double.PositiveInfinity;
            for (int index = 0; index < definitions.Count; ++index)
            {
                var definition = definitions[index];
                var active = definition.ActiveDomain;
                Require(double.IsFinite(active.First) && double.IsFinite(active.Last) && active.First < active.Last &&
                    active.First >= definition.DefinitionDomain.First && active.Last <= definition.DefinitionDomain.Last,
                    "Invalid active elementary law domain.");
                if (index > 0) Require(active.First == definitions[index - 1].ActiveDomain.Last,
                    "Composite law domains must cover consecutive non-overlapping spans.");
                using var elementary = BuildSpan(definition, out double spanLower);
                if (active.Last <= domain.First || active.First >= domain.Last) continue;
                double first = Math.Max(active.First, domain.First), last = Math.Min(active.Last, domain.Last);
                var trimmed = elementary.Trim(first, last, 1e-12);
                try { spans.Add(trimmed); }
                catch { trimmed?.Dispose(); throw; }
                ends.Add(last);
                lower = Math.Min(lower, spanLower);
                using var appended = laws.Append(trimmed);
            }
            Require(spans.Count > 0, "No active scalar-law spans remain.");
            composite.SetChangeLaws(laws);
            function = spans.Count == 1 ? spans[0].Share() : composite.Share().AsLaw_Function();
            return new(function, spans.ToArray(), ends.ToArray(), lower);
        }
        catch
        {
            function?.Dispose();
            foreach (var span in spans) span?.Dispose();
            throw;
        }
    }

    private static Handle_Law_Function BuildSpan(ScalarLawSpanDefinition definition, out double lower)
    {
        Require(definition.Kind is >= ScalarLawKind.Constant and <= ScalarLawKind.Smooth, "Unknown elementary law kind.");
        definition.DefinitionDomain.Validate();
        double first = definition.DefinitionDomain.First, last = definition.DefinitionDomain.Last;
        double firstDerivative = definition.FirstDerivative ?? 0, lastDerivative = definition.LastDerivative ?? 0;
        foreach (double value in new[] { definition.FirstValue, definition.LastValue, firstDerivative, lastDerivative })
            Require(double.IsFinite(value), "Law coefficients must be finite.");
        if (definition.Kind == ScalarLawKind.Constant)
        {
            using var law = Handle_Law_Constant.Create();
            law.Set(definition.FirstValue, first, last);
            lower = definition.FirstValue;
            return law.Share().AsLaw_Function();
        }
        if (definition.Kind == ScalarLawKind.Linear)
        {
            using var law = Handle_Law_Linear.Create();
            law.Set(first, definition.FirstValue, last, definition.LastValue);
            lower = Math.Min(definition.FirstValue, definition.LastValue);
            return law.Share().AsLaw_Function();
        }
        using var spline = BuildSpline(definition);
        using var curve = spline.Curve();
        Require(!curve.IsNull(), "Law construction produced no B-spline.");
        lower = double.PositiveInfinity;
        for (int index = 1; index <= curve.NbPoles(); ++index)
        {
            double value = curve.Pole(index);
            Require(double.IsFinite(value), "Law interpolation produced a non-finite control pole.");
            lower = Math.Min(lower, value);
        }
        return spline.Share().AsLaw_Function();
    }

    private static Handle_Law_BSpFunc BuildSpline(ScalarLawSpanDefinition definition)
    {
        double first = definition.DefinitionDomain.First, last = definition.DefinitionDomain.Last;
        if (definition.Kind == ScalarLawKind.Interpolated)
        {
            Require(definition.Values.Count >= 2 && definition.Values.Count == definition.Parameters.Count,
                "Interpolation requires matching parameters and values.");
            using var points = new NCollection_Array1_gp_Pnt2d(1, definition.Values.Count);
            for (int index = 0; index < definition.Values.Count; ++index)
            {
                double parameter = definition.Parameters[index];
                if (index > 0) Require(parameter > definition.Parameters[index - 1], "Law parameters must strictly increase.");
                using var point = new gp_Pnt2d(parameter, definition.Values[index]);
                points.SetValue(index + 1, point);
            }
            Require(definition.Parameters[0] == first && definition.Parameters[^1] == last,
                "Interpolation endpoints must equal the definition domain.");
            using var interpolation = Handle_Law_Interpol.Create();
            if (definition.FirstDerivative.HasValue)
                interpolation.Set(points, definition.FirstDerivative.Value, definition.LastDerivative!.Value, false);
            else interpolation.Set(points, false);
            return interpolation.Share().AsLaw_BSpFunc();
        }
        if (definition.Kind == ScalarLawKind.BSpline)
        {
            Require(definition.Degree is >= 1 and <= 25 && definition.Values.Count >= definition.Degree + 1 && definition.Parameters.Count >= 2 &&
                definition.Multiplicities.Count == definition.Parameters.Count, "Invalid scalar B-spline dimensions or degree.");
            using var poles = new NCollection_Array1_double(1, definition.Values.Count);
            using var knots = new NCollection_Array1_double(1, definition.Parameters.Count);
            using var multiplicities = new NCollection_Array1_int(1, definition.Parameters.Count);
            for (int index = 0; index < definition.Values.Count; ++index) poles.SetValue(index + 1, definition.Values[index]);
            long sum = 0;
            for (int index = 0; index < definition.Parameters.Count; ++index)
            {
                double knot = definition.Parameters[index];
                if (index > 0) Require(knot > definition.Parameters[index - 1], "Scalar B-spline knots must strictly increase.");
                knots.SetValue(index + 1, knot);
                int multiplicity = definition.Multiplicities[index];
                Require(multiplicity >= 1 && multiplicity <= definition.Degree +
                    (index == 0 || index == definition.Parameters.Count - 1 ? 1 : 0), "Invalid knot multiplicity.");
                multiplicities.SetValue(index + 1, multiplicity);
                sum += multiplicity;
            }
            Require(sum == (long)definition.Values.Count + definition.Degree + 1, "Scalar B-spline multiplicity sum is inconsistent.");
            using var curve = Handle_Law_BSpline.Create(poles, knots, multiplicities, definition.Degree, false);
            Require(first == curve.FirstParameter() && last == curve.LastParameter(),
                "Scalar B-spline definition domain differs from its active knots.");
            return Handle_Law_BSpFunc.Create(curve, first, last);
        }
        using var smooth = Handle_Law_S.Create();
        smooth.Set(first, definition.FirstValue, definition.FirstDerivative ?? 0, last, definition.LastValue, definition.LastDerivative ?? 0);
        return smooth.Share().AsLaw_BSpFunc();
    }

    internal ScalarLawSample Sample(double parameter)
    {
        int index = 0;
        while (index + 1 < spans.Length && parameter >= ends[index]) ++index;
        double value = spans[index].Value(parameter), first = 0, second = 0;
        int defined;
        try
        {
            spans[index].D2(parameter, ref value, ref first, ref second);
            defined = 3;
        }
        catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true)
        {
            try { spans[index].D1(parameter, ref value, ref first); defined = 1; }
            catch (Exception derivativeError) when (derivativeError.Data["OCCT.Native.StandardFailure"] is true) { defined = 0; }
        }
        for (int order = 1; order <= 2; ++order)
        {
            var continuity = order == 1 ? GeomAbs_Shape.GeomAbs_C1 : GeomAbs_Shape.GeomAbs_C2;
            int intervals = spans[index].NbIntervals(continuity);
            Require(intervals is >= 1 and <= 65536, "Law continuity interval count exceeds the limit.");
            using var breaks = new NCollection_Array1_double(1, intervals + 1);
            spans[index].Intervals(breaks, continuity);
            for (int interval = 2; interval <= intervals; ++interval)
                if (parameter == breaks.Value(interval)) defined &= order == 1 ? 0 : 1;
        }
        if (index > 0 && parameter == ends[index - 1])
        {
            double leftValue = 0, leftFirst = 0, leftSecond = 0;
            try
            {
                spans[index - 1].D2(parameter, ref leftValue, ref leftFirst, ref leftSecond);
                if (Math.Abs(leftValue - value) > 1e-10 || Math.Abs(leftFirst - first) > 1e-10) defined = 0;
                else if (Math.Abs(leftSecond - second) > 1e-10) defined &= 1;
            }
            catch (Exception error) when (error.Data["OCCT.Native.StandardFailure"] is true) { defined = 0; }
        }
        Require(double.IsFinite(value), "Law evaluation is not finite.");
        if (!double.IsFinite(first)) defined = 0;
        if (!double.IsFinite(second)) defined &= 1;
        return new(parameter, value, (defined & 1) != 0 ? first : null, (defined & 2) != 0 ? second : null);
    }

    public void Dispose()
    {
        try { Function.Dispose(); }
        finally { foreach (var span in spans) span?.Dispose(); }
    }
}
