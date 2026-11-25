using System.Printing;
using System.Windows.Documents;
using System.Windows.Xps.Packaging;
using Cadoryx.Db.Drawings;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests.UI;

/// <summary>What is sent to the printer, checked by writing it to an XPS file instead of paper.</summary>
public sealed class DrawingPrintTests
{
    private static DrawingPageLayout Page(double width,double height)=>
        DrawingPageLayout.Create(TechnicalDrawingSheet.A4Landscape("Sheet") with{WidthMm=width,HeightMm=height},1,1);

    [Theory]
    [InlineData(297,210,PageMediaSizeName.ISOA4,PageOrientation.Landscape)]
    [InlineData(210,297,PageMediaSizeName.ISOA4,PageOrientation.Portrait)]
    [InlineData(420,297,PageMediaSizeName.ISOA3,PageOrientation.Landscape)]
    [InlineData(1189,841,PageMediaSizeName.ISOA0,PageOrientation.Landscape)]
    [InlineData(500,300,null,PageOrientation.Landscape)]
    public void APageAsksForItsPaperAtFullSize(double width,double height,PageMediaSizeName? paper,PageOrientation orientation)
    {
        var ticket=DrawingPrintDocument.TicketFor(Page(width,height),new PrintTicket{CopyCount=3,PageScalingFactor=70,PagesPerSheet=2});
        Assert.Equal(orientation,ticket.PageOrientation);Assert.Equal(100,ticket.PageScalingFactor);Assert.Equal(1,ticket.PagesPerSheet);
        Assert.Equal(3,ticket.CopyCount);
        if(paper is not null)Assert.Equal(paper,ticket.PageMediaSize.PageMediaSizeName);
        Assert.Equal(Math.Min(width,height),ticket.PageMediaSize.Width!.Value/96*25.4,3);
        Assert.Equal(Math.Max(width,height),ticket.PageMediaSize.Height!.Value/96*25.4,3);
        Assert.True(DrawingPrintDocument.HasPaper(ticket,Page(width,height)));
        Assert.False(DrawingPrintDocument.HasPaper(new PrintTicket{PageMediaSize=new(PageMediaSizeName.NorthAmericaLetter,816,1056)},Page(width,height)));
        Assert.False(DrawingPrintDocument.HasPaper(new PrintTicket(),Page(width,height)));
        ticket.PageScalingFactor=94;Assert.False(DrawingPrintDocument.HasPaper(ticket,Page(width,height)));
    }

    [Fact]
    public void AChosenScaleOffsetAndFittingPlaceTheSheet()
    {
        Assert.Equal((.5,10d,20d,297d,210d),DrawingPrintDocument.Placement(Page(297,210),new(50,false,10,20)));
        // An A3 sheet fitted into the printable area of upright A4 paper is turned and centred.
        var options=new DrawingPrintOptions(FitToPaper:true,PaperWidthMm:210,PaperHeightMm:297,PrintableAreaMm:new(5,10,200,277));
        var (scale,x,y,width,height)=DrawingPrintDocument.Placement(Page(420,297),options);
        Assert.Equal((297d,210d),(width,height));Assert.Equal(277d/420,scale,9);Assert.Equal(10,x,6);Assert.Equal(5+(200-297*277d/420)/2,y,6);
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(420,297),options));
        // The frame of a sheet starts 8 mm from its edge: margins of 5 mm print it, margins of 12 mm cut it off.
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new(5,5,287,200))));
        Assert.False(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new(12,12,273,186))));
        Assert.False(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(OffsetXMm:6,PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new(5,5,287,200))));
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new()));
    }

    [Fact]
    public void EveryPageKeepsItsOwnSizeAndSettingsInTheJob()
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            string path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),$"cadoryx-print-{Guid.NewGuid():N}.xps");
            try
            {
                using(var package=new XpsDocument(path,FileAccess.ReadWrite))
                    XpsDocument.CreateXpsDocumentWriter(package).Write(DrawingPrintDocument.Create([Page(297,210),Page(420,297)]));
                using var read=new XpsDocument(path,FileAccess.Read);
                var pages=read.FixedDocumentSequenceReader!.FixedDocuments.Single().FixedPages;
                Assert.Equal(2,pages.Count);
                Assert.Equal(PageMediaSizeName.ISOA4,pages[0].PrintTicket!.PageMediaSize.PageMediaSizeName);
                Assert.Equal(PageMediaSizeName.ISOA3,pages[1].PrintTicket!.PageMediaSize.PageMediaSizeName);
                Assert.All(pages,p=>{Assert.Equal(PageOrientation.Landscape,p.PrintTicket!.PageOrientation);Assert.Equal(100,p.PrintTicket.PageScalingFactor);});
                var sizes=read.GetFixedDocumentSequence().References.Single().GetDocument(false)!.Pages.Select(p=>p.GetPageRoot(false)).ToArray();
                Assert.Equal(297,sizes[0].Width/96*25.4,2);Assert.Equal(210,sizes[0].Height/96*25.4,2);
                Assert.Equal(420,sizes[1].Width/96*25.4,2);Assert.Equal(297,sizes[1].Height/96*25.4,2);
            }
            catch(Exception error){failure=error;}
            finally{File.Delete(path);}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        Assert.Null(failure);
    }
}
