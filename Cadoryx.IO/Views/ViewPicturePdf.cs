using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace Cadoryx.IO.Views;

/// <summary>
/// A picture of the 3D view as a one-page PDF (2026-12-05, FreeCAD's "Export PDF"): an A4 page turned the way the picture
/// is, the picture as large as fits inside the margins, in the middle.
/// </summary>
public static class ViewPicturePdf
{
    public const double ShortSideMm=210,LongSideMm=297,MarginMm=10;

    /// <summary>The page for a picture of this size in pixels: lying when the picture is wider than tall.</summary>
    public static (double WidthMm,double HeightMm) Page(int pixelWidth,int pixelHeight)
    {
        if(pixelWidth<=0)throw new ArgumentOutOfRangeException(nameof(pixelWidth));
        if(pixelHeight<=0)throw new ArgumentOutOfRangeException(nameof(pixelHeight));
        return pixelWidth>pixelHeight?(LongSideMm,ShortSideMm):(ShortSideMm,LongSideMm);
    }

    /// <summary>
    /// Where a picture goes inside a rectangle: as large as fits without changing its proportions, in the middle.
    /// Any unit; the result is in the unit of the rectangle.
    /// </summary>
    public static (double X,double Y,double Width,double Height) Fit(double pictureWidth,double pictureHeight,double x,double y,double width,double height)
    {
        if(!(pictureWidth>0)||!(pictureHeight>0))throw new ArgumentOutOfRangeException(nameof(pictureWidth));
        if(!(width>0)||!(height>0))throw new ArgumentOutOfRangeException(nameof(width));
        double scale=Math.Min(width/pictureWidth,height/pictureHeight);
        double w=pictureWidth*scale,h=pictureHeight*scale;
        return(x+(width-w)/2,y+(height-h)/2,w,h);
    }

    /// <summary>Writes <paramref name="picturePath"/> (PNG, JPEG or BMP) to <paramref name="path"/>, replacing a file that is there.</summary>
    public static void Write(string picturePath,string path,string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(picturePath);ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var pdf=new PdfDocument();
        pdf.Info.Title=title??"";pdf.Info.Creator="Cadoryx";
        using var image=XImage.FromFile(picturePath);
        var (pageWidth,pageHeight)=Page(image.PixelWidth,image.PixelHeight);
        var page=pdf.AddPage();page.Width=XUnit.FromMillimeter(pageWidth);page.Height=XUnit.FromMillimeter(pageHeight);
        var (x,y,width,height)=Fit(image.PixelWidth,image.PixelHeight,MarginMm,MarginMm,pageWidth-2*MarginMm,pageHeight-2*MarginMm);
        using(var graphics=XGraphics.FromPdfPage(page))
            graphics.DrawImage(image,XUnit.FromMillimeter(x).Point,XUnit.FromMillimeter(y).Point,XUnit.FromMillimeter(width).Point,XUnit.FromMillimeter(height).Point);
        // Written beside the target first: a failure half way leaves a file that was there as it was.
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{pdf.Save(temporary);File.Move(temporary,path,true);}
        finally{try{File.Delete(temporary);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
