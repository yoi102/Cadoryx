using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;

namespace Cadoryx.Tests;

// Pending standalone compilation/runtime. These checks do not establish native
// binding, trim/material coverage, FromUntil authors or desktop acceptance.
public sealed class ProjectedBoundaryCoefficientProofTests
{
    [Fact]
    public void PositiveRationalQuadraticKeepsTheWholeOriginalNonUnitParameterInterval()
    {
        // P_z=4 and D=(1,0,2), so projection subtracts exactly (2,0,4).
        var source=Curve([new(0,0,4,.00001),new(1,3,4,5000),new(4,1,4,20000)]);
        var output=Curve([new(-2,0,0,.00001),new(-1,3,0,5000),new(2,1,0,20000)]);
        var certificate=Prove(source,output);
        Assert.True(certificate.IsProved,certificate.Reason);
        Assert.Equal(3,certificate.CheckedPoleCount);
    }

    [Fact]
    public void MatchingEndpointsCannotHideAnIncorrectInteriorPole()
    {
        var source=Curve([new(0,0,4),new(1,3,4),new(4,1,4)]);
        var output=Curve([new(-2,0,0),new(-1,3,.001),new(2,1,0)]);
        // At u=2 (the middle of [-3,7]), the quadratic middle basis is1/2.
        // Actual z error is0.0005 despite exact endpoint agreement.
        Assert.False(Prove(source,output).IsProved);
    }

    [Fact]
    public void AChangedKnotIntervalDoesNotPassAsTheOriginalParameterization()
    {
        var source=Curve([new(0,0,4),new(1,3,4),new(4,1,4)]);
        var output=Curve([new(-2,0,0),new(-1,3,0),new(2,1,0)]) with{ExpandedKnots=[0,0,0,1,1,1]};
        Assert.False(Prove(source,output).IsProved);
    }

    [Fact]
    public void NearUniformDenseWeightsCannotBeDiscardedAsPolynomial()
    {
        var source=Curve([new(0,0,4),new(1,3,4,Math.BitIncrement(1d)),new(4,1,4)]);
        var output=Curve([new(-2,0,0),new(-1,3,0),new(2,1,0)]);
        Assert.False(Prove(source,output).IsProved);
    }

    [Fact]
    public void PeriodicAndNonpositiveWeightsNeedSeparateEvidence()
    {
        var source=Curve([new(0,0,4),new(1,3,4),new(4,1,4)]);
        var output=Curve([new(-2,0,0),new(-1,3,0),new(2,1,0)]);
        Assert.False(Prove(source with{IsPeriodic=true},output).IsProved);
        Assert.False(Prove(source with{Poles=[new(0,0,4),new(1,3,4,0),new(4,1,4)]},output).IsProved);
    }

    [Fact]
    public void TangentDirectionCannotProduceAProjectionCertificate()
    {
        var source=Curve([new(0,0,4),new(1,3,4),new(4,1,4)]);
        Assert.False(ProjectedBoundaryCoefficientProof.Certify(source,source,new(0,0,0),new(0,0,1),new(1,0,0),-3,7).IsProved);
    }

    [Fact]
    public void LocalCoefficientsRetainTranslationRotationAndActualDenseWeights()
    {
        var local=Curve([new(0,0,0,1),new(1,3,0,2),new(4,1,0,3)]);
        var world=ProjectedBoundaryCoefficientProof.TransformOriginalCoefficients(local,[0,-1,0,10,1,0,0,-4,0,0,1,8]);
        var projected=Curve([new(6,-4,0,1),new(3,-3,0,2),new(5,0,0,3)]);
        Assert.True(Prove(world,projected).IsProved);
        Assert.Equal(new[]{1d,2d,3d},world.Poles.Select(p=>p.Weight));
    }

    [Fact]
    public void AffineLineKeepsItsOriginalNonUnitIntervalThroughLocationAndProjection()
    {
        var local=ProjectedBoundaryCoefficientProof.FromAffineLine(new(3,-1,2),new(0,1,0),-2,7);
        var world=ProjectedBoundaryCoefficientProof.TransformOriginalCoefficients(local,[0,-1,0,10,1,0,0,-4,0,0,1,8]);
        var projected=new BoundaryCurveCoefficients(1,[-2,-2,7,7],[new(8,-1,0),new(-1,-1,0)]);
        Assert.True(ProjectedBoundaryCoefficientProof.Certify(world,projected,new(0,0,0),new(0,0,1),new(1,0,2),-2,7).IsProved);
        Assert.Equal(new[]{-2d,-2d,7d,7d},world.ExpandedKnots);
    }

    [Fact]
    public void LargeCancellationIsUnprovedWhenItsOutwardBoundsExceedTheOriginalTolerance()
    {
        var local=Curve([new(1e12,0,4),new(1e12+1,3,4),new(1e12+4,1,4)]);
        var world=ProjectedBoundaryCoefficientProof.TransformOriginalCoefficients(local,[1,0,0,-1e12,0,1,0,0,0,0,1,0]);
        var projected=Curve([new(-2,0,0),new(-1,3,0),new(2,1,0)]);
        Assert.False(Prove(world,projected).IsProved);
    }

    [Fact]
    public void BoundsThatExcludeTheirCoefficientCannotConcealAnIncorrectInput()
    {
        var source=Curve([new(0,0,4,XBounds:new(99,100)),new(1,3,4),new(4,1,4)]);
        var projected=Curve([new(-2,0,0),new(-1,3,0),new(2,1,0)]);
        Assert.False(Prove(source,projected).IsProved);
    }

    private static BoundaryCurveCoefficients Curve(IReadOnlyList<BoundaryPole3> poles)=>new(2,[-3,-3,-3,7,7,7],poles);
    private static BoundaryProjectionCoefficientCertificate Prove(BoundaryCurveCoefficients source,BoundaryCurveCoefficients output)=>
        ProjectedBoundaryCoefficientProof.Certify(source,output,new(0,0,0),new(0,0,1),new(1,0,2),-3,7);
}
