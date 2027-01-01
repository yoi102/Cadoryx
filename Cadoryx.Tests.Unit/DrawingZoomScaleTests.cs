using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

public sealed class DrawingZoomScaleTests
{
    [Fact]
    public void EndpointsAndDefaultRoundTripExactly()
    {
        Assert.Equal(DrawingZoomScale.MinZoom,DrawingZoomScale.FromSlider(0),12);
        Assert.Equal(DrawingZoomScale.MaxZoom,DrawingZoomScale.FromSlider(1),12);
        Assert.Equal(0,DrawingZoomScale.ToSlider(DrawingZoomScale.MinZoom),12);
        Assert.Equal(1,DrawingZoomScale.ToSlider(DrawingZoomScale.MaxZoom),12);
        foreach(double zoom in new[]{0.2,0.4,0.55,1.0,1.5,2.0,5.0,10.0})
            Assert.Equal(zoom,DrawingZoomScale.FromSlider(DrawingZoomScale.ToSlider(zoom)),12);
    }

    [Fact]
    public void EverydayRangeUsesGenerousTrackTravelAndIsStrictlyMonotonic()
    {
        double prev=DrawingZoomScale.FromSlider(0);
        for(int i=1;i<=100;i++)
        {
            double next=DrawingZoomScale.FromSlider(i/100.0);
            Assert.True(next>prev);prev=next;
        }
        // Everyday 40% to 200% range should span at least 35% of the track (linear [0.2, 10] gave only 16%).
        double span=DrawingZoomScale.ToSlider(2.0)-DrawingZoomScale.ToSlider(0.4);
        Assert.True(span>0.35,$"Expected >0.35 slider travel for 40%–200%, got {span:0.###}");
    }

    [Fact]
    public void OutOfRangeAndNonFiniteInputsAreClampedSafely()
    {
        Assert.Equal(DrawingZoomScale.MinZoom,DrawingZoomScale.FromSlider(-1),12);
        Assert.Equal(DrawingZoomScale.MaxZoom,DrawingZoomScale.FromSlider(5),12);
        Assert.Equal(DrawingZoomScale.MinZoom,DrawingZoomScale.FromSlider(double.NaN),12);
        Assert.Equal(0,DrawingZoomScale.ToSlider(0.01),12);
        Assert.Equal(1,DrawingZoomScale.ToSlider(50),12);
        Assert.Equal(DrawingZoomScale.ToSlider(DrawingZoomScale.DefaultZoom),DrawingZoomScale.ToSlider(double.NaN),12);
    }
}
