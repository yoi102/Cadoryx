using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// The drawing sheets as pages to print (Cadoryx.wpf/Controls/DrawingPrintDocument.cs). Each page is not scaled unless a scale or fitting
/// is chosen, so a millimetre on the sheet is a millimetre on the paper when the printer has the sheet's paper.
/// <para>
/// WPF printed an XPS document whose pages each carried a print ticket with their own paper and orientation (TicketFor). Avalonia has no
/// printing; the sheets go through <see cref="Win32PrintJob"/> (the system's print dialog and GDI), and each page gets the same: a copy of
/// the dialog's settings with the sheet's paper and orientation (<see cref="PageSettings"/>), given to the printer before the page
/// (ResetDC). <see cref="Plan"/> asks the printer what it makes of each sheet before anything is printed — the paper it then has, where
/// the sheet goes on it, whether that is the sheet's paper at full size (<see cref="DrawingPrintPage.HasPaper"/>, WPF's HasPaper on the
/// validated ticket) and whether part of the sheet is cut off (<see cref="FitsPrintableArea"/>) — and <see cref="Print"/> prints the plan.
/// A page is drawn by <see cref="DrawingSheetCanvas"/> at the printer's own resolution in bands of rows (<see cref="Bands"/>), each a
/// <see cref="RenderTargetBitmap"/> of at most <see cref="BandPixels"/> pixels sent with its own StretchDIBits, so a sheet of any size is
/// printed at full resolution. A sheet still lying the other way round than the paper the printer gives (a printer that cannot turn its
/// paper) is turned a quarter anticlockwise, as a printer turns a landscape page.
/// </para>
/// </summary>
public static class DrawingPrintDocument
{
    /// <summary>The most pixels <see cref="Render"/> draws a page in one bitmap (about 190 MB in BGRA); a larger sheet is drawn at a lower
    /// resolution, for the printer to stretch. Printing (<see cref="Print"/>) draws in bands at full resolution instead.</summary>
    public const long PixelBudget=48_000_000;
    /// <summary>The most pixels of one band of a printed page (64 MB in BGRA).</summary>
    public const long BandPixels=16_000_000;
    private static readonly (string Name,double Short,double Long)[] Papers=
    [
        ("A0",841,1189),("A1",594,841),("A2",420,594),("A3",297,420),("A4",210,297),("A5",148,210)
    ];
    /// <summary>The DMPAPER_ numbers of the ISO papers Windows names (wingdi.h); A0 and A1 have none and are given by their size.</summary>
    private static short PaperNumber(string? name)=>name switch{"A2"=>66,"A3"=>8,"A4"=>9,"A5"=>11,_=>0};

