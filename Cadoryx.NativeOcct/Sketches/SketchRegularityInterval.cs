#nullable enable
namespace Cadoryx.NativeOcct.Sketches;

// All arithmetic encloses the exact real operation on the supplied binary64
// values. Unbounded/overflowed intervals cannot produce a successful proof.
internal readonly record struct SketchRegularityInterval(double Lower, double Upper)
{
    internal static SketchRegularityInterval Entire => new(double.NegativeInfinity, double.PositiveInfinity);
    internal static SketchRegularityInterval Point(double value) => new(value, value);
    internal bool Finite => double.IsFinite(Lower) && double.IsFinite(Upper) && Lower <= Upper;
    private static SketchRegularityInterval Rounded(double lower, double upper) =>
        double.IsNaN(lower) || double.IsNaN(upper) ? Entire : new(Math.BitDecrement(lower), Math.BitIncrement(upper));
    public static SketchRegularityInterval operator +(SketchRegularityInterval a, SketchRegularityInterval b) =>
        Rounded(a.Lower + b.Lower, a.Upper + b.Upper);
    public static SketchRegularityInterval operator -(SketchRegularityInterval a, SketchRegularityInterval b) =>
        Rounded(a.Lower - b.Upper, a.Upper - b.Lower);
    public static SketchRegularityInterval operator *(SketchRegularityInterval a, SketchRegularityInterval b)
    {
        double p = a.Lower * b.Lower, q = a.Lower * b.Upper, r = a.Upper * b.Lower, s = a.Upper * b.Upper;
        return Rounded(Math.Min(Math.Min(p, q), Math.Min(r, s)), Math.Max(Math.Max(p, q), Math.Max(r, s)));
    }
    public static SketchRegularityInterval operator /(SketchRegularityInterval a, SketchRegularityInterval b) =>
        b.Lower <= 0 && b.Upper >= 0 ? Entire : a * Rounded(1 / b.Upper, 1 / b.Lower);
    internal SketchRegularityInterval Square()
    {
        var value = this * this;
        double lower = Lower <= 0 && Upper >= 0 ? 0 : Math.BitDecrement(Math.Min(Lower * Lower, Upper * Upper));
        return new(Math.Max(0, lower), value.Upper);
    }
    internal SketchRegularityInterval Sqrt() => Lower < 0 ? Entire :
        new(Math.Max(0, Math.BitDecrement(Math.Sqrt(Lower))), Math.BitIncrement(Math.Sqrt(Upper)));

    // Pi is enclosed by adjacent doubles. Taylor's remainder on |x| <= 4
    // after degree39 is <4^41/41! <1e-24. No platform libm sin/cos accuracy
    // assumption is used to certify conic curvature.
    internal static SketchRegularityInterval Pi => new(Math.BitDecrement(Math.PI), Math.BitIncrement(Math.PI));
    internal SketchRegularityInterval Sin()
    {
        if (!Finite || Upper - Lower >= 6 || Math.Max(Math.Abs(Lower), Math.Abs(Upper)) > 1e6) return new(-1, 1);
        double turns = Math.Round((Lower + (Upper - Lower) / 2) / Math.Tau);
        var x = this - Point(turns) * Point(2) * Pi;
        if (Math.Max(Math.Abs(x.Lower), Math.Abs(x.Upper)) > 4) return new(-1, 1);
        var square = x.Square();
        var factorial = Point(1);
        var coefficients = new SketchRegularityInterval[20];
        for (int k = 0; k < 20; k++)
        {
            if (k > 0) factorial = factorial * Point(2 * k) * Point(2 * k + 1);
            coefficients[k] = Point(k % 2 == 0 ? 1 : -1) / factorial;
        }
        var polynomial = coefficients[^1];
        for (int k = 18; k >= 0; k--) polynomial = coefficients[k] + square * polynomial;
        var result = x * polynomial + new SketchRegularityInterval(-1e-24, 1e-24);
        return new(Math.Max(-1, result.Lower), Math.Min(1, result.Upper));
    }
    internal SketchRegularityInterval Cos() => (this + Pi / Point(2)).Sin();
}
