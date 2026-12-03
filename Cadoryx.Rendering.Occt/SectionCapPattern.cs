using Cadoryx.Rendering;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// The tile a section cap is drawn with when it has a pattern: <see cref="Size"/> square pixels, RGBA, repeated along the plane. The
/// background is the fill color (with its alpha) or, without a fill, fully transparent; the pattern is drawn in its own opaque color.
/// </summary>
public static class SectionCapPattern
{
    public const int Size=16,LineWidth=2;

    /// <summary>Whether the pixel at (x, y) of the tile belongs to the pattern.</summary>
    public static bool IsPattern(SectionHatch hatch,int x,int y)
    {
        if(x is <0 or >=Size||y is <0 or >=Size)throw new ArgumentOutOfRangeException(x<0||x>=Size?nameof(x):nameof(y));
        bool slash=(x+y)%Size<LineWidth,backslash=(x-y+Size)%Size<LineWidth,row=y%Size<LineWidth,column=x%Size<LineWidth;
        return hatch switch
        {
            SectionHatch.Diagonal45=>slash,
            SectionHatch.Diagonal135=>backslash,
            SectionHatch.CrossDiagonal=>slash||backslash,
            SectionHatch.Grid=>row||column,
            SectionHatch.Horizontal=>row,
            SectionHatch.Vertical=>column,
            SectionHatch.Checkerboard=>(x/(Size/2)+y/(Size/2))%2==0,
            _=>throw new ArgumentOutOfRangeException(nameof(hatch))
        };
    }

    /// <summary>The tile as RGBA bytes, row by row.</summary>
    public static byte[] Pixels(SectionCapAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);appearance.Validate();
        if(!appearance.Pattern)throw new ArgumentException("The cap has no pattern.",nameof(appearance));
        uint background=appearance.Fill?appearance.FillArgb:0;
        var pixels=new byte[Size*Size*4];
        for(int y=0;y<Size;y++)
            for(int x=0;x<Size;x++)
            {
                uint argb=IsPattern(appearance.Hatch,x,y)?appearance.PatternArgb:background;
                int i=(y*Size+x)*4;
                pixels[i]=(byte)(argb>>16);pixels[i+1]=(byte)(argb>>8);pixels[i+2]=(byte)argb;pixels[i+3]=(byte)(argb>>24);
            }
        return pixels;
    }
}
