namespace Cadoryx.Kernel.Occt.SurfaceProof;

// These are coordinates in a fixed linear projection perpendicular to the
// extrusion direction. Binding native surface coefficients to this projection,
// finite trimming, and the constructed BRep remain separate obligations.
internal readonly record struct ProjectedPole(double X, double Y, double Weight = 1,
    Interval? XBounds = null, Interval? YBounds = null);
internal sealed record TensorProjection(int UCount, int VCount, int UDegree, int VDegree,
    IReadOnlyList<double> UKnots, IReadOnlyList<double> VKnots, IReadOnlyList<ProjectedPole> Poles,
    bool UPeriodic = false, bool VPeriodic = false);

internal readonly record struct Interval(double Low, double High)
{
    public bool IsValid => double.IsFinite(Low) && double.IsFinite(High) && Low <= High;
    public static Interval Point(double value) => Make(value, value);
    private static Interval Make(double low, double high)
    {
        if (!double.IsFinite(low) || !double.IsFinite(high) || low > high)
            throw new ArithmeticException("Finite interval bounds could not be established.");
        return new(low, high);
    }
    private static Interval Rounded(double low, double high) => Make(Math.BitDecrement(low), Math.BitIncrement(high));
    public static Interval Hull(IEnumerable<Interval> values)
    {
        var copied = values.ToArray();
        if (copied.Length == 0) throw new ArgumentException("Empty coefficient hull.");
        return Make(copied.Min(value => value.Low), copied.Max(value => value.High));
    }
    public static Interval operator +(Interval a, Interval b) => Rounded(a.Low + b.Low, a.High + b.High);
    public static Interval operator -(Interval a, Interval b) => Rounded(a.Low - b.High, a.High - b.Low);
    public static Interval operator *(Interval a, Interval b)
    {
        double[] products = [a.Low * b.Low, a.Low * b.High, a.High * b.Low, a.High * b.High];
        if (products.Any(value => !double.IsFinite(value))) throw new ArithmeticException("Coefficient product overflow.");
        return Rounded(products.Min(), products.Max());
    }
    public static Interval operator /(Interval a, Interval b)
    {
        if (b.Low <= 0 && b.High >= 0) throw new ArithmeticException("Divisor includes zero.");
        double first = 1 / b.Low, second = 1 / b.High;
        return a * Rounded(Math.Min(first, second), Math.Max(first, second));
    }
}

internal sealed record ProjectionCertificate(bool IsProved, string Reason,
    Interval? XDerivativeU = null, Interval? XDerivativeV = null,
    Interval? YDerivativeU = null, Interval? YDerivativeV = null,
    Interval? SymmetricDeterminant = null);

internal static class SurfaceProjectionProof
{
    // A constant invertible change of projected coordinates does not change
    // injectivity. Strong monotonicity on the entire convex basis rectangle
    // proves that every directional line meets its surface at most once.
    // This does not prove that the selected trimmed face covers a start profile.
    public static ProjectionCertificate Certify(TensorProjection surface)
    {
        try { return CertifyCore(surface); }
        catch (ArgumentException error) { return new(false, error.Message); }
        catch (ArithmeticException error) { return new(false, error.Message); }
    }

    private static ProjectionCertificate CertifyCore(TensorProjection s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.UPeriodic || s.VPeriodic)
            return new(false, "Periodic basis needs an explicit finite chart proof; it is not unwrapped or sampled.");
        if (s.UCount < 2 || s.VCount < 2 || (long)s.UCount * s.VCount > 4096 ||
            s.Poles.Count != s.UCount * s.VCount)
            return new(false, "Complete pole grid is absent or exceeds the proof budget.");
        ValidateKnots(s.UKnots, s.UCount, s.UDegree);
        ValidateKnots(s.VKnots, s.VCount, s.VDegree);
        if (s.Poles.Any(p => !double.IsFinite(p.X) || !double.IsFinite(p.Y) ||
            !double.IsFinite(p.Weight) || p.Weight <= 0 ||
            p.XBounds is { } xb && !xb.IsValid || p.YBounds is { } yb && !yb.IsValid))
            return new(false, "Projected poles and strictly positive weights must be finite.");

