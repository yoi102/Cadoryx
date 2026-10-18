namespace Cadoryx.Rendering;

/// <summary>Maps a screen drag onto the projected world normal of a section plane.</summary>
public sealed record SectionDragProjection(double StartX,double StartY,double InitialOffset,double PixelsPerMmX,double PixelsPerMmY)
{
    public double OffsetAt(double x,double y)
    {
        double lengthSquared=PixelsPerMmX*PixelsPerMmX+PixelsPerMmY*PixelsPerMmY;
        if(!double.IsFinite(lengthSquared)||lengthSquared<1e-12)return InitialOffset;
        double offset=InitialOffset+((x-StartX)*PixelsPerMmX+(y-StartY)*PixelsPerMmY)/lengthSquared;
        return double.IsFinite(offset)?offset:InitialOffset;
    }
}
