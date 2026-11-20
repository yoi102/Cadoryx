using Cadoryx.Db;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal readonly record struct HarmonicParameterInterval(double First, double Last)
{
    public bool IsValid => double.IsFinite(First) && double.IsFinite(Last) && First < Last;
}

// The mathematical law is C + A*cos(u) + B*sin(u) on exactly this original u.
// This is not permission to fit a conic, unwrap a seam, change its phase, or
// assume a native copied/projected evaluator has this law. Its retained owner
// and actual evaluator/parameter binding remain separate obligations.
internal sealed record HarmonicBoundaryCoefficients(AnalyticIntervalVector Center,
    AnalyticIntervalVector Cosine, AnalyticIntervalVector Sine, HarmonicParameterInterval Parameter);

internal sealed record HarmonicBoundaryProjectionCertificate(bool IsProved, string Reason,
    Interval? WholeParameterSquaredError = null);
internal sealed record HarmonicBoundaryRegularityCertificate(bool IsProved, string Reason, Interval? GramDeterminant = null);

internal static class HarmonicBoundaryProjectionProof
{
    // Independent vectors imply that -A*sin(u)+B*cos(u) never vanishes. This
    // does not establish one traversal, seam/trim handling or native validity.
    public static HarmonicBoundaryRegularityCertificate CertifyRegularity(HarmonicBoundaryCoefficients curve)
    {
        ArgumentNullException.ThrowIfNull(curve);
        if (!curve.Parameter.IsValid || !curve.Center.IsValid || !curve.Cosine.IsValid || !curve.Sine.IsValid)
            return new(false, "Complete finite harmonic coefficients are required.");
        try
        {
            var aa = AnalyticIntervalVector.Dot(curve.Cosine, curve.Cosine);
            var ab = AnalyticIntervalVector.Dot(curve.Cosine, curve.Sine);
            var bb = AnalyticIntervalVector.Dot(curve.Sine, curve.Sine);
            var determinant = aa * bb - ab * ab;
            bool proved = aa.Low > 0 && bb.Low > 0 && determinant.Low > 0;
            return new(proved, proved ? "The whole harmonic derivative is nonzero; traversal and trim obligations remain."
                : "The projected harmonic basis may be rank deficient or unresolved.", determinant);
        }
        catch (ArithmeticException error) { return new(false, error.Message); }
    }

    public static HarmonicBoundaryCoefficients FromOriginalLocal(Vector3d center, Vector3d x, Vector3d y,
        double majorRadius, double minorRadius, HarmonicParameterInterval parameter, BoundaryStoredTransform combined)
    {
        if (!parameter.IsValid || !double.IsFinite(majorRadius) || !double.IsFinite(minorRadius) ||
            minorRadius <= 0 || majorRadius < minorRadius)
            throw new ArgumentException("The actual original positive conic radii and finite parameter interval are required.");
        AnalyticIntervalVector Transform(AnalyticIntervalVector vector, bool displacement)
        {
            var values = ProjectedBoundaryCoefficientProof.TransformStoredBounds([vector.X, vector.Y, vector.Z], combined, displacement);
            return new(values[0], values[1], values[2]);
        }
        return new(Transform(AnalyticIntervalVector.Point(center), false),
            Transform(AnalyticIntervalVector.Point(x) * Interval.Point(majorRadius), true),
            Transform(AnalyticIntervalVector.Point(y) * Interval.Point(minorRadius), true), parameter);
    }

    // This proves the entire declared harmonic law, not samples of it. Native
    // Circle/Ellipse getters, rounding/evaluator semantics, trim occurrences,
    // complete material and source immutability must be bound before admission.
    public static HarmonicBoundaryProjectionCertificate Certify(HarmonicBoundaryCoefficients original,
        HarmonicBoundaryCoefficients projected, Vector3d planeOrigin, Vector3d planeNormal, Vector3d direction,
        double tolerance = 1e-7, double minimumAbsNormalDotDirection = 1e-6)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(projected);
        try
        {
            if (!original.Parameter.IsValid || original.Parameter != projected.Parameter ||
                !original.Center.IsValid || !original.Cosine.IsValid || !original.Sine.IsValid ||
                !projected.Center.IsValid || !projected.Cosine.IsValid || !projected.Sine.IsValid ||
                !double.IsFinite(tolerance) || tolerance <= 0 || tolerance > 1 ||
                !double.IsFinite(minimumAbsNormalDotDirection) || minimumAbsNormalDotDirection <= 0 || minimumAbsNormalDotDirection > 1)
                return new(false, "Complete finite harmonic coefficients on the identical original parameter interval are required.");
            var o = AnalyticIntervalVector.Point(planeOrigin);
            var n = AnalyticIntervalVector.Point(planeNormal);
            var d = AnalyticIntervalVector.Point(direction);
            var denominator = AnalyticIntervalVector.Dot(n, d);
            var normalSquared = AnalyticIntervalVector.Dot(n, n);
            var directionSquared = AnalyticIntervalVector.Dot(d, d);
            if (normalSquared.Low <= 0 || directionSquared.Low <= 0 || denominator.Low <= 0 && denominator.High >= 0)
                return new(false, "The actual directional projection is zero, tangent or unresolved.");
            double minimumDot = denominator.Low > 0 ? denominator.Low : -denominator.High;
            var lowerDotSquared = Interval.Point(minimumDot) * Interval.Point(minimumDot);
            var required = Interval.Point(minimumAbsNormalDotDirection) * Interval.Point(minimumAbsNormalDotDirection) *
                normalSquared * directionSquared;
            if (lowerDotSquared.Low < required.High)
                return new(false, "The unchanged normalized directional conditioning threshold is unproved.");
            AnalyticIntervalVector Project(AnalyticIntervalVector value, bool point) =>
                value - d * (AnalyticIntervalVector.Dot(point ? value - o : value, n) / denominator);
            var c = Project(original.Center, true) - projected.Center;
            var a = Project(original.Cosine, false) - projected.Cosine;
            var b = Project(original.Sine, false) - projected.Sine;
            static double Magnitude(Interval value) => Math.Max(Math.Abs(value.Low), Math.Abs(value.High));
            Interval squared = Interval.Point(0);
            foreach (var axis in new[] { (c.X, a.X, b.X), (c.Y, a.Y, b.Y), (c.Z, a.Z, b.Z) })
            {
                // |cos u|, |sin u| <= 1 for every u. All three coefficient
                // errors contribute, including ones invisible at endpoints.
                var bound = Interval.Point(Magnitude(axis.Item1)) + Interval.Point(Magnitude(axis.Item2)) +
                    Interval.Point(Magnitude(axis.Item3));
                squared += Interval.Point(bound.High) * Interval.Point(bound.High);
            }
            var budget = Interval.Point(tolerance) * Interval.Point(tolerance);
            bool proved = squared.High <= budget.Low;
            return new(proved, proved ? "All harmonic coefficient errors bound the complete original parameter interval."
                : "Whole-parameter harmonic projection error exceeds the unchanged tolerance.", squared);
        }
        catch (ArgumentException error) { return new(false, error.Message); }
        catch (ArithmeticException error) { return new(false, error.Message); }
    }
}