    /// <summary>The scale of a sheet on paper, where its top left corner goes and the paper size, all in millimetres.</summary>
    public static (double Scale,double XMm,double YMm,double WidthMm,double HeightMm) Placement(DrawingPageLayout page,DrawingPrintOptions options)
    {
        if(!options.FitToPaper)
            return(options.ScalePercent/100,options.OffsetXMm,options.OffsetYMm,page.WidthMm,page.HeightMm);
        double width=options.PaperWidthMm,height=options.PaperHeightMm;var area=options.PrintableAreaMm??new Rect(0,0,width,height);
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

    /// <summary>
    /// The paper a sheet asks for: its ISO name when it is one (within half a millimetre), its sizes described upright, and whether the
    /// sheet lies on it (landscape). WPF's print ticket of a page (TicketFor) carried the same.
    /// </summary>
    public static DrawingPaper PaperFor(DrawingPageLayout page)
    {
        double small=Math.Min(page.WidthMm,page.HeightMm),large=Math.Max(page.WidthMm,page.HeightMm);
        var paper=Papers.FirstOrDefault(p=>Math.Abs(p.Short-small)<.5&&Math.Abs(p.Long-large)<.5);
        return new(paper.Long>0?paper.Name:null,small,large,page.WidthMm>page.HeightMm);
    }
    /// <summary>Whether the paper a printer prints on is the page's own, either way round, within a millimetre.</summary>
    public static bool HasPaper(double paperWidthMm,double paperHeightMm,DrawingPageLayout page)
    {
        if(!(paperWidthMm>0&&paperHeightMm>0))return false;
        double small=Math.Min(paperWidthMm,paperHeightMm),large=Math.Max(paperWidthMm,paperHeightMm);
        return Math.Abs(small-Math.Min(page.WidthMm,page.HeightMm))<1&&Math.Abs(large-Math.Max(page.WidthMm,page.HeightMm))<1;
    }

    /// <summary>
    /// The settings of one page (WPF: TicketFor): the person's own from the print dialog (printer, copies, colour, two-sided, the driver's
    /// choices), lying as the sheet lies. At a chosen scale the sheet keeps its own paper — an ISO paper by its DMPAPER_ number, any other
    /// (A0, A1, a custom sheet) by its size upright in tenths of a millimetre — at 100 per cent; fitting keeps the dialog's paper and scale.
    /// </summary>
    public static PrinterDevMode PageSettings(DrawingPageLayout page,PrinterDevMode dialog,bool fitToPaper)
    {
        var settings=dialog.Clone();
        settings.Orientation=page.WidthMm>page.HeightMm?PrinterDevMode.Landscape:PrinterDevMode.Portrait;
        settings.Fields|=DevModeFields.Orientation;
        if(fitToPaper)return settings;
        var paper=PaperFor(page);
        short number=PaperNumber(paper.Name);
        // A form name would stand for the dialog's paper with some drivers: the paper is said by its number or size only.
        var fields=settings.Fields&~(DevModeFields.FormName|DevModeFields.PaperLength|DevModeFields.PaperWidth);
        settings.FormName="";
        settings.PaperSize=number;
        if(number!=0){settings.PaperWidth=0;settings.PaperLength=0;fields|=DevModeFields.PaperSize;}
        else
        {
            settings.PaperWidth=(short)Math.Clamp(Math.Round(paper.ShortMm*10),1,short.MaxValue);
            settings.PaperLength=(short)Math.Clamp(Math.Round(paper.LongMm*10),1,short.MaxValue);
            fields|=DevModeFields.PaperSize|DevModeFields.PaperWidth|DevModeFields.PaperLength;
        }
        settings.Scale=100;
        settings.Fields=fields|DevModeFields.Scale;
        return settings;
    }

    /// <summary>
    /// How each sheet will be printed, asked of the printer before anything is printed: the page's settings (null without the dialog's),
    /// the paper <paramref name="prepare"/> says the printer then has, the options of that paper with the scale, fitting and offset of
    /// <paramref name="choice"/>, where the sheet goes in device pixels, whether that is the sheet's paper at full size and whether nothing
    /// is cut off.
    /// </summary>
    public static IReadOnlyList<DrawingPrintPage> Plan(IReadOnlyList<DrawingPageLayout> pages,PrinterDevMode? dialog,DrawingPrintOptions choice,
        Func<PrinterDevMode?,DrawingPrinterPaper> prepare)
    {
        var plan=new List<DrawingPrintPage>(pages.Count);
        foreach(var page in pages)
        {
            var settings=dialog is null?null:PageSettings(page,dialog,choice.FitToPaper);
            plan.Add(PagePlan(page,settings,prepare(settings),choice));
        }
        return plan;
    }
    private static DrawingPrintPage PagePlan(DrawingPageLayout page,PrinterDevMode? settings,DrawingPrinterPaper paper,DrawingPrintOptions choice)
    {
        var options=paper.Options(choice.ScalePercent,choice.FitToPaper,choice.OffsetXMm,choice.OffsetYMm);
        // At a chosen scale the sheet keeps its paper; fitting uses the paper chosen in the dialog.
        bool hasPaper=options.FitToPaper||HasPaper(paper.PaperWidthMm,paper.PaperHeightMm,page)&&paper.ScalePercent==100;
        return new(page,settings,paper,options,Place(page,options,paper),hasPaper,FitsPrintableArea(page,options));
    }

    /// <summary>
    /// Prints the plan into <paramref name="target"/>, one sheet per page: the page's settings are given to the printer before its page,
    /// and the sheet is drawn at the printer's resolution in bands of at most <paramref name="bandPixels"/> pixels. The caller ends the job.
    /// </summary>
    public static void Print(IDrawingPrintTarget target,IReadOnlyList<DrawingPrintPage> plan,long bandPixels=BandPixels)
    {
        foreach(var sheet in plan)
        {
            var paper=target.Prepare(sheet.Settings);
            // The printer has had other settings since the plan: the sheet goes where the paper it has now says.
            var at=paper==sheet.Paper?sheet.Target:PagePlan(sheet.Page,sheet.Settings,paper,sheet.Options).Target;
            target.BeginPage();
            foreach(var (top,rows) in Bands(at.Width,at.Height,bandPixels))
            {
                var bgra=RasterizeBand(sheet.Page,at.Width,at.Height,top,rows,at.Turned);
                target.DrawBand(bgra,at.Width,rows,at.X,at.Y+top,at.Width,rows);
            }
            target.EndPage();
        }
    }
    /// <summary>The bands of rows a picture of <paramref name="width"/> by <paramref name="height"/> is drawn in: from the top, at most
    /// <paramref name="bandPixels"/> pixels each (at least a row).</summary>
    public static IEnumerable<(int Top,int Rows)> Bands(int width,int height,long bandPixels=BandPixels)
    {
        int rows=(int)Math.Clamp(bandPixels/Math.Max(1,width),1,Math.Max(1,height));
        for(int top=0;top<height;top+=rows)yield return(top,Math.Min(rows,height-top));
    }

    /// <summary>
    /// Where a sheet goes on the printer's paper, in device pixels from the paper's top left corner, and whether it is turned: a sheet lying
    /// the other way round than the paper is turned a quarter anticlockwise onto it, its top to the left.
    /// </summary>
    public static DrawingSheetPlacement Place(DrawingPageLayout page,DrawingPrintOptions options,DrawingPrinterPaper printer)
    {
        var (scale,x,y,_,_)=Placement(page,options);
        double sheetWidth=page.WidthMm*scale,sheetHeight=page.HeightMm*scale;
        bool turned=page.WidthMm>page.HeightMm!=printer.PaperWidthMm>printer.PaperHeightMm&&page.WidthMm!=page.HeightMm;
        double left,top,width,height;
        if(turned){left=y;top=printer.PaperHeightMm-x-sheetWidth;width=sheetHeight;height=sheetWidth;}
        else{left=x;top=y;width=sheetWidth;height=sheetHeight;}
        double mmX=printer.DpiX/25.4,mmY=printer.DpiY/25.4;
        return new((int)Math.Round(left*mmX),(int)Math.Round(top*mmY),Math.Max(1,(int)Math.Round(width*mmX)),Math.Max(1,(int)Math.Round(height*mmY)),turned);
    }

    /// <summary>
    /// One sheet drawn for the printer in one bitmap: the bitmap of the sheet (BGRA, rows from the top, at most
    /// <paramref name="pixelBudget"/> pixels) and the rectangle of the paper it goes into, in device pixels from the paper's top left corner.
    /// </summary>
    public static PrintedSheet Render(DrawingPageLayout page,DrawingPrintOptions options,DrawingPrinterPaper printer,long pixelBudget=PixelBudget)
    {
        var at=Place(page,options,printer);
        var (bgra,pixelWidth,pixelHeight)=Rasterize(page,at.Width,at.Height,at.Turned,pixelBudget);
        return new(bgra,pixelWidth,pixelHeight,at.X,at.Y,at.Width,at.Height,at.Turned);
    }

    /// <summary>
    /// The sheet as a BGRA bitmap of <paramref name="width"/> by <paramref name="height"/> pixels (fewer when that is more than
    /// <paramref name="pixelBudget"/>, in the same proportions), turned a quarter anticlockwise when <paramref name="turned"/>.
    /// </summary>
    public static (byte[] Bgra,int Width,int Height) Rasterize(DrawingPageLayout page,int width,int height,bool turned=false,long pixelBudget=PixelBudget)
    {
        if((long)width*height>pixelBudget)
        {
            double reduce=Math.Sqrt((double)pixelBudget/((long)width*height));
            width=Math.Max(1,(int)(width*reduce));height=Math.Max(1,(int)(height*reduce));
        }
        return(RasterizeBand(page,width,height,0,height,turned),width,height);
    }
    /// <summary>
    /// Rows <paramref name="top"/> to <paramref name="top"/> + <paramref name="rows"/> of the sheet drawn as a BGRA bitmap of
    /// <paramref name="width"/> by <paramref name="height"/> pixels (turned a quarter anticlockwise when <paramref name="turned"/>):
    /// <paramref name="width"/> by <paramref name="rows"/> pixels, the same as those rows of the whole bitmap.
    /// </summary>
    public static byte[] RasterizeBand(DrawingPageLayout page,int width,int height,int top,int rows,bool turned=false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);ArgumentOutOfRangeException.ThrowIfNegativeOrZero(rows);
        if(top<0||top+rows>height)throw new ArgumentOutOfRangeException(nameof(top));
        var canvas=new DrawingSheetCanvas(page);
        double sheetWidth=turned?canvas.Height:canvas.Width,sheetHeight=turned?canvas.Width:canvas.Height;
        // The bitmap's resolution makes the sheet's device-independent size the whole picture's pixel size; the band is those rows of it.
        double rowHeight=sheetHeight/height;
        var band=new PrintedSheetVisual(canvas,turned,top*rowHeight,sheetWidth,rows*rowHeight);
        band.Measure(Size.Infinity);band.Arrange(new Rect(0,0,sheetWidth,rows*rowHeight));
        var dpi=new Vector(width*96/sheetWidth,height*96/sheetHeight);
        using var bitmap=new RenderTargetBitmap(new PixelSize(width,rows),dpi);
        bitmap.Render(band);
        var bgra=new byte[checked(width*rows*4)];
        var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
        try{bitmap.CopyPixels(new PixelRect(0,0,width,rows),pinned.AddrOfPinnedObject(),bgra.Length,width*4);}
        finally{pinned.Free();}
        if(bitmap.Format is {} format&&format==PixelFormats.Rgba8888)
            for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
        return bgra;
    }

