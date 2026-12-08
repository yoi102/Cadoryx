using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>The outline of a sketch region (P7, 2026-12-09): the region under a click in the 3D view is the smallest one around it.</summary>
public sealed class SketchProfileOutlineTests
{
    private static readonly System.Collections.Immutable.ImmutableArray<Point2d> Square=[new(0,0),new(10,0),new(10,10),new(0,10)];

    [Fact]
    public void ASquareHasItsArea()=>Assert.Equal(100,SketchProfileOutline.Area(Square),9);

    [Theory][InlineData(5,5,true)][InlineData(0.01,9.99,true)][InlineData(-1,5,false)][InlineData(11,5,false)][InlineData(5,10.5,false)]
    public void APointIsInsideOrOutside(double x,double y,bool inside)=>Assert.Equal(inside,SketchProfileOutline.Contains(Square,new(x,y)));

    [Fact]
    public void TheDistanceToASegmentIsMeasuredToItsNearestPoint()
    {
        Assert.Equal(3,SketchProfileOutline.DistanceToSegment(new(5,3),new(0,0),new(10,0)),9);
        Assert.Equal(5,SketchProfileOutline.DistanceToSegment(new(13,4),new(0,0),new(10,0)),9);
    }
}
