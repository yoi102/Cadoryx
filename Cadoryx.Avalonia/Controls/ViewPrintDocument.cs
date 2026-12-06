using Avalonia.Controls;

namespace Cadoryx.Ava.Controls;

/// <summary>A picture as 32-bit BGRA, rows from the top.</summary>
public readonly record struct BgraPicture(byte[] Pixels,int Width,int Height);

/// <summary>
/// A picture of the 3D view as a page to print (2026-12-05, FreeCAD's "Print"; Cadoryx.wpf/Controls/ViewPrintDocument.cs): the picture as
/// large as fits where the printer can print, in the middle, its proportions kept. WPF made a FixedDocument for its PrintDialog; Avalonia
/// has no printing, so the page goes to the printer through the system's print dialog and GDI (<see cref="Win32PrintJob"/>), in the
/// printer's own pixels.
/// </summary>
public static class ViewPrintDocument
{
    /// <summary>
    /// Where the picture stands on the paper, in device pixels from the paper's corner: fitted into the printable area, or, for a printer
    /// that does not say where it can print, into the whole paper but a margin of 10 mm.
    /// </summary>
    public static (int X,int Y,int Width,int Height) Place(int pictureWidth,int pictureHeight,int paperWidth,int paperHeight,
        int printableX,int printableY,int printableWidth,int printableHeight,int dpiX,int dpiY)
    {
        if(pictureWidth<=0||pictureHeight<=0)throw new ArgumentOutOfRangeException(nameof(pictureWidth));
        if(paperWidth<=0||paperHeight<=0)throw new ArgumentOutOfRangeException(nameof(paperWidth));
        double x=printableX,y=printableY,width=printableWidth,height=printableHeight;
        if(!(width>0)||!(height>0))
        {
            double marginX=Math.Min(10/25.4*Math.Max(1,dpiX),paperWidth/4.0),marginY=Math.Min(10/25.4*Math.Max(1,dpiY),paperHeight/4.0);
            (x,y,width,height)=(marginX,marginY,paperWidth-2*marginX,paperHeight-2*marginY);
        }
        var (left,top,fittedWidth,fittedHeight)=Cadoryx.IO.Views.ViewPicturePdf.Fit(pictureWidth,pictureHeight,x,y,width,height);
        // Whole device pixels that stay inside the area: the size rounded down, the corner rounded up.
        int w=Math.Max(1,(int)Math.Floor(fittedWidth+1e-9)),h=Math.Max(1,(int)Math.Floor(fittedHeight+1e-9));
        int px=(int)Math.Ceiling(left-1e-9),py=(int)Math.Ceiling(top-1e-9);
        return(px,py,w,h);
    }

    /// <summary>
    /// Asks for the printer and prints the picture as a job named <paramref name="title"/>. The paper is offered lying when the
    /// picture is wider than tall. Returns the printer's name, or null when the user gave up.
    /// </summary>
    public static string? Print(Window? owner,BgraPicture picture,string title)
    {
        ArgumentNullException.ThrowIfNull(picture.Pixels);
        using var job=Win32PrintJob.Begin(owner,title,landscape:picture.Width>picture.Height);
        if(job is null)return null;
        var (x,y,width,height)=Place(picture.Width,picture.Height,job.PaperWidth,job.PaperHeight,job.PrintableX,job.PrintableY,
            job.PrintableWidth,job.PrintableHeight,job.DpiX,job.DpiY);
        job.AddPage(picture.Pixels,picture.Width,picture.Height,x,y,width,height);
        job.End();
        return job.PrinterName;
    }
}