    /// <summary>A sheet (or a band of its rows) as it goes onto the paper: drawn by its canvas, turned or not.</summary>
    private sealed class PrintedSheetVisual : Control
    {
        private readonly DrawingSheetCanvas canvas;
        private readonly bool turned;
        private readonly double top;
        public PrintedSheetVisual(DrawingSheetCanvas canvas,bool turned,double top,double width,double height)
        {
            this.canvas=canvas;this.turned=turned;this.top=top;
            Width=width;Height=height;
        }
        public override void Render(DrawingContext context)
        {
            // The band's rows move up to the top; a quarter anticlockwise puts the sheet's top left corner at the bottom left of the paper.
            var place=(turned?new Matrix(0,-1,1,0,0,canvas.Width):Matrix.Identity)*Matrix.CreateTranslation(0,-top);
            using(context.PushTransform(place))canvas.Render(context);
        }
    }
}

/// <summary>What sheets are printed into: a page's settings given to the printer, then the page drawn in bands (<see cref="Win32PrintJob"/>).</summary>
public interface IDrawingPrintTarget
{
    /// <summary>Gives the printer the settings of the next page (null: keeps its own) and returns its paper as it now is.</summary>
    DrawingPrinterPaper Prepare(PrinterDevMode? settings);
    void BeginPage();
    /// <summary>Draws a BGRA picture (rows from the top) into a rectangle of the paper in device pixels from its top left corner.</summary>
    void DrawBand(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight);
    void EndPage();
}

