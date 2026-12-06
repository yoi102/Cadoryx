using Avalonia;
using Cadoryx.Ava.Controls;
using Cadoryx.Db.Drawings;
using Xunit;

namespace Cadoryx.Tests.Ava.Drawings;

/// <summary>
/// Where the sheets go on paper (Cadoryx.Tests.UI/DrawingPrintTests.cs): the paper a sheet asks for, its placement at a chosen scale and
/// offset or fitted to the printable area, and whether it is cut off — the same formulas as the WPF interface. Nothing is printed.
/// </summary>
public sealed class DrawingPrintPlacementTests
{
    internal static DrawingPageLayout Page(double width,double height)=>
        DrawingPageLayout.Create(TechnicalDrawingSheet.A4Landscape("Sheet") with{WidthMm=width,HeightMm=height},1,1);

    [Theory]
    [InlineData(297,210,"A4",true)]
    [InlineData(210,297,"A4",false)]
    [InlineData(420,297,"A3",true)]
    [InlineData(1189,841,"A0",true)]
    [InlineData(500,300,null,true)]
    public void APageAsksForItsPaperAtFullSize(double width,double height,string? name,bool landscape)
    {
        var paper=DrawingPrintDocument.PaperFor(Page(width,height));
        Assert.Equal(name,paper.Name);Assert.Equal(landscape,paper.Landscape);
        Assert.Equal(Math.Min(width,height),paper.ShortMm,3);Assert.Equal(Math.Max(width,height),paper.LongMm,3);
        // The printer's paper is the page's own either way round, within a millimetre.
        Assert.True(DrawingPrintDocument.HasPaper(width,height,Page(width,height)));
        Assert.True(DrawingPrintDocument.HasPaper(height+.6,width-.6,Page(width,height)));
        Assert.False(DrawingPrintDocument.HasPaper(215.9,279.4,Page(width,height)));
        Assert.False(DrawingPrintDocument.HasPaper(0,0,Page(width,height)));
    }

    [Fact]
    public void AChosenScaleOffsetAndFittingPlaceTheSheet()
    {
        Assert.Equal((.5,10d,20d,297d,210d),DrawingPrintDocument.Placement(Page(297,210),new(50,false,10,20)));
        // An A3 sheet fitted into the printable area of upright A4 paper is turned and centred.
        var options=new DrawingPrintOptions(FitToPaper:true,PaperWidthMm:210,PaperHeightMm:297,PrintableAreaMm:new Rect(5,10,200,277));
        var (scale,x,y,width,height)=DrawingPrintDocument.Placement(Page(420,297),options);
        Assert.Equal((297d,210d),(width,height));Assert.Equal(277d/420,scale,9);Assert.Equal(10,x,6);Assert.Equal(5+(200-297*277d/420)/2,y,6);
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(420,297),options));
        // The frame of a sheet starts 8 mm from its edge: margins of 5 mm print it, margins of 12 mm cut it off.
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new Rect(5,5,287,200))));
        Assert.False(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new Rect(12,12,273,186))));
        Assert.False(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new(OffsetXMm:6,PaperWidthMm:297,PaperHeightMm:210,PrintableAreaMm:new Rect(5,5,287,200))));
        Assert.True(DrawingPrintDocument.FitsPrintableArea(Page(297,210),new()));
    }

    [Fact]
    public void ThePrintersPaperGivesTheOptionsInMillimetres()
    {
        // A4 upright at 600 dpi with margins of 1/6 inch.
        var printer=new DrawingPrinterPaper(4960,7016,100,100,4760,6816,600,600);
        Assert.Equal(209.97,printer.PaperWidthMm,2);Assert.Equal(297.01,printer.PaperHeightMm,2);
        var options=printer.Options(100,true,1,2);
        Assert.True(options.FitToPaper);Assert.Equal(1,options.OffsetXMm);Assert.Equal(2,options.OffsetYMm);
        Assert.Equal(new Rect(100*25.4/600,100*25.4/600,4760*25.4/600,6816*25.4/600),options.PrintableAreaMm);
        Assert.Equal(printer.PaperWidthMm,options.PaperWidthMm);
    }
}
