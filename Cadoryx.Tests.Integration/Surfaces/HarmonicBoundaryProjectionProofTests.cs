using Cadoryx.Db;
using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;

namespace Cadoryx.Tests.Surfaces;

// Mathematical basis cases only; no native curve/evaluator/occurrence binding.
public sealed class HarmonicBoundaryProjectionProofTests
{
    private static readonly Vector3d X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1), O = new(0, 0, 0);
    private static HarmonicBoundaryCoefficients Curve(Vector3d center, Vector3d cosine, Vector3d sine) =>
        new(AnalyticIntervalVector.Point(center), AnalyticIntervalVector.Point(cosine), AnalyticIntervalVector.Point(sine), new(0, Math.Tau));

    [Theory]
    [InlineData(2d, 2d)]
    [InlineData(2d, 1d)]
    public void CompleteCircularAndEllipticalHarmonicsRetainTheirOriginalParameter(double a, double b)
    {
        var source = Curve(new(0, 0, 10), X * a, Y * b);
        var target = source with { Center = AnalyticIntervalVector.Point(O) };
        var proof = HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, Z);
        Assert.True(proof.IsProved, proof.Reason);
        Assert.True(HarmonicBoundaryProjectionProof.CertifyRegularity(target).IsProved);
        Assert.True(proof.WholeParameterSquaredError!.Value.High < 1e-14);
    }

    [Fact]
    public void ObliqueProjectionUsesTheActualPlaneAndDirectionWithoutUnitAssumptions()
    {
        var source = Curve(new(0, 0, 10), new(2, 0, 2), Y);
        var target = Curve(new(-5, 0, 0), X, Y);
        var proof = HarmonicBoundaryProjectionProof.Certify(source, target, O, Z * 3, new(5, 0, 10));
        Assert.True(proof.IsProved, proof.Reason);
    }

    [Fact]
    public void AnErrorHiddenAtClosedEndpointsStillRejectsTheCompleteCurve()
    {
        var source = Curve(new(0, 0, 10), X, Y);
        var target = Curve(O, X, new(0, 1.01, 0));
        var proof = HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, Z);
        Assert.False(proof.IsProved);
        Assert.True(proof.WholeParameterSquaredError!.Value.High > 1e-5);
    }

    [Fact]
    public void AnUnprovedPhaseOrParameterChangeCannotBeAcceptedAsTheSameLaw()
    {
        var source = Curve(new(0, 0, 10), X, Y);
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source, Curve(O, Y, X * -1), O, Z, Z).IsProved);
        var target = Curve(O, X, Y) with { Parameter = new(1, Math.Tau + 1) };
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, Z).IsProved);
    }

    [Fact]
    public void OriginalLocalRadiiAndAxesAreEnclosedBeforeTheStoredTransform()
    {
        var source = HarmonicBoundaryProjectionProof.FromOriginalLocal(O, X, Y, 2, 1, new(0, Math.Tau),
            new(6, 2, [1, 0, 0, 0, 1, 0, 0, 0, 1], new(0, 0, 30)));
        var target = Curve(O, X * 4, Y * 2);
        Assert.True(HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, Z).IsProved);
        Assert.InRange(4d, source.Cosine.X.Low, source.Cosine.X.High);
        Assert.InRange(2d, source.Sine.Y.Low, source.Sine.Y.High);
        Assert.InRange(0d, source.Cosine.Z.Low, source.Cosine.Z.High);
    }

    [Fact]
    public void UncertainBasisIsNotReplacedByARepresentativeFit()
    {
        var source = Curve(new(0, 0, 10), X, Y);
        source = source with { Cosine = source.Cosine with { X = new(.9, 1.1) } };
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source, Curve(O, X, Y), O, Z, Z).IsProved);
    }

    [Fact]
    public void ACorrectCoefficientProjectionDoesNotAdmitARankDeficientMaterialBoundary()
    {
        var source = Curve(new(0, 0, 10), Z, Y);
        var target = Curve(O, O, Y);
        Assert.True(HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, Z).IsProved);
        Assert.False(HarmonicBoundaryProjectionProof.CertifyRegularity(target).IsProved);
    }

    [Fact]
    public void TangentDirectionAndNonfiniteOrReversedSourceParametersReject()
    {
        var source = Curve(new(0, 0, 10), X, Y); var target = Curve(O, X, Y);
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, X).IsProved);
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source with { Parameter = new(1, 0) }, target, O, Z, Z).IsProved);
        Assert.False(HarmonicBoundaryProjectionProof.Certify(source, target, O, Z, new(double.NaN, 0, 1)).IsProved);
        Assert.Throws<ArgumentException>(() => HarmonicBoundaryProjectionProof.FromOriginalLocal(O, X, Y, 1, 2,
            new(0, Math.Tau), new(0, 1, [1, 0, 0, 0, 1, 0, 0, 0, 1], new(0, 0, 0))));
    }
}
