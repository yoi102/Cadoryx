using System.Buffers.Binary;
using System.Text;
using Cadoryx.Ava.Controls;
using Cadoryx.Db.Drawings;
using Cadoryx.Tests.Ava.Drawings;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// Each drawing sheet printed on its own paper, lying as it lies (WPF: DrawingPrintDocument.TicketFor, a print ticket per page): the
/// settings each page gives the printer, what the printer is asked before printing, and where each sheet goes. The printer here is made
/// up; nothing is printed.
/// </summary>
public sealed class DrawingSheetPaperTests
{
    private static DrawingPageLayout Page(double width,double height)=>DrawingPrintPlacementTests.Page(width,height);
    private static readonly byte[] DriverPart=[..Enumerable.Range(1,16).Select(i=>(byte)i)];

    /// <summary>What a print dialog returns: a plotter on upright A4 named as a form, at 70 per cent, three copies, and the driver's own part.</summary>
    internal static PrinterDevMode Dialog()
    {
        var bytes=new byte[PrinterDevMode.PublicSize+DriverPart.Length];
        Encoding.Unicode.GetBytes("Plotter").CopyTo(bytes,0);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(64),0x0401);BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(66),0x0600);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(68),PrinterDevMode.PublicSize);BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(70),(ushort)DriverPart.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(72),(uint)(DevModeFields.Orientation|DevModeFields.PaperSize|DevModeFields.Scale|DevModeFields.Copies|DevModeFields.FormName));
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(76),PrinterDevMode.Portrait);BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(78),9);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(84),70);BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(86),3);
        Encoding.Unicode.GetBytes("A4").CopyTo(bytes,102);
        DriverPart.CopyTo(bytes,PrinterDevMode.PublicSize);
        return new PrinterDevMode(bytes);
    }

    /// <summary>
    /// A printer that takes what the settings ask (a paper by its DMPAPER_ number or its size, the orientation) unless it lacks the paper
    /// (then upright A4) or cannot turn its paper; margins of 4 mm; the scale its driver keeps.
    /// </summary>
    internal sealed class Printer(int dpi=600,Func<double,double,bool>? has=null,bool turns=true,int scale=100)
    {
        public List<PrinterDevMode?> Asked {get;}=[];
        public DrawingPrinterPaper Prepare(PrinterDevMode? settings)
        {
            Asked.Add(settings?.Clone());
            double small=210,large=297;bool landscape=false;
            if(settings is not null)
            {
                (small,large)=settings.PaperSize switch{8=>(297d,420d),9=>(210d,297d),11=>(148d,210d),66=>(420d,594d),0=>(settings.PaperWidth/10.0,settings.PaperLength/10.0),_=>(210d,297d)};
                if(!(has?.Invoke(small,large)??true))(small,large)=(210,297);
                landscape=turns&&settings.Orientation==PrinterDevMode.Landscape;
            }
            double width=landscape?large:small,height=landscape?small:large;
            int Pixels(double mm)=>(int)Math.Round(mm*dpi/25.4);
            int margin=Pixels(4);
            return new(Pixels(width),Pixels(height),margin,margin,Pixels(width)-2*margin,Pixels(height)-2*margin,dpi,dpi,scale);
        }
    }

    [Theory]
    [InlineData(420,297,8,0,0,true)]       // A3 lying
    [InlineData(210,297,9,0,0,false)]      // A4 upright
    [InlineData(210,148,11,0,0,true)]      // A5 lying
    [InlineData(594,420,66,0,0,true)]      // A2 lying
    [InlineData(1189,841,0,8410,11890,true)]// A0 has no DMPAPER_ number: its size upright in tenths of a millimetre
    [InlineData(594,841,0,5940,8410,false)] // A1 upright
    [InlineData(500,300,0,3000,5000,true)] // a sheet of its own size
    public void EachSheetsSettingsHaveItsPaperAndOrientationAndKeepTheRestOfTheDialogs(double width,double height,int number,int paperWidth,int paperLength,bool landscape)
    {
        var dialog=Dialog();var before=dialog.ToArray();
        var settings=DrawingPrintDocument.PageSettings(Page(width,height),dialog,fitToPaper:false);
        Assert.Equal(landscape?PrinterDevMode.Landscape:PrinterDevMode.Portrait,settings.Orientation);
        Assert.Equal(number,settings.PaperSize);Assert.Equal(paperWidth,settings.PaperWidth);Assert.Equal(paperLength,settings.PaperLength);
        // At full size (WPF: PageScalingFactor 100); the form name of the dialog's paper is not sent with another paper.
        Assert.Equal(100,settings.Scale);Assert.Equal("",settings.FormName);
        var expected=DevModeFields.Orientation|DevModeFields.PaperSize|DevModeFields.Scale|DevModeFields.Copies|(number==0?DevModeFields.PaperWidth|DevModeFields.PaperLength:0);
        Assert.Equal(expected,settings.Fields);
        // The person's own settings stay: the printer, copies, the driver's part.
        Assert.Equal("Plotter",settings.DeviceName);Assert.Equal(3,settings.Copies);
        Assert.Equal(PrinterDevMode.PublicSize,settings.Size);Assert.Equal(DriverPart,settings.DriverPart.ToArray());
        Assert.Equal(before,dialog.ToArray());
    }

    [Fact]
    public void FittingKeepsTheDialogsPaperAndScaleAndTurnsItAsTheSheetLies()
    {
        var settings=DrawingPrintDocument.PageSettings(Page(420,297),Dialog(),fitToPaper:true);
        Assert.Equal(PrinterDevMode.Landscape,settings.Orientation);
        Assert.Equal(9,settings.PaperSize);Assert.Equal("A4",settings.FormName);Assert.Equal(70,settings.Scale);
        Assert.Equal(Dialog().Fields,settings.Fields);
        Assert.Equal(PrinterDevMode.Portrait,DrawingPrintDocument.PageSettings(Page(210,297),Dialog(),fitToPaper:true).Orientation);
    }

    [Fact]
    public void TheSettingsReadBackWhatADevModeHolds()
    {
        var created=PrinterDevMode.Create(landscape:true);
        Assert.Equal(PrinterDevMode.PublicSize,created.Size);Assert.Equal(0,created.DriverExtra);
        Assert.Equal(DevModeFields.Orientation,created.Fields);Assert.Equal(PrinterDevMode.Landscape,created.Orientation);
        // A DEVMODE shorter than its sizes say is refused; a longer block (GlobalSize) is cut to them.
        var bytes=Dialog().ToArray();
        Assert.Throws<ArgumentException>(()=>new PrinterDevMode(bytes.AsSpan(0,200)));
        Assert.Equal(bytes,new PrinterDevMode([..bytes,0,0,0,0]).ToArray());
    }

    [Fact]
    public void EverySheetIsPreparedWithItsOwnSettingsAndPlacedOnItsOwnPaper()
    {
        var pages=new[]{Page(297,210),Page(297,420),Page(1189,841)};
        var printer=new Printer();var dialog=Dialog();
        var plan=DrawingPrintDocument.Plan(pages,dialog,new DrawingPrintOptions(100,false,2,3),printer.Prepare);
        Assert.Equal(3,plan.Count);
        // The printer was asked once a sheet, before anything was printed, with that sheet's settings.
        Assert.Equal(3,printer.Asked.Count);
        for(int i=0;i<3;i++)
        {
            Assert.Equal(DrawingPrintDocument.PageSettings(pages[i],dialog,false).ToArray(),printer.Asked[i]!.ToArray());
            Assert.Equal(printer.Asked[i]!.ToArray(),plan[i].Settings!.ToArray());
            Assert.Same(pages[i],plan[i].Page);
        }
        double mm=600/25.4;
        // A4 lying on A4 lying, at full size, the offset from the paper's corner: not turned.
        Assert.Equal(new DrawingSheetPlacement((int)Math.Round(2*mm),(int)Math.Round(3*mm),(int)Math.Round(297*mm),(int)Math.Round(210*mm),false),plan[0].Target);
        Assert.Equal(297,plan[0].Paper.PaperWidthMm,1);Assert.Equal(210,plan[0].Paper.PaperHeightMm,1);
        // A3 upright on A3 upright; A0 lying on A0 lying (by its size).
        Assert.Equal(((int)Math.Round(297*mm),(int)Math.Round(420*mm),false),(plan[1].Target.Width,plan[1].Target.Height,plan[1].Target.Turned));
        Assert.Equal(420,plan[1].Paper.PaperHeightMm,1);
        Assert.Equal(((int)Math.Round(1189*mm),(int)Math.Round(841*mm),false),(plan[2].Target.Width,plan[2].Target.Height,plan[2].Target.Turned));
        Assert.Equal(1189,plan[2].Paper.PaperWidthMm,1);
        Assert.All(plan,p=>Assert.True(p.HasPaper));Assert.All(plan,p=>Assert.True(p.FitsPrintableArea));
        // The options of each page are those of its own paper.
        Assert.Equal(plan[2].Paper.PrintableAreaMm,plan[2].Options.PrintableAreaMm);Assert.Equal(1189,plan[2].Options.PaperWidthMm,1);
    }

    [Fact]
    public void APaperThePrinterLacksAtAChosenScaleIsSaidBeforePrinting()
    {
        // Only A4: the A3 sheet comes out on A4 (WPF: the validated ticket's media size is not the page's).
        var pages=new[]{Page(297,210),Page(420,297)};
        var plan=DrawingPrintDocument.Plan(pages,Dialog(),new DrawingPrintOptions(),new Printer(has:(small,large)=>small==210&&large==297).Prepare);
        Assert.True(plan[0].HasPaper);Assert.False(plan[1].HasPaper);
        Assert.Equal(297,plan[1].Paper.PaperWidthMm,1);
        // Fitting uses the dialog's paper: nothing is missing.
        var fitted=DrawingPrintDocument.Plan(pages,Dialog(),new DrawingPrintOptions(FitToPaper:true),new Printer(has:(small,large)=>small==210&&large==297).Prepare);
        Assert.All(fitted,p=>Assert.True(p.HasPaper));
        // A driver that keeps printing at 70 per cent does not print the sheet at full size (WPF: PageScalingFactor not 100).
        var scaled=DrawingPrintDocument.Plan(pages,Dialog(),new DrawingPrintOptions(),new Printer(scale:70).Prepare);
        Assert.All(scaled,p=>Assert.False(p.HasPaper));
    }

    [Fact]
    public void ASheetLyingTheOtherWayThanThePaperIsTurnedOnlyWhenThePrinterCannotTurnItsPaper()
    {
        var pages=new[]{Page(297,210)};
        var turning=DrawingPrintDocument.Plan(pages,Dialog(),new DrawingPrintOptions(),new Printer().Prepare);
        Assert.False(turning[0].Target.Turned);
        var fixedPaper=DrawingPrintDocument.Plan(pages,Dialog(),new DrawingPrintOptions(),new Printer(turns:false).Prepare);
        Assert.True(fixedPaper[0].Target.Turned);Assert.True(fixedPaper[0].HasPaper);
        // Without the dialog's settings the printer keeps its own paper (upright A4) for every sheet.
        var printer=new Printer();
        var plain=DrawingPrintDocument.Plan(pages,null,new DrawingPrintOptions(),printer.Prepare);
        Assert.Null(plain[0].Settings);Assert.Null(Assert.Single(printer.Asked));Assert.True(plain[0].Target.Turned);
    }

    [Fact]
    public void FittingPlacesEachSheetInThePrintableAreaOfThePaperLyingAsItLies()
    {
        var page=Page(420,297);
        var plan=DrawingPrintDocument.Plan([page],Dialog(),new DrawingPrintOptions(FitToPaper:true),new Printer().Prepare);
        var sheet=plan[0];
        Assert.Equal(PrinterDevMode.Landscape,sheet.Settings!.Orientation);Assert.False(sheet.Target.Turned);
        // A4 lying, margins 4 mm: the sheet fills the printable height and stands in the middle.
        var area=sheet.Paper.PrintableAreaMm;
        double scale=Math.Min(area.Width/420,area.Height/297);
        double mm=600/25.4;
        Assert.Equal((int)Math.Round(420*scale*mm),sheet.Target.Width);
        Assert.Equal((int)Math.Round((area.X+(area.Width-420*scale)/2)*mm),sheet.Target.X);
        Assert.True(sheet.FitsPrintableArea);
    }

    [Fact]
    public void APageIsDrawnInBandsOfRowsWithinTheirBudget()
    {
        // A0 at 600 dpi: 558 million pixels, in bands of at most 16 million.
        var bands=DrawingPrintDocument.Bands(19866,28087).ToArray();
        Assert.True(bands.Length>30);
        Assert.All(bands,b=>Assert.True((long)b.Rows*19866<=DrawingPrintDocument.BandPixels));
        int next=0;foreach(var (top,rows) in bands){Assert.Equal(next,top);Assert.True(rows>0);next=top+rows;}
        Assert.Equal(28087,next);
        // At least a row at a time; nothing for an empty picture.
        Assert.Equal(3,DrawingPrintDocument.Bands(20_000_000,3).Count());
        Assert.Empty(DrawingPrintDocument.Bands(100,0));
    }
}
