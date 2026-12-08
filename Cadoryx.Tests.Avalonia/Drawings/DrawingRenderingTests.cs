using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Cadoryx.Ava.Controls;
using Cadoryx.Db.Drawings;
using Xunit;

namespace Cadoryx.Tests.Ava.Drawings;

/// <summary>A headless application drawn by Skia (and shaped by HarfBuzz) with the application's fallback fonts, as the published application draws.</summary>
public static class SkiaHeadlessApp
{
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<Application>().UseSkia().UseHarfBuzz()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions{UseHeadlessDrawing=false}).With(Cadoryx.Ava.Themes.UiFonts.Options());
}

/// <summary>A headless session of its own on Skia, for the tests of one class.</summary>
public sealed class DrawingRenderingSession:IDisposable
{
    private readonly HeadlessUnitTestSession session=HeadlessUnitTestSession.StartNew(typeof(SkiaHeadlessApp));
    public T Run<T>(Func<T> work)=>session.Dispatch(work,CancellationToken.None).GetAwaiter().GetResult();
    public T Run<T>(Func<Task<T>> work)=>session.Dispatch(work,CancellationToken.None).GetAwaiter().GetResult();
    public void Dispose()=>session.Dispose();
}

/// <summary>
/// The sheets drawn into bitmaps with pixels. The other tests' headless platform draws nothing (UseHeadlessDrawing), and Avalonia keeps the
/// renderer of the first text it shapes for the rest of the process (GlyphRun's static render interface), so the drawing tests run with
/// Skia in a test process of their own: <see cref="DrawingRenderingTests"/> are explicit and this test starts them.
/// </summary>
public sealed class DrawingRenderingProcessTests
{
    [Fact]
    public async Task TheSheetsAreDrawnWithSkiaInATestProcessOfTheirOwn()
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Cadoryx.Tests.Avalonia.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=AppContext.BaseDirectory
        };
        foreach(var argument in new[]{"-class",typeof(DrawingRenderingTests).FullName!,"-explicit","only","-noColor","-parallel","none"})start.ArgumentList.Add(argument);
        start.Environment["AVALONIA_TELEMETRY_OPTOUT"]="1";
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        using var process=Process.Start(start)!;
        try
        {
            var output=process.StandardOutput.ReadToEndAsync(deadline.Token);var errors=process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            string report=await output+await errors;
            Assert.True(process.ExitCode==0,report);
            int count=typeof(DrawingRenderingTests).GetMethods().Count(m=>m.GetCustomAttributes(typeof(FactAttribute),false).Length>0);
            Assert.Contains($"Total: {count}, Errors: 0, Failed: 0, Skipped: 0",report);
        }
        finally{if(!process.HasExited)process.Kill(entireProcessTree:true);}
    }
}

/// <summary>Started by <see cref="DrawingRenderingProcessTests"/>, in a process whose only renderer is Skia.</summary>
public sealed class DrawingRenderingTests(DrawingRenderingSession skia):IClassFixture<DrawingRenderingSession>
{
    private static DrawingPageLayout A4()=>DrawingPrintPlacementTests.Page(297,210);
    /// <summary>The darkest pixel near a point of a BGRA bitmap (0 black, 255 white).</summary>
    private static int Darkest(byte[] bgra,int width,int height,double x,double y,int radius=2)
    {
        int darkest=255;
        for(int j=(int)y-radius;j<=(int)y+radius;j++)for(int i=(int)x-radius;i<=(int)x+radius;i++)
        {
            if(i<0||j<0||i>=width||j>=height)continue;
            int at=(j*width+i)*4;darkest=Math.Min(darkest,Math.Min(bgra[at],Math.Min(bgra[at+1],bgra[at+2])));
        }
        return darkest;
    }

    /// <summary>The sheet's canvas drawn into a bitmap at 96 dpi: white paper, and the frame's lines 8 mm inside the edge, black.</summary>
    [Fact(Explicit=true)]
    public void TheCanvasDrawsTheSheetsLinesOnWhitePaper()
    {
        var (bgra,width,height)=skia.Run(()=>
        {
            var page=A4();var canvas=new DrawingSheetCanvas(page);
            canvas.Measure(Size.Infinity);canvas.Arrange(new Rect(canvas.DesiredSize));
            int w=(int)Math.Round(canvas.Width),h=(int)Math.Round(canvas.Height);
            using var bitmap=new RenderTargetBitmap(new PixelSize(w,h),new Vector(96,96));
            bitmap.Render(canvas);
            var pixels=new byte[w*h*4];
            var handle=System.Runtime.InteropServices.GCHandle.Alloc(pixels,System.Runtime.InteropServices.GCHandleType.Pinned);
            try{bitmap.CopyPixels(new PixelRect(0,0,w,h),handle.AddrOfPinnedObject(),pixels.Length,w*4);}finally{handle.Free();}
            return(pixels,w,h);
        });
        double mm=DrawingSheetCanvas.PixelsPerMm;
        Assert.Equal((int)Math.Round(297*mm),width);Assert.Equal((int)Math.Round(210*mm),height);
        // The frame: left, top, right and bottom lines at 8 mm.
        Assert.True(Darkest(bgra,width,height,8*mm,105*mm)<100,"no left frame line");
        Assert.True(Darkest(bgra,width,height,150*mm,8*mm)<100,"no top frame line");
        Assert.True(Darkest(bgra,width,height,289*mm,105*mm)<100,"no right frame line");
        Assert.True(Darkest(bgra,width,height,100*mm,202*mm)<100,"no bottom frame line");
        // The paper between them is white.
        Assert.Equal(255,Darkest(bgra,width,height,100*mm,80*mm,4));
        Assert.Equal(255,Darkest(bgra,width,height,2*mm,2*mm,2));
        // The sheet's title is written in the title block, between its lines (baseline 6 mm under the block's top, 3 mm in).
        int dark=0;
        for(int y=(int)(183*mm);y<(int)(188.5*mm);y++)for(int x=(int)(194*mm);x<(int)(240*mm);x++)
            if(bgra[(y*width+x)*4]<128)dark++;
        Assert.True(dark>10,"the title block has no text");
    }

