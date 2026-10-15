using Cadoryx.Kernel.Occt.SurfaceProof;
using Xunit;

namespace Cadoryx.Tests;

// Pending compilation. These mathematical tests do not establish native
// occurrence binding, projected parameter identity or finite material coverage.
public sealed class StoredBoundaryTransformProofTests
{
    [Theory]
    [InlineData(0,1,2,4)]
    [InlineData(1,16,-8,54)]
    [InlineData(2,11,-18,34)]
    [InlineData(3,9,-22,26)]
    [InlineData(4,16,-8,54)]
    [InlineData(5,16,-8,54)]
    [InlineData(6,13,-14,42)]
    [InlineData(7,16,-8,54)]
    [InlineData(8,16,-8,54)]
    public void StoredFormDispatchBoundsItsActualPointOperation(int form,double x,double y,double z)
    {
        var curve=Line(new(1,2,4,2),new(2,3,5,3));
        var world=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(curve,
            new(form,3,[2,0,0,0,2,0,0,0,2],new(10,-20,30)));
        Contains(world.Poles[0],x,y,z);
        Assert.Equal(new[]{2d,3d},world.Poles.Select(p=>p.Weight));
        Assert.Equal(curve.ExpandedKnots,world.ExpandedKnots);
        if(form==0)
        {
            Assert.Equal(Interval.Point(1),world.Poles[0].XBounds);
            Assert.Equal(Interval.Point(2),world.Poles[0].YBounds);
            Assert.Equal(Interval.Point(4),world.Poles[0].ZBounds);
        }
    }

    [Fact]
    public void LargeLocalValuesWithSmallStoredScaleCanStillMeetTheWorldTolerance()
    {
        // Powers of two give an independent exact world answer. No raw local
        // magnitude cutoff or unit-scale requirement is appropriate here.
        double scale=Math.ScaleB(1d,-40),huge=Math.ScaleB(1d,40);
        var local=Line(new(huge,0,4*huge),new(2*huge,0,4*huge));
        var world=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(local,
            new(6,scale,[1,0,0,0,1,0,0,0,1],new(0,0,0)));
        var projected=Line(new(1,0,0),new(2,0,0));
        var result=ProjectedBoundaryCoefficientProof.Certify(world,projected,
            new(0,0,0),new(0,0,1),new(0,0,1),-3,7);
        Assert.True(result.IsProved,result.Reason);
    }

    [Fact]
    public void StoredMatrixThenScaleRetainsTheOriginalRoundingUncertainty()
    {
        var local=Line(new(1e12,0,4),new(1e12+1,0,4));
        var world=ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(local,
            new(7,1,[1,0,0,0,1,0,0,0,1],new(-1e12,0,0)));
        var projected=Line(new(0,0,0),new(1,0,0));
        Assert.False(ProjectedBoundaryCoefficientProof.Certify(world,projected,
            new(0,0,0),new(0,0,1),new(0,0,1),-3,7).IsProved);
    }

    [Fact]
    public void UnknownStoredDispatchCannotBeTreatedAsAnAffineMatrix()
    {
        Assert.Throws<ArgumentException>(()=>ProjectedBoundaryCoefficientProof.TransformStoredCoefficients(
            Line(new(0,0,0),new(1,0,0)),new(9,1,[1,0,0,0,1,0,0,0,1],new(0,0,0))));
    }

    private static BoundaryCurveCoefficients Line(BoundaryPole3 a,BoundaryPole3 b)=>new(1,[-3,-3,7,7],[a,b]);
    private static void Contains(BoundaryPole3 pole,double x,double y,double z)
    {
        var xb=pole.XBounds??throw new InvalidOperationException("Missing X enclosure.");
        var yb=pole.YBounds??throw new InvalidOperationException("Missing Y enclosure.");
        var zb=pole.ZBounds??throw new InvalidOperationException("Missing Z enclosure.");
        Assert.InRange(x,xb.Low,xb.High);
        Assert.InRange(y,yb.Low,yb.High);
        Assert.InRange(z,zb.Low,zb.High);
    }
}
