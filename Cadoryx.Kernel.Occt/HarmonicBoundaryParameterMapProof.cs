using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

// Mathematical inputs only. The consumer must obtain every field from the same
// retained native projection owner; these values confer no occurrence authority.
internal sealed record HarmonicNativeParameterMap(double Phase, HarmonicParameterInterval Original,
    HarmonicParameterInterval Native, Interval ExactMappedFirst, Interval ExactMappedLast,
    double EndpointParameterError, double EndpointImageError, double WholeParameterError, double WholeImageError);

internal sealed record HarmonicParameterMapCertificate(bool IsProved, string Reason,
    HarmonicBoundaryCoefficients? OriginalParameterLaw = null,
    double RequiredEndpointParameterError = 0, double RequiredEndpointImageError = 0,
    double RequiredWholeParameterError = 0, double RequiredWholeImageError = 0);

internal static class HarmonicBoundaryParameterMapProof
{
    public static HarmonicBoundaryProjectionCertificate CertifyProjection(HarmonicBoundaryCoefficients original,
        HarmonicBoundaryCoefficients native, HarmonicNativeParameterMap map,
        Vector3d planeOrigin, Vector3d planeNormal, Vector3d direction,
        double tolerance = 1e-7, double minimumAbsNormalDotDirection = 1e-6)
    {
        var mapped = Certify(native, map);
        if (!mapped.IsProved) return new(false, mapped.Reason);
        var coefficients = HarmonicBoundaryProjectionProof.Certify(original, mapped.OriginalParameterLaw!,
            planeOrigin, planeNormal, direction, tolerance, minimumAbsNormalDotDirection);
        if (!coefficients.IsProved) return coefficients;
        try
        {
            var squared = coefficients.WholeParameterSquaredError!.Value;
            var norm = AnalyticDirectionalGraphProof.SquareRoot(new(Math.Max(0, squared.Low), squared.High));
            var error = Interval.Point(norm.High) + Interval.Point(mapped.RequiredWholeImageError);
            var totalSquared = error * error;
            var budget = Interval.Point(tolerance) * Interval.Point(tolerance);
            bool proved = totalSquared.High <= budget.Low;
            return new(proved, proved ? "Complete coefficient and floating parameter-map errors fit the unchanged tolerance."
                : "Coefficient plus whole-domain parameter-map error exceeds the unchanged tolerance.", totalSquared);
        }
        catch (ArithmeticException error) { return new(false, error.Message); }
    }

    // Native ellipse C+X*cos(t)+Y*sin(t), exact t=u-phase. The strictly
    // increasing map is independent of the original edge's topological sense.
    // This bounds the mathematical law and floating subtraction over the whole
    // original interval. Native Geom/libm evaluation and BRep remain unproved.
    public static HarmonicParameterMapCertificate Certify(HarmonicBoundaryCoefficients native,
        HarmonicNativeParameterMap map)
    {
        ArgumentNullException.ThrowIfNull(native);
        ArgumentNullException.ThrowIfNull(map);
        try
        {
            if (!map.Original.IsValid || !map.Native.IsValid || native.Parameter != map.Native ||
                !native.Center.IsValid || !native.Cosine.IsValid || !native.Sine.IsValid ||
                !double.IsFinite(map.Phase) || Math.Abs(map.Phase) > 2 ||
                !map.ExactMappedFirst.IsValid || !map.ExactMappedLast.IsValid ||
                new[] { map.EndpointParameterError, map.EndpointImageError, map.WholeParameterError, map.WholeImageError }
                    .Any(value => !double.IsFinite(value) || value < 0))
                return new(false, "Complete finite native coefficients, parameter ranges and bounded phase are required.");

            var first = Interval.Point(map.Original.First) - Interval.Point(map.Phase);
            var last = Interval.Point(map.Original.Last) - Interval.Point(map.Phase);
            static bool Same(double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b);
            if (!Same(map.Native.First, map.Original.First - map.Phase) ||
                !Same(map.Native.Last, map.Original.Last - map.Phase) ||
                map.ExactMappedFirst.Low > first.Low || map.ExactMappedFirst.High < first.High ||
                map.ExactMappedLast.Low > last.Low || map.ExactMappedLast.High < last.High)
                return new(false, "Native endpoints or retained exact-map bounds differ from u-phase; no wrapping is allowed.");

            double endpoint = Math.Max(Magnitude(Interval.Point(map.Native.First) - first),
                Magnitude(Interval.Point(map.Native.Last) - last));
            // A linear exact map attains its largest magnitude at an endpoint.
            // One upward spacing there bounds round-to-nearest subtraction
            // everywhere, including binade crossings and gradual subnormals.
            double magnitude = Math.Max(Magnitude(first), Magnitude(last));
            double spacing = (Interval.Point(Math.BitIncrement(magnitude)) - Interval.Point(magnitude)).High;
            double whole = Math.BitIncrement(Math.Max(spacing, endpoint));
            double speed = (Interval.Point(NormUpper(native.Cosine)) + Interval.Point(NormUpper(native.Sine))).High;
            double endpointImage = (Interval.Point(endpoint) * Interval.Point(speed)).High;
            double wholeImage = (Interval.Point(whole) * Interval.Point(speed)).High;
            if (map.EndpointParameterError < endpoint || map.EndpointImageError < endpointImage ||
                map.WholeParameterError < whole || map.WholeImageError < wholeImage)
                return new(false, "The retained endpoint or whole-domain parameter/image error bound is understated.");

            var (sine, cosine) = SinCos(map.Phase);
            var a = native.Cosine * cosine - native.Sine * sine;
            var b = native.Cosine * sine + native.Sine * cosine;
            return new(true, "The canonical native ellipse is enclosed on the complete identical original parameter interval.",
                new(native.Center, a, b, map.Original), endpoint, endpointImage, whole, wholeImage);
        }
        catch (ArithmeticException error) { return new(false, error.Message); }
        catch (ArgumentException error) { return new(false, error.Message); }
    }

    // The phase is an exact binary64 observation, not an assumed exact atan2.
    // Taylor bounds certify sin/cos without trusting platform libm accuracy.
    internal static (Interval Sine, Interval Cosine) SinCos(double phase)
    {
        if (!double.IsFinite(phase) || Math.Abs(phase) > 2)
            throw new ArgumentException("The retained phase exceeds the proven Taylor domain.");
        var x = Interval.Point(phase); var square = x * x;
        var sine = x; var cosine = Interval.Point(1); var st = x; var ct = Interval.Point(1);
        static Interval Negative(Interval value) => new(-value.High, -value.Low);
        for (int k = 1; k <= 14; k++)
        {
            st = Negative(st * square) / Interval.Point((2 * k) * (2 * k + 1)); sine += st;
            ct = Negative(ct * square) / Interval.Point((2 * k - 1) * (2 * k)); cosine += ct;
        }
        static double Remainder(int power)
        {
            var value = Interval.Point(1);
            for (int n = 1; n <= power; n++) value = value * Interval.Point(2) / Interval.Point(n);
            return value.High;
        }
        double sr = Remainder(31), cr = Remainder(30);
        return (sine + new Interval(-sr, sr), cosine + new Interval(-cr, cr));
    }

    private static double Magnitude(Interval value) => Math.Max(Math.Abs(value.Low), Math.Abs(value.High));
    private static double NormUpper(AnalyticIntervalVector value) =>
        (Interval.Point(Magnitude(value.X)) + Interval.Point(Magnitude(value.Y)) + Interval.Point(Magnitude(value.Z))).High;
}
