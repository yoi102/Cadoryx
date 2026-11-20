using System.Runtime.CompilerServices;

namespace Cadoryx.NativeOcct.Measurement;

// Value storage mirrors the ten simultaneous divergence-theorem integrals. Do not
// replace machine epsilon with System.Double.Epsilon (the latter is subnormal).
[InlineArray(10)]
internal struct MomentVector
{
    private double _element0;
}

internal struct Moments
{
    internal MomentVector Value;
    internal MomentVector Correction;
    internal MomentVector Error;

    internal void Add(in Moments other, double weight = 1)
    {
        for (int i = 0; i < 10; ++i)
        {
            double term = weight * (other.Value[i] - other.Correction[i]);
            double adjusted = term - Correction[i];
            double next = Value[i] + adjusted;
            Correction[i] = (next - Value[i]) - adjusted;
            Value[i] = next;
            Error[i] += Math.Abs(weight) * other.Error[i];
        }
    }
}

/// <summary>Shared 8/16-point adaptive integration with compensated ten-moment sums.</summary>
internal sealed class MomentQuadrature
{
    private const double MachineEpsilon = 2.22044604925031308085e-16;
    private static readonly double[] X8 = [.18343464249564980494, .52553240991632898582,
        .79666647741362673959, .96028985649753623168];
    private static readonly double[] W8 = [.36268378337836198297, .31370664587788728734,
        .22238103445337447054, .10122853629037625915];
    private static readonly double[] X16 = [.09501250983763744019, .28160355077925891323,
        .45801677765722738634, .61787624440264374845, .75540440835500303390,
        .86563120238783174388, .94457502307323257608, .98940093499164993260];
    private static readonly double[] W16 = [.18945061045506849629, .18260341504492358887,
        .16915651939500253819, .14959598881657673208, .12462897125553387205,
        .09515851168249278481, .06225352393864789286, .02715245941175409485];
    private int _samples, _face, _boundary, _boundaries, _uSpans, _tSpans, _tSpan;

    internal void BeginFace(int index) { _samples = 0; _face = index; }
    internal void BeginBoundary(int index, int count, int uSpans, int tSpans)
    { _samples = 0; _boundary = index; _boundaries = count; _uSpans = uSpans; _tSpans = tSpans; }
    internal void BeginSpan(int index) { _samples = 0; _tSpan = index; }

    private Moments Rule(Func<double, Moments> function, double first, double last,
        bool fine, double tolerance, int depth, bool surfaceRule)
    {
        double middle = first + (last - first) / 2, half = (last - first) / 2;
        double[] xs = fine ? X16 : X8, ws = fine ? W16 : W8;
        Moments result = default;
        MomentVector absolute = default;
        for (int j = 0; j < xs.Length; ++j)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                if (++_samples > 2_000_000)
                    throw new InvalidOperationException(FormattableString.Invariant(
                        $"Adaptive moment inspection exceeded its exact evaluation budget: face={_face}; boundary={_boundary}/{_boundaries}; uSpans={_uSpans}; tSpan={_tSpan}/{_tSpans}; surfaceRule={surfaceRule}; interval={first:R},{last:R}; budget={tolerance:R}; depth={depth}"));
                Moments sample = function(middle + sign * half * xs[j]);
                result.Add(sample, half * ws[j]);
                for (int i = 0; i < 10; ++i)
                    absolute[i] += Math.Abs(half * ws[j] * sample.Value[i]);
            }
        }
        for (int i = 0; i < 10; ++i) result.Error[i] += 16 * MachineEpsilon * absolute[i];
        return result;
    }

    internal Moments Integrate(Func<double, Moments> function, double first, double last,
        double absoluteTolerance, int depth = 0, bool surfaceRule = false)
    {
        if (first == last) return default;
        Moments coarse = Rule(function, first, last, false, absoluteTolerance, depth, surfaceRule);
        Moments fine = Rule(function, first, last, true, absoluteTolerance, depth, surfaceRule);
        bool converged = true;
        for (int i = 0; i < 10; ++i)
        {
            double difference = 4 * Math.Abs(fine.Value[i] - coarse.Value[i]);
            double numericalFloor = 4 * (fine.Error[i] + coarse.Error[i]);
            fine.Error[i] += difference;
            if (!double.IsFinite(fine.Value[i]) || !double.IsFinite(fine.Error[i]))
                throw new InvalidOperationException("Adaptive moment inspection produced a nonfinite integral.");
            // Keep roundoff uncertainty; subdivision cannot remove it. The global
            // mass AND all normalized moments must still meet the requested budget.
            converged &= fine.Error[i] <= absoluteTolerance || difference <= numericalFloor;
        }
        if (converged) return fine;
        double middle = first + (last - first) / 2;
        if (depth == 20 || middle == first || middle == last) return fine;
        Moments result = Integrate(function, first, middle, absoluteTolerance / 2, depth + 1, surfaceRule);
        result.Add(Integrate(function, middle, last, absoluteTolerance / 2, depth + 1, surfaceRule));
        return result;
    }
}