        ProjectedPole origin = s.Poles[0], uEnd = s.Poles[(s.UCount - 1) * s.VCount], vEnd = s.Poles[s.VCount - 1];
        Interval ux = Interval.Point(uEnd.X) - Interval.Point(origin.X);
        Interval uy = Interval.Point(uEnd.Y) - Interval.Point(origin.Y);
        Interval vx = Interval.Point(vEnd.X) - Interval.Point(origin.X);
        Interval vy = Interval.Point(vEnd.Y) - Interval.Point(origin.Y);
        Interval determinant = ux * vy - vx * uy;
        if (determinant.Low <= 0 && determinant.High >= 0)
            return new(false, "Projected endpoint chords do not certify an invertible conditioning map.");
        Interval a = vy / determinant, b = (Interval.Point(0) - vx) / determinant;
        Interval c = (Interval.Point(0) - uy) / determinant, d = ux / determinant;
        var nx = new Interval[s.Poles.Count];
        var ny = new Interval[s.Poles.Count];
        var weights = new Interval[s.Poles.Count];
        // A common positive homogeneous scale leaves the rational surface
        // unchanged. Normalize only the interval calculation, never its geometry.
        double weightScale = s.Poles.Max(pole => pole.Weight);
        bool uniformWeights = s.Poles.All(pole => pole.Weight == weightScale);
        for (int index = 0; index < s.Poles.Count; index++)
        {
            ProjectedPole pole = s.Poles[index];
            Interval x = (pole.XBounds ?? Interval.Point(pole.X)) - Interval.Point(origin.X);
            Interval y = (pole.YBounds ?? Interval.Point(pole.Y)) - Interval.Point(origin.Y);
            weights[index] = uniformWeights ? Interval.Point(1) : Interval.Point(pole.Weight) / Interval.Point(weightScale);
            nx[index] = (a * x + b * y) * weights[index];
            ny[index] = (c * x + d * y) * weights[index];
        }
        Interval w = Interval.Hull(weights), xNumerator = Interval.Hull(nx), yNumerator = Interval.Hull(ny);
        if (w.Low <= 0) return new(false, "Strictly positive homogeneous denominator cannot be bounded.");
        // Positive B-spline basis functions form a partition of unity on the
        // whole clamped rectangle. Their derivative coefficient hulls apply to
        // every span, including one-sided derivatives at repeated knots.
        Interval wu = DerivativeHull(weights, s, true), wv = DerivativeHull(weights, s, false);
        Interval xu = RationalDerivative(nx, s, true, xNumerator, w, wu);
        Interval xv = RationalDerivative(nx, s, false, xNumerator, w, wv);
        Interval yu = RationalDerivative(ny, s, true, yNumerator, w, wu);
        Interval yv = RationalDerivative(ny, s, false, yNumerator, w, wv);
        Interval offDiagonal = (xv + yu) / Interval.Point(2);
        double maximumOffDiagonal = Math.Max(Math.Abs(offDiagonal.Low), Math.Abs(offDiagonal.High));
        Interval positiveDeterminant = Interval.Point(xu.Low) * Interval.Point(yv.Low) -
            Interval.Point(maximumOffDiagonal) * Interval.Point(maximumOffDiagonal);
        bool proved = xu.Low > 0 && yv.Low > 0 && positiveDeterminant.Low > 0;
        return new(proved, proved
            ? "Whole basis rectangle has a uniformly positive symmetric projected Jacobian."
            : "Whole coefficient bounds do not prove directional injectivity; no global impossibility is inferred.",
            xu, xv, yu, yv, positiveDeterminant);
    }

    private static Interval RationalDerivative(Interval[] numerator, TensorProjection surface, bool u,
        Interval numeratorHull, Interval weights, Interval weightDerivative) =>
        (DerivativeHull(numerator, surface, u) * weights - numeratorHull * weightDerivative) / (weights * weights);

    private static Interval DerivativeHull(Interval[] values, TensorProjection s, bool u)
    {
        IReadOnlyList<double> knots = u ? s.UKnots : s.VKnots;
        int degree = u ? s.UDegree : s.VDegree;
        int poleCount = u ? s.UCount : s.VCount;
        // Derivatives use normalized basis coordinates on [0,1]², so merely
        // rescaling or translating original UV parameters cannot alter the test.
        Interval chartSpan = Interval.Point(knots[poleCount]) - Interval.Point(knots[degree]);
        var coefficients = new List<Interval>();
        for (int i = 0; i < s.UCount - (u ? 1 : 0); i++)
        for (int j = 0; j < s.VCount - (u ? 0 : 1); j++)
        {
            int index = u ? i : j;
            Interval span = Interval.Point(knots[index + degree + 1]) - Interval.Point(knots[index + 1]);
            if (span.Low <= 0) throw new ArithmeticException("Positive derivative span cannot be certified.");
            int current = i * s.VCount + j;
            int next = u ? current + s.VCount : current + 1;
            coefficients.Add((values[next] - values[current]) * Interval.Point(degree) * chartSpan / span);
        }
        return Interval.Hull(coefficients);
    }

    private static void ValidateKnots(IReadOnlyList<double> knots, int poles, int degree)
    {
        if (degree < 1 || degree > 25 || degree >= poles || knots.Count != poles + degree + 1)
            throw new ArgumentException("Complete degree and expanded knot relationship is required.");
        for (int index = 0; index < knots.Count; index++)
            if (!double.IsFinite(knots[index]) || index > 0 && knots[index] < knots[index - 1])
                throw new ArgumentException("Knot values must be finite and nondecreasing.");
        double first = knots[degree], last = knots[poles];
        if (!(first < last) || knots.Take(degree + 1).Any(value => value != first) ||
            knots.Skip(poles).Any(value => value != last))
            throw new ArgumentException("Full nonperiodic clamped basis rectangle is required.");
        if (knots.Skip(degree + 1).Take(poles - degree - 1).Any(value => value <= first || value >= last) ||
            knots.Skip(degree + 1).Take(poles - degree - 1).GroupBy(value => value).Any(group => group.Count() > degree))
            throw new ArgumentException("Interior knot multiplicities must preserve a continuous basis.");
    }
}
