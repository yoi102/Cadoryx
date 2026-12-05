using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// A picture of the 3D view as a page to print (2026-12-05, FreeCAD's "Print"): the picture as large as fits where the printer
/// can print, in the middle, its proportions kept.
/// </summary>
public static class ViewPrintDocument
{
    /// <summary>One page of <paramref name="paper"/> (in 1/96 inch) with the picture fitted into <paramref name="printable"/>.</summary>
    public static FixedDocument Create(BitmapSource picture,Size paper,Rect printable)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if(!(paper.Width>0)||!(paper.Height>0))throw new ArgumentOutOfRangeException(nameof(paper));
        // A printer that does not say where it can print: the whole paper but a margin of 10 mm.
        const double margin=10/25.4*96;
        if(printable.IsEmpty||!(printable.Width>0)||!(printable.Height>0))
            printable=new(Math.Min(margin,paper.Width/4),Math.Min(margin,paper.Height/4),paper.Width-2*Math.Min(margin,paper.Width/4),paper.Height-2*Math.Min(margin,paper.Height/4));
        var (x,y,width,height)=Cadoryx.IO.Views.ViewPicturePdf.Fit(picture.PixelWidth,picture.PixelHeight,printable.X,printable.Y,printable.Width,printable.Height);
        var page=new FixedPage{Width=paper.Width,Height=paper.Height,Background=Brushes.White};
        var image=new Image{Source=picture,Width=width,Height=height,Stretch=Stretch.Fill};
        RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
        FixedPage.SetLeft(image,x);FixedPage.SetTop(image,y);page.Children.Add(image);
        var content=new PageContent();((System.Windows.Markup.IAddChild)content).AddChild(page);
        var document=new FixedDocument();document.DocumentPaginator.PageSize=paper;document.Pages.Add(content);
        return document;
    }

    /// <summary>
    /// Asks for the printer and prints the picture as a job named <paramref name="title"/>. The paper is offered lying when the
    /// picture is wider than tall. Returns the printer's name, or null when the user gave up.
    /// </summary>
    public static string? Print(Window? owner,BitmapSource picture,string title)
    {
        ArgumentNullException.ThrowIfNull(picture);
        var dialog=new PrintDialog();
        dialog.PrintTicket.PageOrientation=picture.PixelWidth>picture.PixelHeight?System.Printing.PageOrientation.Landscape:System.Printing.PageOrientation.Portrait;
        if(dialog.ShowDialog()!=true)return null;
        var paper=new Size(dialog.PrintableAreaWidth,dialog.PrintableAreaHeight);
        var area=dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket).PageImageableArea;
        var printable=area is null?Rect.Empty:new Rect(area.OriginWidth,area.OriginHeight,area.ExtentWidth,area.ExtentHeight);
        dialog.PrintDocument(Create(picture,paper,printable).DocumentPaginator,title);
        return dialog.PrintQueue.FullName;
    }
}
