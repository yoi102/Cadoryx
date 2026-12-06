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
/// WPF printed an XPS document whose pages each carried a print ticket with their own paper and orientation. Avalonia has no printing; the
/// sheets go through <see cref="Win32PrintJob"/> (the system's print dialog and GDI), where a job has the one paper chosen in the dialog.
/// Each page is drawn by <see cref="DrawingSheetCanvas"/> into a bitmap at the printer's resolution (<see cref="RenderTargetBitmap"/>,
/// BGRA through CopyPixels) and placed on the paper as <see cref="Placement"/> says; a sheet lying the other way round than the paper is
/// turned a quarter anticlockwise, as a printer turns a landscape page. Before printing, the window asks when a sheet's paper is not the
/// printer's (<see cref="HasPaper"/>) and when part of a sheet would be cut off (<see cref="FitsPrintableArea"/>).
/// </para>
/// </summary>
public static class DrawingPrintDocument
{
    /// <summary>The most pixels one page's bitmap may have (about 190 MB in BGRA). A larger sheet at the printer's resolution is drawn at
    /// a lower one and stretched by the printer driver.</summary>
    public const long PixelBudget=48_000_000;
    private static readonly (string Name,double Short,double Long)[] Papers=
    [
        ("A0",841,1189),("A1",594,841),("A2",420,594),("A3",297,420),("A4",210,297),("A5",148,210)
    ];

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

    /// <summary>Prints the pages into a begun job, one sheet per page; the caller ends the job.</summary>
    public static void Print(Win32PrintJob job,IEnumerable<DrawingPageLayout> pages,DrawingPrintOptions options)
    {
        var printer=DrawingPrinterPaper.Of(job);
        foreach(var page in pages)
        {
            var printed=Render(page,options,printer);
            job.AddPage(printed.Bgra,printed.Width,printed.Height,printed.X,printed.Y,printed.TargetWidth,printed.TargetHeight);
        }
    }

    /// <summary>
    /// One sheet drawn for the printer: the bitmap of the sheet (BGRA, rows from the top) and the rectangle of the paper it goes into, in
    /// device pixels from the paper's top left corner.
    /// </summary>
    public static PrintedSheet Render(DrawingPageLayout page,DrawingPrintOptions options,DrawingPrinterPaper printer,long pixelBudget=PixelBudget)
    {
        var (scale,x,y,_,_)=Placement(page,options);
        double sheetWidth=page.WidthMm*scale,sheetHeight=page.HeightMm*scale;
        // The job has one paper; a sheet lying the other way round is turned a quarter anticlockwise onto it, its top to the left.
        bool turned=page.WidthMm>page.HeightMm!=printer.PaperWidthMm>printer.PaperHeightMm&&page.WidthMm!=page.HeightMm;
        double left,top,width,height;
        if(turned){left=y;top=printer.PaperHeightMm-x-sheetWidth;width=sheetHeight;height=sheetWidth;}
        else{left=x;top=y;width=sheetWidth;height=sheetHeight;}
        double mmX=printer.DpiX/25.4,mmY=printer.DpiY/25.4;
        int targetX=(int)Math.Round(left*mmX),targetY=(int)Math.Round(top*mmY);
        int targetWidth=Math.Max(1,(int)Math.Round(width*mmX)),targetHeight=Math.Max(1,(int)Math.Round(height*mmY));
        var (bgra,pixelWidth,pixelHeight)=Rasterize(page,targetWidth,targetHeight,turned,pixelBudget);
        return new(bgra,pixelWidth,pixelHeight,targetX,targetY,targetWidth,targetHeight,turned);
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
        var sheet=new PrintedSheetVisual(new DrawingSheetCanvas(page),turned);
        sheet.Measure(Size.Infinity);sheet.Arrange(new Rect(sheet.DesiredSize));
        // The bitmap's resolution makes the sheet's device-independent size its pixel size.
        var dpi=new Vector(width*96/sheet.Width,height*96/sheet.Height);
        using var bitmap=new RenderTargetBitmap(new PixelSize(width,height),dpi);
        bitmap.Render(sheet);
        var bgra=new byte[width*height*4];
        var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
        try{bitmap.CopyPixels(new PixelRect(0,0,width,height),pinned.AddrOfPinnedObject(),bgra.Length,width*4);}
        finally{pinned.Free();}
        if(bitmap.Format is {} format&&format==PixelFormats.Rgba8888)
            for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
        return(bgra,width,height);
    }

    /// <summary>A sheet as it goes onto the paper: drawn by its canvas, turned or not.</summary>
    private sealed class PrintedSheetVisual : Control
    {
        private readonly DrawingSheetCanvas canvas;
        private readonly bool turned;
        public PrintedSheetVisual(DrawingSheetCanvas canvas,bool turned)
        {
            this.canvas=canvas;this.turned=turned;
            Width=turned?canvas.Height:canvas.Width;Height=turned?canvas.Width:canvas.Height;
        }
        public override void Render(DrawingContext context)
        {
            // A quarter anticlockwise: the sheet's top left corner goes to the bottom left of the paper.
            using(context.PushTransform(turned?new Matrix(0,-1,1,0,0,canvas.Width):Matrix.Identity))canvas.Render(context);
        }
    }
}

/// <summary>How sheets go onto paper: a scale with an offset, or fitted and centred in the printable area of the paper in the dialog. Millimetres.</summary>
public sealed record DrawingPrintOptions(double ScalePercent=100,bool FitToPaper=false,double OffsetXMm=0,double OffsetYMm=0,
    double PaperWidthMm=210,double PaperHeightMm=297,Rect? PrintableAreaMm=null);

/// <summary>The paper a sheet asks for: an ISO name when it has one, its sizes upright, and whether the sheet lies on it.</summary>
public sealed record DrawingPaper(string? Name,double ShortMm,double LongMm,bool Landscape);

/// <summary>The paper of a print job in the printer's device pixels: its whole size, the printable area and the resolution.</summary>
public sealed record DrawingPrinterPaper(int PaperWidth,int PaperHeight,int PrintableX,int PrintableY,int PrintableWidth,int PrintableHeight,int DpiX,int DpiY)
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

/// <summary>A sheet drawn for the printer: its BGRA bitmap and the rectangle of the paper it is drawn into, in device pixels.</summary>
public sealed record PrintedSheet(byte[] Bgra,int Width,int Height,int X,int Y,int TargetWidth,int TargetHeight,bool Turned);
