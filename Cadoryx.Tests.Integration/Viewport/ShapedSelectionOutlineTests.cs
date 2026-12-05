using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// 2026-12-05 (the lasso and the circle select): the outlines the viewport makes of what the mouse draws, apart from the
/// viewer. What they select is tested in the real viewport (the window tests).
/// </summary>
public sealed class ShapedSelectionOutlineTests
{
    [Theory][InlineData(6)][InlineData(16)][InlineData(28)][InlineData(100)][InlineData(240)]
    public void TheCircleIsAClosedOutlineOfDistinctPointsAtItsRadius(int radius)
    {
        var outline=OcctViewport.CircleOutline(400,300,radius);
        Assert.InRange(outline.Length,6,48);
        // No point twice in a row, the last not the first: an edge of no length cannot be drawn.
        for(int index=0;index<outline.Length;index++)Assert.NotEqual(outline[index],outline[(index+1)%outline.Length]);
        // Every point within a pixel of the circle (they are whole pixels).
        Assert.All(outline,p=>Assert.InRange(Math.Sqrt(Math.Pow(p.X-400,2)+Math.Pow(p.Y-300,2)),radius-1.0,radius+1.0));
        // All the way round: the points reach each side of the centre.
        Assert.Equal((400-radius,400+radius,300-radius,300+radius),(outline.Min(p=>p.X),outline.Max(p=>p.X),outline.Min(p=>p.Y),outline.Max(p=>p.Y)));
    }

    [Theory][InlineData(6)][InlineData(16)][InlineData(28)][InlineData(100)][InlineData(240)]
    public void TheRowsOfTheCircleCoverItFromTopToBottomWithoutGapsAndStayInsideItsSquare(int radius)
    {
        var rows=OcctViewport.CircleRows(400,300,radius);
        Assert.InRange(rows.Length,3,9);
        Assert.Equal(300-radius,rows[0].Top);Assert.Equal(300+radius,rows[^1].Bottom);
        for(int row=1;row<rows.Length;row++)Assert.Equal(rows[row-1].Bottom,rows[row].Top);
        Assert.All(rows,r=>
        {
            // Each has width and height (a rectangle without them cannot be picked with), is centred, and is inside the square.
            Assert.True(r.Right>r.Left&&r.Bottom>r.Top,r.ToString());Assert.Equal(800,r.Left+r.Right);
            Assert.True(r.Left>=400-radius&&r.Right<=400+radius,r.ToString());
            // As wide as the circle is in the middle of the row, to the pixel.
            double middle=(r.Top+r.Bottom)/2.0-300;
            Assert.InRange((r.Right-r.Left)/2.0,Math.Sqrt(Math.Max(0,radius*radius-middle*middle))-1,Math.Sqrt(Math.Max(0,radius*radius-middle*middle))+1);
        });
        // The widest row is at the middle, the outer rows are narrower.
        Assert.True(rows[rows.Length/2].Right-rows[rows.Length/2].Left>rows[0].Right-rows[0].Left);
    }

    [Fact]
    public void TheLassoIsThinnedAndAStrokeThatSurroundsNothingIsNoOutline()
    {
        // A square drawn pixel by pixel: thinned to points four pixels apart, the closing point dropped.
        var drawn=new List<(int X,int Y)>();
        for(int x=100;x<200;x++)drawn.Add((x,100));for(int y=100;y<200;y++)drawn.Add((200,y));
        for(int x=200;x>100;x--)drawn.Add((x,200));for(int y=200;y>=100;y--)drawn.Add((100,y));
        var outline=OcctViewport.LassoOutline(drawn);
        Assert.NotNull(outline);Assert.InRange(outline!.Length,90,101);Assert.NotEqual(outline[0],outline[^1]);
        for(int index=1;index<outline.Length;index++)
            Assert.True(Math.Abs(outline[index].X-outline[index-1].X)>=4||Math.Abs(outline[index].Y-outline[index-1].Y)>=4);
        Assert.Equal((100,200,100,200),(outline.Min(p=>p.X),outline.Max(p=>p.X),outline.Min(p=>p.Y),outline.Max(p=>p.Y)));
        // A wider spacing leaves fewer points; the corners' extent stays to within the spacing.
        Assert.True(OcctViewport.LassoOutline(drawn,20)!.Length<outline.Length);

        // A click, a stroke of two points, a sliver and a straight stroke surround nothing.
        Assert.Null(OcctViewport.LassoOutline([(50,50)]));Assert.Null(OcctViewport.LassoOutline([(50,50),(51,50),(50,51)]));
        Assert.Null(OcctViewport.LassoOutline([(50,50),(150,50)]));
        Assert.Null(OcctViewport.LassoOutline([(50,50),(150,52),(250,50),(150,48)]));
        Assert.Null(OcctViewport.LassoOutline([(0,0),(50,50),(100,100),(150,150)]));
        Assert.Null(OcctViewport.LassoOutline([]));
        // A triangle is the least that surrounds something.
        Assert.Equal(new[]{(0,0),(100,0),(50,80)},OcctViewport.LassoOutline([(0,0),(100,0),(50,80),(0,0)]));
    }
}