/// <summary>How sheets go onto paper: a scale with an offset, or fitted and centred in the printable area of the paper in the dialog. Millimetres.</summary>
public sealed record DrawingPrintOptions(double ScalePercent=100,bool FitToPaper=false,double OffsetXMm=0,double OffsetYMm=0,
    double PaperWidthMm=210,double PaperHeightMm=297,Rect? PrintableAreaMm=null);

/// <summary>The paper a sheet asks for: an ISO name when it has one, its sizes upright, and whether the sheet lies on it.</summary>
public sealed record DrawingPaper(string? Name,double ShortMm,double LongMm,bool Landscape);

/// <summary>
/// The paper of a print job in the printer's device pixels: its whole size, the printable area and the resolution, and the scale the
/// printer prints at (its driver's, 100 unless the settings make it print smaller or larger).
/// </summary>
public sealed record DrawingPrinterPaper(int PaperWidth,int PaperHeight,int PrintableX,int PrintableY,int PrintableWidth,int PrintableHeight,int DpiX,int DpiY,int ScalePercent=100)
{
    public static DrawingPrinterPaper Of(Win32PrintJob job)=>
        new(job.PaperWidth,job.PaperHeight,job.PrintableX,job.PrintableY,job.PrintableWidth,job.PrintableHeight,job.DpiX,job.DpiY);
    public double PaperWidthMm=>PaperWidth*25.4/DpiX;
    public double PaperHeightMm=>PaperHeight*25.4/DpiY;
    public Rect PrintableAreaMm=>new(PrintableX*25.4/DpiX,PrintableY*25.4/DpiY,PrintableWidth*25.4/DpiX,PrintableHeight*25.4/DpiY);
    /// <summary>The print options of this paper with the scale (or fitting) and offset chosen in the window.</summary>
    public DrawingPrintOptions Options(double scalePercent,bool fitToPaper,double offsetXMm,double offsetYMm)=>
        new(scalePercent,fitToPaper,offsetXMm,offsetYMm,PaperWidthMm,PaperHeightMm,PrintableAreaMm);
}

/// <summary>Where a sheet goes on the paper in device pixels from its top left corner, and whether it is turned a quarter anticlockwise.</summary>
public readonly record struct DrawingSheetPlacement(int X,int Y,int Width,int Height,bool Turned);

/// <summary>
/// One sheet as it will be printed: the settings given to the printer before its page (null: the dialog's as they are), the paper the
/// printer then has, the options on that paper, where the sheet goes, whether the paper is the sheet's own at full size (always with
/// fitting) and whether everything on the sheet is printed.
/// </summary>
public sealed record DrawingPrintPage(DrawingPageLayout Page,PrinterDevMode? Settings,DrawingPrinterPaper Paper,DrawingPrintOptions Options,
    DrawingSheetPlacement Target,bool HasPaper,bool FitsPrintableArea);

/// <summary>A sheet drawn for the printer: its BGRA bitmap and the rectangle of the paper it is drawn into, in device pixels.</summary>
public sealed record PrintedSheet(byte[] Bgra,int Width,int Height,int X,int Y,int TargetWidth,int TargetHeight,bool Turned);
