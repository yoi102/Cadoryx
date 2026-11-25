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

    public static FixedDocument Create(IEnumerable<DrawingPageLayout> pages,PrintTicket? settings=null,DrawingPrintOptions? options=null)
    {
        var document=new FixedDocument();
        foreach(var page in pages)
        {
            if(options is not null&&(options.FitToPaper||options.ScalePercent!=100||options.OffsetXMm!=0||options.OffsetYMm!=0)){document.Pages.Add(Placed(page,settings,options));continue;}
            var fixedPage=new FixedPage{Width=page.WidthMm*DevicePixelsPerMm,Height=page.HeightMm*DevicePixelsPerMm,PrintTicket=TicketFor(page,settings)};
            fixedPage.Children.Add(new DrawingSheetCanvas(page));
            var content=new PageContent();((System.Windows.Markup.IAddChild)content).AddChild(fixedPage);
            document.Pages.Add(content);
        }
        return document;
    }

    private static PageContent Placed(DrawingPageLayout page,PrintTicket? settings,DrawingPrintOptions options)
    {
        var (scale,x,y,width,height)=Placement(page,options);
        var fixedPage=new FixedPage{Width=width*DevicePixelsPerMm,Height=height*DevicePixelsPerMm};
        // Fitting keeps the paper of the dialog; a chosen scale keeps the paper of the sheet.
        fixedPage.PrintTicket=options.FitToPaper?settings?.Clone():TicketFor(page,settings);
        var canvas=new DrawingSheetCanvas(page){LayoutTransform=new System.Windows.Media.ScaleTransform(scale,scale)};
        FixedPage.SetLeft(canvas,x*DevicePixelsPerMm);FixedPage.SetTop(canvas,y*DevicePixelsPerMm);
        fixedPage.Children.Add(canvas);
        var content=new PageContent();((System.Windows.Markup.IAddChild)content).AddChild(fixedPage);return content;
    }
    /// <summary>The scale of a sheet on paper, where its top left corner goes and the paper size, all in millimetres.</summary>
    public static (double Scale,double XMm,double YMm,double WidthMm,double HeightMm) Placement(DrawingPageLayout page,DrawingPrintOptions options)
    {
        if(!options.FitToPaper)
            return(options.ScalePercent/100,options.OffsetXMm,options.OffsetYMm,page.WidthMm,page.HeightMm);
        double width=options.PaperWidthMm,height=options.PaperHeightMm;var area=options.PrintableAreaMm??new System.Windows.Rect(0,0,width,height);
        // The dialog may hold the paper the other way round than the sheet.
        if(page.WidthMm>page.HeightMm!=width>height){(width,height)=(height,width);area=new(area.Y,area.X,area.Height,area.Width);}
        double scale=Math.Min(area.Width/page.WidthMm,area.Height/page.HeightMm);
        return(scale,area.X+(area.Width-page.WidthMm*scale)/2+options.OffsetXMm,area.Y+(area.Height-page.HeightMm*scale)/2+options.OffsetYMm,width,height);
    }
    /// <summary>Whether everything drawn on the sheet lies where the printer can print; true when the printer does not say.</summary>
    public static bool FitsPrintableArea(DrawingPageLayout page,DrawingPrintOptions options)
    {
        if(options.PrintableAreaMm is not {} area||page.Lines.IsEmpty)return true;
        var (scale,x,y,width,height)=Placement(page,options);
        if(page.WidthMm>page.HeightMm!=options.PaperWidthMm>options.PaperHeightMm)area=new(area.Y,area.X,area.Height,area.Width);
        // The printable margins are those of the paper, whatever its size.
        double left=area.X,top=area.Y,paperWidth=page.WidthMm>page.HeightMm==options.PaperWidthMm>options.PaperHeightMm?options.PaperWidthMm:options.PaperHeightMm,
            paperHeight=options.PaperWidthMm+options.PaperHeightMm-paperWidth,right=paperWidth-area.Right,bottom=paperHeight-area.Bottom;
        double minX=page.Lines.Min(l=>Math.Min(l.A.X,l.B.X)),maxX=page.Lines.Max(l=>Math.Max(l.A.X,l.B.X)),minY=page.Lines.Min(l=>Math.Min(l.A.Y,l.B.Y)),maxY=page.Lines.Max(l=>Math.Max(l.A.Y,l.B.Y));
        return x+minX*scale>=left-.01&&y+minY*scale>=top-.01&&x+maxX*scale<=width-right+.01&&y+maxY*scale<=height-bottom+.01;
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

/// <summary>How sheets go onto paper: a scale with an offset, or fitted and centred in the printable area of the paper in the dialog. Millimetres.</summary>
public sealed record DrawingPrintOptions(double ScalePercent=100,bool FitToPaper=false,double OffsetXMm=0,double OffsetYMm=0,
    double PaperWidthMm=210,double PaperHeightMm=297,System.Windows.Rect? PrintableAreaMm=null);
