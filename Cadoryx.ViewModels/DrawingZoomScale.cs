namespace Cadoryx.ViewModels;

/// <summary>
/// Logarithmic mapping between a normalized slider track [0, 1] and the drawing sheet's zoom factor [0.2, 10].
/// Equal slider travel gives equal percentage changes so everyday zooms (40%–200%) occupy a generous part of the track.
/// </summary>
public static class DrawingZoomScale
{
    public const double MinZoom=0.2;
    public const double MaxZoom=10.0;
    public const double DefaultZoom=0.55;
    private static readonly double LogRatio=Math.Log(MaxZoom/MinZoom);

    public static double FromSlider(double position)
    {
        double t=Math.Clamp(double.IsFinite(position)?position:0,0,1);
        return MinZoom*Math.Exp(t*LogRatio);
    }

    public static double ToSlider(double zoom)
    {
        if(!double.IsFinite(zoom))return ToSlider(DefaultZoom);
        double clamped=Math.Clamp(zoom,MinZoom,MaxZoom);
        return Math.Log(clamped/MinZoom)/LogRatio;
    }
}