    /// <summary>
    /// A page drawn for a printer at 300 dpi: the bitmap has the printer's pixels, a sheet lying the other way round than the paper is
    /// turned a quarter anticlockwise, and the rectangle it goes into is the WPF placement in device pixels.
    /// </summary>
    [Fact(Explicit=true)]
    public void APageIsDrawnAtThePrintersResolutionIntoItsPlacement()
    {
        var page=A4();
        // A4 lying at 300 dpi, the printer's margins 5 mm.
        var landscape=new DrawingPrinterPaper(3508,2480,59,59,3390,2362,300,300);
        var printed=skia.Run(()=>DrawingPrintDocument.Render(page,landscape.Options(100,false,10,20),landscape));
        double mm=300/25.4;
        Assert.False(printed.Turned);
        Assert.Equal((int)Math.Round(10*mm),printed.X);Assert.Equal((int)Math.Round(20*mm),printed.Y);
        Assert.Equal((int)Math.Round(297*mm),printed.TargetWidth);Assert.Equal((int)Math.Round(210*mm),printed.TargetHeight);
        Assert.Equal((printed.TargetWidth,printed.TargetHeight),(printed.Width,printed.Height));
        Assert.True(Darkest(printed.Bgra,printed.Width,printed.Height,8*mm,105*mm)<100,"no left frame line at 300 dpi");
        Assert.Equal(255,Darkest(printed.Bgra,printed.Width,printed.Height,100*mm,80*mm,6));

        // Fitted to the printable area of the same paper: the WPF placement, in device pixels.
        var fit=landscape.Options(100,true,0,0);
        var (scale,x,y,_,_)=DrawingPrintDocument.Placement(page,fit);
        var fitted=skia.Run(()=>DrawingPrintDocument.Render(page,fit,landscape));
        Assert.Equal((int)Math.Round(x*mm),fitted.X);Assert.Equal((int)Math.Round(y*mm),fitted.Y);
        Assert.Equal((int)Math.Round(297*scale*mm),fitted.TargetWidth);

        // Upright paper: the lying sheet is turned, its top to the left, and fills the paper.
        var upright=new DrawingPrinterPaper(2480,3508,59,59,2362,3390,300,300);
        var turned=skia.Run(()=>DrawingPrintDocument.Render(page,upright.Options(100,false,0,0),upright));
        Assert.True(turned.Turned);
        Assert.Equal((0,0,(int)Math.Round(210*mm),(int)Math.Round(297*mm)),(turned.X,turned.Y,turned.TargetWidth,turned.TargetHeight));
        Assert.Equal((turned.TargetWidth,turned.TargetHeight),(turned.Width,turned.Height));
        // The sheet's left frame line (x = 8 mm) is now near the bottom; its title block's top line (y = 181 mm, x from 192 to 289 mm)
        // is a vertical line at 181 mm from the left, near the top.
        Assert.True(Darkest(turned.Bgra,turned.Width,turned.Height,105*mm,(297-8)*mm)<100,"the turned left frame line is not at the bottom");
        Assert.True(Darkest(turned.Bgra,turned.Width,turned.Height,181*mm,(297-240)*mm)<100,"the turned title block is not at the top right");
        Assert.Equal(255,Darkest(turned.Bgra,turned.Width,turned.Height,80*mm,(297-100)*mm,6));
    }

    /// <summary>A sheet that would need more pixels than the budget is drawn smaller, in the same proportions, for the printer to stretch.</summary>
    [Fact(Explicit=true)]
    public void ALargeSheetIsDrawnWithinThePixelBudget()
    {
        var (bgra,width,height)=skia.Run(()=>DrawingPrintDocument.Rasterize(A4(),7016,4960,pixelBudget:2_000_000));
        Assert.True((long)width*height<=2_000_000);
        Assert.Equal(7016d/4960,(double)width/height,2);
        Assert.Equal(width*height*4,bgra.Length);
        Assert.True(Darkest(bgra,width,height,8*width/297d,105*height/210d)<128);
    }
}
