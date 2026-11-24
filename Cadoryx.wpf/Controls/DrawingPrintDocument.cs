using System.Printing;
using System.Windows.Documents;
using Cadoryx.Db.Drawings;

namespace Cadoryx.wpf.Controls;

/// <summary>The drawing sheets as pages to print: each page carries its own paper size and orientation and is not scaled, so a
/// millimetre on the sheet is a millimetre on the paper when the printer has that paper.</summary>
public static class DrawingPrintDocument
{
    private const double DevicePixelsPerMm=DrawingSheetCanvas.PixelsPerMm;
    private static readonly (PageMediaSizeName Name,double Short,double Long)[] Papers=
    [
        (PageMediaSizeName.ISOA0,841,1189),(PageMediaSizeName.ISOA1,594,841),(PageMediaSizeName.ISOA2,420,594),
        (PageMediaSizeName.ISOA3,297,420),(PageMediaSizeName.ISOA4,210,297),(PageMediaSizeName.ISOA5,148,210)
    ];

    public static FixedDocument Create(IEnumerable<DrawingPageLayout> pages,PrintTicket? settings=null)
    {
        var document=new FixedDocument();
        foreach(var page in pages)
        {
            var fixedPage=new FixedPage{Width=page.WidthMm*DevicePixelsPerMm,Height=page.HeightMm*DevicePixelsPerMm,PrintTicket=TicketFor(page,settings)};
            fixedPage.Children.Add(new DrawingSheetCanvas(page));
            var content=new PageContent();((System.Windows.Markup.IAddChild)content).AddChild(fixedPage);
            document.Pages.Add(content);
        }
        return document;
    }

    /// <summary>The print settings of one page: the person's own (copies, colour, two-sided), with the paper, orientation and
    /// scale the sheet needs.</summary>
    public static PrintTicket TicketFor(DrawingPageLayout page,PrintTicket? settings=null)
    {
        var ticket=settings?.Clone()??new PrintTicket();
        double small=Math.Min(page.WidthMm,page.HeightMm),large=Math.Max(page.WidthMm,page.HeightMm);
        var paper=Papers.FirstOrDefault(p=>Math.Abs(p.Short-small)<.5&&Math.Abs(p.Long-large)<.5);
        // A paper is described upright; the orientation turns the page on it.
        ticket.PageMediaSize=paper.Long>0?new(paper.Name,small*DevicePixelsPerMm,large*DevicePixelsPerMm):new(small*DevicePixelsPerMm,large*DevicePixelsPerMm);
        ticket.PageOrientation=page.WidthMm>page.HeightMm?PageOrientation.Landscape:PageOrientation.Portrait;
        ticket.PageScalingFactor=100;
        ticket.PagesPerSheet=1;
        return ticket;
    }

    /// <summary>Whether the settings a printer accepted still have the page's paper, within a millimetre.</summary>
    public static bool HasPaper(PrintTicket accepted,DrawingPageLayout page)
    {
        if(accepted.PageMediaSize is not {Width:{} width,Height:{} height})return false;
        double small=Math.Min(width,height)/DevicePixelsPerMm,large=Math.Max(width,height)/DevicePixelsPerMm;
        return Math.Abs(small-Math.Min(page.WidthMm,page.HeightMm))<1&&Math.Abs(large-Math.Max(page.WidthMm,page.HeightMm))<1&&
            accepted.PageScalingFactor is null or 100;
    }
}
