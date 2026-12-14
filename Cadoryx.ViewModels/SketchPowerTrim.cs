using Cadoryx.Db.Sketches;

namespace Cadoryx.ViewModels;

/// <summary>
/// Power trim of the sketch canvases (TrimLine and TrimCurve with the button held, both interfaces): the press trims the piece it is on, and a
/// drag trims every further piece the pointer crosses, but only once the pointer has gone <see cref="Threshold"/> from the press, as a box
/// selection starts only then (2026-12-14: before, the hand's small movement during a click trimmed the neighbouring piece too). Positions
/// are in the canvas's device-independent pixels.
/// </summary>
public sealed class SketchPowerTrim
{
    /// <summary>How far the pointer goes from the press before a drag trims (the box selection's threshold).</summary>
    public const double Threshold=4;
    private double startX,startY;
    private bool dragging;
    private SketchEntityId? last;
    public bool IsActive {get;private set;}
    /// <summary>Whether the pointer has gone far enough from the press to trim what it crosses.</summary>
    public bool IsDragging=>IsActive&&dragging;

    /// <summary>The press at (<paramref name="x"/>, <paramref name="y"/>) on <paramref name="hit"/>: that is the piece to trim now.</summary>
    public SketchEntityId? Press(double x,double y,SketchEntityId? hit)
    {
        IsActive=true;dragging=false;startX=x;startY=y;last=hit;
        return hit;
    }
    /// <summary>The pointer at (<paramref name="x"/>, <paramref name="y"/>) over <paramref name="hit"/>: the piece to trim now, or null.</summary>
    public SketchEntityId? Move(double x,double y,SketchEntityId? hit)
    {
        if(!IsActive)return null;
        if(!dragging)
        {
            if(Math.Sqrt((x-startX)*(x-startX)+(y-startY)*(y-startY))<Threshold)return null;
            dragging=true;
        }
        // Each piece once while the pointer stays on it; leaving it and coming back trims what is there then.
        if(hit is null){last=null;return null;}
        if(hit==last)return null;
        last=hit;return hit;
    }
    /// <summary>The release, a cancel or a lost capture.</summary>
    public void End(){IsActive=false;dragging=false;last=null;}
}
