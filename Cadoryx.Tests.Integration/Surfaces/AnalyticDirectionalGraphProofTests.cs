using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Surfaces;

// Pure managed proof cases. These do not substitute for owner binding,
// native FromUntil/material, original27 lifecycle or current window acceptance.
public sealed class AnalyticDirectionalGraphProofTests
{
    private static readonly Vector3d X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);
    private static AnalyticIntervalFrame Frame(Vector3d origin) => AnalyticIntervalFrame.Point(origin, X, Y, Z);
    private static AnalyticRayRectangle Domain() => new(Frame(new(0, 0, 0)), new(-1, 1), new(-1, 1));

    [Fact]
    public void CompletePlaneRectangleHasOneTransverseNearIntersection()
    {
        var surface = new AnalyticProofSurface(AnalyticProofSurfaceKind.Plane, Frame(new(0, 0, 10)));
        var certificate = AnalyticDirectionalGraphProof.Certify(surface, Domain(), ExtrusionSurfaceBranch.Near);
        Assert.True(certificate.IsProved, certificate.Reason);
        AssertContains(certificate.Heights!.Value, 10);
        Assert.InRange(certificate.Heights.Value.High - certificate.Heights.Value.Low, 0, 1e-8);
        Assert.False(AnalyticDirectionalGraphProof.Certify(surface, Domain(), ExtrusionSurfaceBranch.Far).IsProved);
    }

    [Theory]
    [InlineData(ExtrusionSurfaceBranch.Near, 20d)]
    [InlineData(ExtrusionSurfaceBranch.Far, 40d)]
    public void CompleteSphereRectangleSelectsOneOfTwoSeparatedBranches(ExtrusionSurfaceBranch branch, double centralHeight)
    {
        var surface = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, 30)), 10);
        var certificate = AnalyticDirectionalGraphProof.Certify(surface, Domain(), branch);
        Assert.True(certificate.IsProved, certificate.Reason);
        AssertContains(certificate.Heights!.Value, centralHeight);
        Assert.True(certificate.RadialClearance!.Value.Low > 97.9);
        Assert.InRange(certificate.Heights.Value.High - certificate.Heights.Value.Low, 0, .11);
    }

    [Fact]
    public void CylinderProofDoesNotUseItsUnboundedAxialCoordinateAsRadius()
    {
        var rays = AnalyticIntervalFrame.Point(new(0, 0, 0), X, Z, Y);
        var domain = new AnalyticRayRectangle(rays, new(-1, 1), new(-10000, 10000));
        var cylinder = new AnalyticProofSurface(AnalyticProofSurfaceKind.Cylinder, Frame(new(0, 30, 0)), 10);
        var proof = AnalyticDirectionalGraphProof.Certify(cylinder, domain, ExtrusionSurfaceBranch.Near);
        Assert.True(proof.IsProved, proof.Reason);
        AssertContains(proof.Heights!.Value, 20);
        Assert.InRange(proof.Heights.Value.High - proof.Heights.Value.Low, 0, .06);
    }

    [Fact]
    public void OriginalAffineAxesAndActualRayDirectionAreNotSilentlyNormalized()
    {
        var surface = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere,
            AnalyticIntervalFrame.Point(new(10, 20, 30), new(0, 2, 0), new(-3, 0, 0), new(0, 0, 4)), 10);
        var domain = new AnalyticRayRectangle(AnalyticIntervalFrame.Point(new(10, 20, -90),
            new(0, 2, 0), new(-3, 0, 0), Z), new(-1, 1), new(-1, 1));
        var proof = AnalyticDirectionalGraphProof.Certify(surface, domain, ExtrusionSurfaceBranch.Near);
        Assert.True(proof.IsProved, proof.Reason);
        AssertContains(proof.Heights!.Value, 80); // 4 * (30 - radius), actual unit world direction.
        Assert.InRange(proof.Heights.Value.High - proof.Heights.Value.Low, 0, .41);
    }

    [Theory]
    [InlineData(2, 1d, 30d, 20d)]
    [InlineData(3, -1d, 60d, 50d)]
    [InlineData(6, 2d, 60d, 40d)]
    [InlineData(7, 2d, 60d, 40d)]
    public void OriginalStoredFormTransformsCenterAndDisplacementsSeparately(int form, double scale, double height, double expected)
    {
        var support = OriginalAnalyticFrameProof.FromOriginalLocal(AnalyticProofSurfaceKind.Sphere,
            new(0, 0, 0), X, Y, Z, 10, new(form, scale, [1, 0, 0, 0, 1, 0, 0, 0, 1], new(0, 0, height)));
        var proof = AnalyticDirectionalGraphProof.Certify(support, Domain(), ExtrusionSurfaceBranch.Near);
        Assert.True(proof.IsProved, proof.Reason);
        AssertContains(proof.Heights!.Value, expected);
        Assert.Equal(10, support.Radius); // The source local radius is not overwritten with a world fit.
        Assert.True(support.Frame.Z.Z.Low <= (form == 3 ? -1 : scale));
        Assert.True(support.Frame.Z.Z.High >= (form == 3 ? -1 : scale));
    }

    [Fact]
    public void WholeDomainTangencyOrMissCannotBeHiddenByAnInteriorSuccessfulRay()
    {
        var sphere = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, 30)), 10);
        var domain = Domain() with { U = new(-11, 11) };
        var proof = AnalyticDirectionalGraphProof.Certify(sphere, domain, ExtrusionSurfaceBranch.Near);
        Assert.False(proof.IsProved);
        Assert.Null(proof.Heights);
    }

    [Fact]
    public void ParallelAndSingularDirectionsAreNotCertified()
    {
        var cylinder = new AnalyticProofSurface(AnalyticProofSurfaceKind.Cylinder, Frame(new(0, 0, 30)), 10);
        Assert.False(AnalyticDirectionalGraphProof.Certify(cylinder, Domain(), ExtrusionSurfaceBranch.Near).IsProved);
        var plane = new AnalyticProofSurface(AnalyticProofSurfaceKind.Plane, Frame(new(0, 0, 10)));
        var parallel = new AnalyticRayRectangle(AnalyticIntervalFrame.Point(new(0, 0, 0), Y, Z, X), new(-1, 1), new(-1, 1));
        Assert.False(AnalyticDirectionalGraphProof.Certify(plane, parallel, ExtrusionSurfaceBranch.Near).IsProved);
        var singular = Domain() with { Rays = AnalyticIntervalFrame.Point(new(0, 0, 0), X, X, Z) };
        Assert.False(AnalyticDirectionalGraphProof.Certify(plane, singular, ExtrusionSurfaceBranch.Near).IsProved);
    }

    [Fact]
    public void TangentCylinderRaysCannotReceiveASeparatedBranchCertificate()
    {
        var domain = new AnalyticRayRectangle(AnalyticIntervalFrame.Point(new(0, 0, 0), X, Z, Y), new(-10, 10), new(-1, 1));
        var cylinder = new AnalyticProofSurface(AnalyticProofSurfaceKind.Cylinder, Frame(new(0, 30, 0)), 10);
        Assert.False(AnalyticDirectionalGraphProof.Certify(cylinder, domain, ExtrusionSurfaceBranch.Near).IsProved);
    }

    [Fact]
    public void NegativeActualDirectionRetainsPositiveAuthoredHeights()
    {
        var domain = new AnalyticRayRectangle(AnalyticIntervalFrame.Point(new(0, 0, 0), X, Y, Z * -1), new(-1, 1), new(-1, 1));
        var sphere = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, -30)), 10);
        var proof = AnalyticDirectionalGraphProof.Certify(sphere, domain, ExtrusionSurfaceBranch.Near);
        Assert.True(proof.IsProved, proof.Reason);
        AssertContains(proof.Heights!.Value, 20);
    }

    [Fact]
    public void StrictOrderingUsesWholeRectanglesAndTheIdenticalRayChart()
    {
        var domain = Domain();
        AnalyticGraphCertificate At(double height) => AnalyticDirectionalGraphProof.Certify(
            new(AnalyticProofSurfaceKind.Plane, Frame(new(0, 0, height))), domain, ExtrusionSurfaceBranch.Near);
        var first = At(10); var last = At(20);
        Assert.True(AnalyticDirectionalGraphProof.CertifyOrder(first, last).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(last, first).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(At(0), last).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(first, At(10 + 1e-7)).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(first, At(1_000_001)).IsProved);
        var differentChart = last with { Domain = domain with { U = new(-2, 2) } };
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(first, differentChart).IsProved);
    }

    [Fact]
    public void ParallelInclinedLimitsNeedPointwiseDomainCoverageRatherThanDisjointGlobalHeightHulls()
    {
        var (from, until) = InclinedLimits();
        Assert.True(from.IsProved && until.IsProved);
        Assert.True(from.Heights!.Value.High > until.Heights!.Value.Low);
        var proof = AnalyticDirectionalGraphProof.CertifyOrder(from, until);
        Assert.True(proof.IsProved, proof.Reason);
        Assert.True(proof.CheckedCells > 1);
        Assert.Equal(0, proof.UnresolvedCells);
        Assert.True(proof.Separation!.Value.Low > 1e-6);
    }

    [Fact]
    public void ExhaustedSubdivisionNeverPublishesAPartialOrderingCertificate()
    {
        var (from, until) = InclinedLimits();
        var one = AnalyticDirectionalGraphProof.CertifyOrder(from, until, maximumCells: 1);
        Assert.False(one.IsProved);
        Assert.Equal(1, one.CheckedCells);
        Assert.Equal(2, one.UnresolvedCells);
        Assert.Null(one.Separation);
        var noDepth = AnalyticDirectionalGraphProof.CertifyOrder(from, until, maximumDepth: 0);
        Assert.False(noDepth.IsProved);
        Assert.Equal(1, noDepth.UnresolvedCells);
        Assert.Null(noDepth.Separation);
    }

    [Fact]
    public void OrderingCancellationPropagatesInsteadOfBecomingACompletedOrRejectedEdit()
    {
        var (first, last) = InclinedLimits();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            AnalyticDirectionalGraphProof.CertifyOrder(first, last, token: cancellation.Token));
        Assert.Throws<OperationCanceledException>(() =>
            AnalyticDirectionalGraphProof.CertifyOrder(first with { IsProved = false }, last, token: cancellation.Token));
    }

    private static (AnalyticGraphCertificate From, AnalyticGraphCertificate Until) InclinedLimits()
    {
        double k = Math.Sqrt(.5);
        var domain = Domain() with { U = new(-100, 100) };
        AnalyticGraphCertificate At(double height) => AnalyticDirectionalGraphProof.Certify(new(
            AnalyticProofSurfaceKind.Plane, AnalyticIntervalFrame.Point(new(0, 0, height),
                new(k, 0, k), Y, new(-k, 0, k))), domain, ExtrusionSurfaceBranch.Near);
        return (At(200), At(210)); // tFrom=200+u, tUntil=210+u throughout the rectangle.
    }

    [Fact]
    public void InvalidOriginalCoefficientsOrRadiusFailWithoutSampling()
    {
        var bad = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, 30)), double.NaN);
        Assert.False(AnalyticDirectionalGraphProof.Certify(bad, Domain(), ExtrusionSurfaceBranch.Near).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.Certify(bad with { Radius = 0 }, Domain(), ExtrusionSurfaceBranch.Near).IsProved);
        var missing = bad with { Radius = 10, Frame = Frame(new(0, 0, 30)) with { Z = default } };
        Assert.False(AnalyticDirectionalGraphProof.Certify(missing, Domain(), ExtrusionSurfaceBranch.Near).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.Certify(bad, Domain(), (ExtrusionSurfaceBranch)99).IsProved);
    }

    [Fact]
    public void APositiveCentralRayDoesNotProveOrderedMaterialEverywhere()
    {
        var domain = Domain();
        var from = AnalyticDirectionalGraphProof.Certify(
            new(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, 30)), 10), domain, ExtrusionSurfaceBranch.Near);
        var until = AnalyticDirectionalGraphProof.Certify(
            new(AnalyticProofSurfaceKind.Plane, Frame(new(0, 0, 20.05))), domain, ExtrusionSurfaceBranch.Near);
        Assert.True(from.IsProved && until.IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyOrder(from, until).IsProved);
    }

    [Fact]
    public void CapBranchBindingRejectsTheOtherRootOrAnEnclosureSpanningBothSides()
    {
        var support = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, Frame(new(0, 0, 30)), 10);
        var near = AnalyticDirectionalGraphProof.Certify(support, Domain(), ExtrusionSurfaceBranch.Near);
        var far = AnalyticDirectionalGraphProof.Certify(support, Domain(), ExtrusionSurfaceBranch.Far);
        var nearCap = new AnalyticIntervalVector(new(-1, 1), new(-1, 1), new(20, 20.11));
        var farCap = nearCap with { Z = new(39.89, 40) };
        Assert.True(AnalyticDirectionalGraphProof.CertifyCapBranch(near, nearCap).IsProved);
        Assert.True(AnalyticDirectionalGraphProof.CertifyCapBranch(far, farCap).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyCapBranch(near, farCap).IsProved);
        Assert.False(AnalyticDirectionalGraphProof.CertifyCapBranch(near, nearCap with { Z = new(20, 40) }).IsProved);
    }

    [Fact]
    public void UncertainOriginalAffineCoefficientsCannotBeReplacedByTheirMidpoints()
    {
        var frame = Frame(new(0, 0, 30));
        frame = frame with { X = frame.X with { X = new(-1, 1) } };
        var support = new AnalyticProofSurface(AnalyticProofSurfaceKind.Sphere, frame, 10);
        Assert.False(AnalyticDirectionalGraphProof.Certify(support, Domain(), ExtrusionSurfaceBranch.Near).IsProved);
    }

    [Fact]
    public void IrrationalSquareRootBoundsStraddleTheExactValueAndSubnormalPowerIsExact()
    {
        var bounds = AnalyticDirectionalGraphProof.SquareRoot(Interval.Point(2));
        Assert.Equal(BitConverter.Int64BitsToDouble(0x3ff6a09e667f3bccL), bounds.Low);
        Assert.Equal(BitConverter.Int64BitsToDouble(0x3ff6a09e667f3bcdL), bounds.High);
        var subnormal = AnalyticDirectionalGraphProof.SquareRoot(Interval.Point(double.Epsilon));
        Assert.Equal(Math.ScaleB(1, -537), subnormal.Low);
        Assert.Equal(subnormal.Low, subnormal.High);
    }

    [Theory]
    [InlineData(0d)]
    [InlineData(double.Epsilon)]
    [InlineData(2d)]
    [InlineData(4d)]
    [InlineData(double.MaxValue)]
    public void SquareRootEndpointsEncloseTheEstimateAtBinaryRangeExtremes(double value)
    {
        var bounds = AnalyticDirectionalGraphProof.SquareRoot(Interval.Point(value));
        Assert.True(bounds.IsValid);
        AssertContains(bounds, Math.Sqrt(value));
        if (value is 0 or 4) Assert.Equal(bounds.Low, bounds.High);
        if (value == 2) Assert.NotEqual(bounds.Low, bounds.High);
    }

    private static void AssertContains(Interval bounds, double expected) => Assert.InRange(expected, bounds.Low, bounds.High);
}
