using System.Numerics;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Occt.SurfaceProof;

internal enum AnalyticProofSurfaceKind { Plane, Cylinder, Sphere }

// Coefficients enclose the original analytic frame after its actual stored
// affine location. The adapter must bind them to the retained original owner;
// a sampled derivative frame or an inverse reconstruction from a world copy
// is not that binding. No orthogonality, unit axes or rigid location is assumed.
internal readonly record struct AnalyticIntervalVector(Interval X, Interval Y, Interval Z)
{
    public static AnalyticIntervalVector Point(Vector3d value) =>
        new(Interval.Point(value.X), Interval.Point(value.Y), Interval.Point(value.Z));
    public bool IsValid => X.IsValid && Y.IsValid && Z.IsValid;
    public static AnalyticIntervalVector operator +(AnalyticIntervalVector a, AnalyticIntervalVector b) =>
        new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static AnalyticIntervalVector operator -(AnalyticIntervalVector a, AnalyticIntervalVector b) =>
        new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static AnalyticIntervalVector operator *(AnalyticIntervalVector a, Interval scale) =>
        new(a.X * scale, a.Y * scale, a.Z * scale);
    public static AnalyticIntervalVector operator /(AnalyticIntervalVector a, Interval scale) =>
        new(a.X / scale, a.Y / scale, a.Z / scale);
    public static Interval Dot(AnalyticIntervalVector a, AnalyticIntervalVector b) =>
        a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    public static AnalyticIntervalVector Cross(AnalyticIntervalVector a, AnalyticIntervalVector b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}

internal readonly record struct AnalyticIntervalFrame(AnalyticIntervalVector Origin,
    AnalyticIntervalVector X, AnalyticIntervalVector Y, AnalyticIntervalVector Z)
{
    public bool IsValid => Origin.IsValid && X.IsValid && Y.IsValid && Z.IsValid;
    public static AnalyticIntervalFrame Point(Vector3d origin, Vector3d x, Vector3d y, Vector3d z) =>
        new(AnalyticIntervalVector.Point(origin), AnalyticIntervalVector.Point(x),
            AnalyticIntervalVector.Point(y), AnalyticIntervalVector.Point(z));
}

internal sealed record AnalyticProofSurface(AnalyticProofSurfaceKind Kind, AnalyticIntervalFrame Frame, double Radius = 0);

// P(u,v,t) = Origin + X*u + Y*v + Z*t. Z must enclose exactly the direction
// used by the native plan, not a separately normalized approximation. The
// complete authored material must be independently proved inside U x V.
internal sealed record AnalyticRayRectangle(AnalyticIntervalFrame Rays, Interval U, Interval V);

internal sealed record AnalyticGraphCertificate(bool IsProved, string Reason, AnalyticRayRectangle Domain,
    ExtrusionSurfaceBranch Branch, Interval? Heights = null, Interval? RadialClearance = null)
{
    public AnalyticProofSurface? Source { get; init; }
}

internal sealed record AnalyticSpanOrderCertificate(bool IsProved, string Reason, Interval? Separation = null,
    int CheckedCells = 0, int UnresolvedCells = 0);
internal sealed record AnalyticCapBranchCertificate(bool IsProved, string Reason, Interval? DirectionalDerivative = null);

internal static class AnalyticDirectionalGraphProof
{
    // These are algebraic whole-domain certificates, not BRep/trim/material or
    // original-owner certificates. They cannot by themselves admit a CAD edit.
    public static AnalyticGraphCertificate Certify(AnalyticProofSurface surface, AnalyticRayRectangle domain,
        ExtrusionSurfaceBranch branch)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ArgumentNullException.ThrowIfNull(domain);
        try { return CertifyCore(surface, domain, branch) with { Source = surface }; }
        catch (ArithmeticException error) { return new(false, error.Message, domain, branch) { Source = surface }; }
        catch (ArgumentException error) { return new(false, error.Message, domain, branch) { Source = surface }; }
    }

    private static AnalyticGraphCertificate CertifyCore(AnalyticProofSurface surface, AnalyticRayRectangle domain,
        ExtrusionSurfaceBranch branch)
    {
        if (branch is not (ExtrusionSurfaceBranch.Near or ExtrusionSurfaceBranch.Far) ||
            !Enum.IsDefined(surface.Kind) || !surface.Frame.IsValid || !domain.Rays.IsValid ||
            !domain.U.IsValid || !domain.V.IsValid || domain.U.Low >= domain.U.High || domain.V.Low >= domain.V.High)
            throw new ArgumentException("Finite original coefficients, an explicit branch and a nonempty ray rectangle are required.");
        RequireInvertible(domain.Rays);
        var local = Inverse(surface.Frame);
        var p = Apply(local, domain.Rays.Origin - surface.Frame.Origin) +
            Apply(local, domain.Rays.X) * domain.U + Apply(local, domain.Rays.Y) * domain.V;
        var d = Apply(local, domain.Rays.Z);
        var zero = Interval.Point(0);
        if (surface.Kind == AnalyticProofSurfaceKind.Plane)
        {
            if (branch != ExtrusionSurfaceBranch.Near || surface.Radius != 0)
                return new(false, "A plane has one directional intersection and requires Near with no radius.", domain, branch);
            var height = (zero - p.Z) / d.Z;
            return new(true, "The entire ray rectangle has one transverse plane intersection.", domain, branch, height);
        }
        if (!double.IsFinite(surface.Radius) || surface.Radius <= 0)
            throw new ArgumentException("A finite strictly positive original analytic radius is required.");

        // A cylinder uses its two radial coordinates; a sphere uses all three.
        // Complete the square instead of subtracting b*b - 4*a*c, avoiding
        // catastrophic cancellation for a translated small-radius support.
        bool sphere = surface.Kind == AnalyticProofSurfaceKind.Sphere;
        var a = Square(d.X) + Square(d.Y) + (sphere ? Square(d.Z) : zero);
        if (a.Low <= 0)
            return new(false, "The whole directional quadratic has no certified positive leading coefficient.", domain, branch);
        var dot = p.X * d.X + p.Y * d.Y + (sphere ? p.Z * d.Z : zero);
        var center = (zero - dot) / a;
        var perpendicular = p + d * center;
        var squaredDistance = Square(perpendicular.X) + Square(perpendicular.Y) +
            (sphere ? Square(perpendicular.Z) : zero);
        var clearance = Square(Interval.Point(surface.Radius)) - squaredDistance;
        if (clearance.Low <= 0)
            return new(false, "Some rays may miss or touch the analytic surface; no whole-domain branch proof.", domain, branch,
                RadialClearance: clearance);
        var offset = SquareRoot(clearance / a);
        var heights = branch == ExtrusionSurfaceBranch.Near ? center - offset : center + offset;
        return new(true, "The complete rectangle has two separated transverse roots and one intersection on the selected branch.",
            domain, branch, heights, clearance);
    }

    public static AnalyticSpanOrderCertificate CertifyOrder(AnalyticGraphCertificate from, AnalyticGraphCertificate until,
        double minimumSeparation = 1e-6, double maximumHeight = 1_000_000,
        int maximumCells = 4096, int maximumDepth = 24, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(until);
        token.ThrowIfCancellationRequested();
        if (!from.IsProved || !until.IsProved || from.Heights is not { IsValid: true } ||
            until.Heights is not { IsValid: true } || from.Domain is null || from.Domain != until.Domain)
            return new(false, "Both limits need certificates for the identical complete ray rectangle and actual direction.");
        if (!double.IsFinite(minimumSeparation) || minimumSeparation <= 0 ||
            !double.IsFinite(maximumHeight) || maximumHeight <= minimumSeparation ||
            maximumCells is < 1 or > 16384 || maximumDepth is < 0 or > 32)
            return new(false, "Finite positive ordering limits and bounded proof budgets are required.");
        int checkedCells = 0;
        try
        {
            var pending = new Stack<(AnalyticRayRectangle Domain, int Depth)>();
            var gaps = new List<Interval>();
            pending.Push((from.Domain, 0));
            while (pending.Count != 0)
            {
                token.ThrowIfCancellationRequested();
                if (checkedCells >= maximumCells)
                    return new(false, "Ordering proof exhausted its cell budget; partial coverage is not a certificate.",
                        CheckedCells: checkedCells, UnresolvedCells: pending.Count);
                var cell = pending.Pop();
                checkedCells++;
                var a = cell.Depth == 0 ? from : Certify(from.Source!, cell.Domain, from.Branch);
                var b = cell.Depth == 0 ? until : Certify(until.Source!, cell.Domain, until.Branch);
                if (!a.IsProved || !b.IsProved || a.Heights is not { IsValid: true } low || b.Heights is not { IsValid: true } high)
                    return new(false, "A complete subdomain lacks both directional graph certificates.",
                        CheckedCells: checkedCells, UnresolvedCells: pending.Count + 1);
                var gap = high - low;
                if (low.Low > minimumSeparation && gap.Low > minimumSeparation && high.High <= maximumHeight)
                {
                    gaps.Add(gap);
                    continue;
                }
                if (low.High <= minimumSeparation || gap.High <= minimumSeparation || high.Low > maximumHeight ||
                    cell.Depth >= maximumDepth || from.Source is null || until.Source is null)
                    return new(false, "Positive ordered material could not be certified on the entire subdomain.",
                        CheckedCells: checkedCells, UnresolvedCells: pending.Count + 1);
                if (!TrySplit(cell.Domain, cell.Depth, out var left, out var right))
                    return new(false, "The remaining subdomain cannot be split at a representable interior point.",
                        CheckedCells: checkedCells, UnresolvedCells: pending.Count + 1);
                // Both closed halves cover the parent. No unproved cell is
                // discarded and no sampled height stands in for its interval.
                pending.Push((right, cell.Depth + 1));
                pending.Push((left, cell.Depth + 1));
            }
            return new(true, "Every cell covering the entire authored ray rectangle has positive, strictly ordered limits.",
                Interval.Hull(gaps), checkedCells);
        }
        catch (ArithmeticException error) { return new(false, error.Message, CheckedCells: checkedCells, UnresolvedCells: 1); }
    }

    private static bool TrySplit(AnalyticRayRectangle domain, int depth, out AnalyticRayRectangle left,
        out AnalyticRayRectangle right)
    {
        // Physical spread is only a choice of split axis, never proof evidence.
        // Alternating ties and trying the other axis avoids a stalled midpoint.
        static double Spread(AnalyticIntervalVector axis) => new[] { axis.X, axis.Y, axis.Z }
            .Max(value => Math.Max(Math.Abs(value.Low), Math.Abs(value.High)));
        double u = (domain.U.High - domain.U.Low) * Spread(domain.Rays.X);
        double v = (domain.V.High - domain.V.Low) * Spread(domain.Rays.Y);
        bool useU = u == v ? depth % 2 == 0 : u > v;
        for (int attempt = 0; attempt < 2; attempt++, useU = !useU)
        {
            var interval = useU ? domain.U : domain.V;
            double middle = interval.Low / 2 + interval.High / 2;
            if (middle <= interval.Low || middle >= interval.High) continue;
            var first = new Interval(interval.Low, middle);
            var second = new Interval(middle, interval.High);
            left = useU ? domain with { U = first } : domain with { V = first };
            right = useU ? domain with { U = second } : domain with { V = second };
            return true;
        }
        left = right = domain;
        return false;
    }

    // The native cap must FIRST be proved wholly on the original finite support
    // and projected onto the complete authored domain. An independently proved
    // enclosure of every cap point then binds it to the selected root by the
    // sign of dF/dt. A global height interval alone cannot do this: Near and Far
    // height hulls can overlap even though their pointwise roots are separated.
    public static AnalyticCapBranchCertificate CertifyCapBranch(AnalyticGraphCertificate graph,
        AnalyticIntervalVector wholeCapBounds)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!graph.IsProved || graph.Source is not { } surface || !wholeCapBounds.IsValid)
            return new(false, "A bound original graph certificate and a complete native cap enclosure are required.");
        try
        {
            var inverse = Inverse(surface.Frame);
            var d = Apply(inverse, graph.Domain.Rays.Z);
            if (surface.Kind == AnalyticProofSurfaceKind.Plane)
                return new(graph.Branch == ExtrusionSurfaceBranch.Near && (d.Z.Low > 0 || d.Z.High < 0),
                    "The original transverse plane has one branch; original finite cap coverage remains required.", d.Z);
            var p = Apply(inverse, wholeCapBounds - surface.Frame.Origin);
            var derivative = (p.X * d.X + p.Y * d.Y +
                (surface.Kind == AnalyticProofSurfaceKind.Sphere ? p.Z * d.Z : Interval.Point(0))) * Interval.Point(2);
            bool proved = graph.Branch == ExtrusionSurfaceBranch.Near ? derivative.High < 0 : derivative.Low > 0;
            return new(proved, proved ? "The entire already-covered native cap lies strictly on the selected analytic root."
                : "The complete cap enclosure does not prove the selected branch side.", derivative);
        }
        catch (ArithmeticException error) { return new(false, error.Message); }
    }

    private static void RequireInvertible(AnalyticIntervalFrame frame)
    {
        var determinant = AnalyticIntervalVector.Dot(frame.X, AnalyticIntervalVector.Cross(frame.Y, frame.Z));
        if (determinant.Low <= 0 && determinant.High >= 0)
            throw new ArithmeticException("The original frame or ray chart has no certified invertible affine map.");
    }

    private static AnalyticIntervalVector[] Inverse(AnalyticIntervalFrame frame)
    {
        RequireInvertible(frame);
        var yz = AnalyticIntervalVector.Cross(frame.Y, frame.Z);
        var determinant = AnalyticIntervalVector.Dot(frame.X, yz);
        return [yz / determinant, AnalyticIntervalVector.Cross(frame.Z, frame.X) / determinant,
            AnalyticIntervalVector.Cross(frame.X, frame.Y) / determinant];
    }

    private static AnalyticIntervalVector Apply(AnalyticIntervalVector[] rows, AnalyticIntervalVector value) =>
        new(AnalyticIntervalVector.Dot(rows[0], value), AnalyticIntervalVector.Dot(rows[1], value),
            AnalyticIntervalVector.Dot(rows[2], value));

    private static Interval Square(Interval value)
    {
        if (!value.IsValid) throw new ArithmeticException("Invalid squared interval.");
        double low = value.Low <= 0 && value.High >= 0 ? 0 : Math.Min(Math.Abs(value.Low), Math.Abs(value.High));
        double high = Math.Max(Math.Abs(value.Low), Math.Abs(value.High));
        if (high == 0) return Interval.Point(0);
        var result = new Interval(low == 0 ? 0 : Math.Max(0, Math.BitDecrement(low * low)), Math.BitIncrement(high * high));
        if (!result.IsValid) throw new ArithmeticException("Squared interval overflow.");
        return result;
    }

    // Math.Sqrt is only an initial estimate. Exact integer comparison of the
    // binary doubles proves both endpoint inequalities; no assumed libm error
    // bound or trigonometric sampling enters this certificate.
    internal static Interval SquareRoot(Interval value)
    {
        if (!value.IsValid || value.Low < 0) throw new ArithmeticException("Nonnegative finite square-root interval required.");
        double lower = EncloseSquareRoot(value.Low, lower: true), upper = EncloseSquareRoot(value.High, lower: false);
        return new(lower, upper);
    }

    private static double EncloseSquareRoot(double value, bool lower)
    {
        double estimate = Math.Sqrt(value);
        for (int attempt = 0; attempt < 16; attempt++)
        {
            int comparison = CompareSquare(estimate, value);
            if (lower ? comparison <= 0 : comparison >= 0) return estimate;
            estimate = lower ? Math.BitDecrement(estimate) : Math.BitIncrement(estimate);
        }
        throw new ArithmeticException("Could not certify the square-root estimate within its adjustment budget.");
    }

    private static int CompareSquare(double root, double value)
    {
        static (BigInteger Mantissa, int Exponent) Binary(double input)
        {
            ulong bits = BitConverter.DoubleToUInt64Bits(input);
            int exponent = (int)((bits >> 52) & 0x7ff);
            ulong mantissa = bits & 0x000f_ffff_ffff_ffffUL;
            return exponent == 0 ? (new BigInteger(mantissa), -1074)
                : (new BigInteger(mantissa | (1UL << 52)), exponent - 1023 - 52);
        }
        var r = Binary(root); var x = Binary(value);
        BigInteger squared = r.Mantissa * r.Mantissa;
        int shift = 2 * r.Exponent - x.Exponent;
        return shift >= 0 ? (squared << shift).CompareTo(x.Mantissa) : squared.CompareTo(x.Mantissa << -shift);
    }
}
