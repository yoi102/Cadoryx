using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.EditorsB;
using Cadoryx.Tests.Ava.Drawings;
using Xunit;

namespace Cadoryx.Tests.Ava.Parity;

/// <summary>
/// The parity tests that need pixels drawn by Skia run in a test process of their own, as the drawing tests do
/// (<see cref="DrawingRenderingProcessTests"/>): <see cref="ParityRenderingTests"/> are explicit and this test starts them.
/// </summary>
public sealed class ParityRenderingProcessTests
{
    [Fact]
    public async Task ThePrintedBandsAndTheStudyPictureAreDrawnWithSkiaInATestProcessOfTheirOwn()
    {
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Cadoryx.Tests.Avalonia.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=AppContext.BaseDirectory
        };
        foreach(var argument in new[]{"-class",typeof(ParityRenderingTests).FullName!,"-explicit","only","-noColor","-parallel","none"})start.ArgumentList.Add(argument);
        start.Environment["AVALONIA_TELEMETRY_OPTOUT"]="1";
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromMinutes(5));
        using var process=Process.Start(start)!;
        try
        {
            var output=process.StandardOutput.ReadToEndAsync(deadline.Token);var errors=process.StandardError.ReadToEndAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            string report=await output+await errors;
            Assert.True(process.ExitCode==0,report);
            int count=typeof(ParityRenderingTests).GetMethods().Count(m=>m.GetCustomAttributes(typeof(FactAttribute),false).Length>0);
            // Only the real printer's test and the fonts' test may be left out, on a machine without the printer or the fonts.
            int skipped=(report.Contains(ParityRenderingTests.PdfPrinter+" is not installed.",StringComparison.Ordinal)?1:0)+
                (report.Contains(ParityRenderingTests.FontsMissing,StringComparison.Ordinal)?1:0);
            Assert.Contains($"Total: {count}, Errors: 0, Failed: 0, Skipped: {skipped}",report);
            TestContext.Current.TestOutputHelper?.WriteLine(report);
        }
        finally{if(!process.HasExited)process.Kill(entireProcessTree:true);}
    }
}

/// <summary>Started by <see cref="ParityRenderingProcessTests"/>, in a process whose only renderer is Skia.</summary>
public sealed class ParityRenderingTests(DrawingRenderingSession skia):IClassFixture<DrawingRenderingSession>
{
    /// <summary>What a printer was given: the settings before each page, and each page's bands.</summary>
    private sealed class Recorder(Func<PrinterDevMode?,DrawingPrinterPaper> printer,bool keep=true):IDrawingPrintTarget
    {
        public List<string> Calls {get;}=[];
        public List<PrinterDevMode?> Settings {get;}=[];
        public List<List<(byte[]? Bgra,int Width,int Height,int X,int Y,int TargetWidth,int TargetHeight)>> Pages {get;}=[];
        public DrawingPrinterPaper Prepare(PrinterDevMode? settings){Calls.Add("prepare");Settings.Add(settings?.Clone());return printer(settings);}
        public void BeginPage(){Calls.Add("begin");Pages.Add([]);}
        public void DrawBand(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight)
        {
            Calls.Add("band");
            Assert.Equal((long)width*height*4,bgra.Length);
            Pages[^1].Add((keep?bgra.ToArray():null,width,height,x,y,targetWidth,targetHeight));
        }
        public void EndPage()=>Calls.Add("end");
    }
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

    /// <summary>
    /// Two sheets on their own papers, printed in small bands: before each page the printer is given that page's settings, the bands tile
    /// the sheet's place on the paper row after row, and put together they are the sheet drawn whole at the printer's resolution.
    /// </summary>
    [Fact(Explicit=true)]
    public void EachPageIsGivenItsSettingsAndDrawnInBandsThatMakeTheWholeSheet()
    {
        var pages=new[]{DrawingPrintPlacementTests.Page(297,210),DrawingPrintPlacementTests.Page(297,420)};
        var printer=new DrawingSheetPaperTests.Printer(dpi:100);
        var plan=DrawingPrintDocument.Plan(pages,DrawingSheetPaperTests.Dialog(),new DrawingPrintOptions(100,false,2,3),printer.Prepare);
        var target=new Recorder(printer.Prepare);
        skia.Run(()=>{DrawingPrintDocument.Print(target,plan,bandPixels:40_000);return 0;});
        Assert.Equal(2,target.Pages.Count);
        // Prepare, begin, the bands, end — a page at a time, each prepared with its own settings.
        var expected=new List<string>();
        foreach(var page in target.Pages){expected.Add("prepare");expected.Add("begin");expected.AddRange(page.Select(_=>"band"));expected.Add("end");}
        Assert.Equal(expected,target.Calls);
        for(int p=0;p<2;p++)
        {
            Assert.Equal(plan[p].Settings!.ToArray(),target.Settings[p]!.ToArray());
            var at=plan[p].Target;var bands=target.Pages[p];
            Assert.True(bands.Count>1,$"{bands.Count} bands.");
            int row=0;var whole=new byte[at.Width*at.Height*4];
            foreach(var band in bands)
            {
                Assert.Equal((at.Width,at.Width,at.X,at.Y+row),(band.Width,band.TargetWidth,band.X,band.Y));
                Assert.Equal(band.Height,band.TargetHeight);Assert.True((long)band.Width*band.Height<=40_000);
                band.Bgra!.CopyTo(whole,row*at.Width*4);row+=band.Height;
            }
            Assert.Equal(at.Height,row);
            var drawn=skia.Run(()=>DrawingPrintDocument.RasterizeBand(pages[p],at.Width,at.Height,0,at.Height,at.Turned));
            int different=0;
            for(int i=0;i<whole.Length;i++)if(Math.Abs(whole[i]-drawn[i])>8)different++;
            Assert.True(different<=whole.Length/1000,$"{different} of {whole.Length} bytes differ from the sheet drawn whole.");
            // The frame's left line, 8 mm in, at the printer's resolution.
            double mm=100/25.4;
            Assert.True(Darkest(whole,at.Width,at.Height,8*mm,at.Height/2.0)<100,"no frame line");
        }
    }

    /// <summary>
    /// An A0 sheet at 250 dpi has 97 million pixels, twice what one bitmap was allowed (<see cref="DrawingPrintDocument.PixelBudget"/>): it
    /// is printed in bands at the printer's full resolution, not drawn smaller for the printer to stretch.
    /// </summary>
    [Fact(Explicit=true)]
    public void ALargeSheetIsPrintedAtFullResolution()
    {
        var page=DrawingPrintPlacementTests.Page(1189,841);
        var printer=new DrawingSheetPaperTests.Printer(dpi:250);
        var plan=DrawingPrintDocument.Plan([page],DrawingSheetPaperTests.Dialog(),new DrawingPrintOptions(),printer.Prepare);
        var at=plan[0].Target;
        Assert.True((long)at.Width*at.Height>DrawingPrintDocument.PixelBudget);
        double mm=250/25.4;int frameRow=(int)(at.Height/2.0);bool frameSeen=false;
        var target=new Recorder(printer.Prepare,keep:false);
        // Each band is looked at as it is printed; none is kept.
        var looking=new LookingTarget(target,(bgra,width,height,top)=>
        {
            if(frameRow>=top&&frameRow<top+height)frameSeen=Darkest(bgra,width,height,8*mm,frameRow-top)<100;
        });
        skia.Run(()=>{DrawingPrintDocument.Print(looking,plan);return 0;});
        var bands=target.Pages.Single();
        Assert.True(bands.Count>=6,$"{bands.Count} bands.");
        Assert.All(bands,b=>Assert.Equal((at.Width,at.Width),(b.Width,b.TargetWidth)));
        Assert.All(bands,b=>Assert.True((long)b.Width*b.Height<=DrawingPrintDocument.BandPixels));
        Assert.Equal(at.Height,bands.Sum(b=>b.Height));
        Assert.True(frameSeen,"The frame's line 8 mm in is not in its band at 250 dpi.");
    }
    private sealed class LookingTarget(Recorder inner,Action<byte[],int,int,int> look):IDrawingPrintTarget
    {
        private int top;
        public DrawingPrinterPaper Prepare(PrinterDevMode? settings)=>inner.Prepare(settings);
        public void BeginPage(){top=0;inner.BeginPage();}
        public void DrawBand(ReadOnlySpan<byte> bgra,int width,int height,int x,int y,int targetWidth,int targetHeight)
        {
            look(bgra.ToArray(),width,height,top);top+=height;
            inner.DrawBand(bgra,width,height,x,y,targetWidth,targetHeight);
        }
        public void EndPage()=>inner.EndPage();
    }

    /// <summary>The study's picture reaches the screen: the view drawn by Skia shows the pixels it rasterized, the gradient included.</summary>
    [Fact(Explicit=true)]
    public void TheStudyPictureIsDrawnThroughItsBitmap()
    {
        var (screen,picture,points)=skia.Run(()=>
        {
            var view=new StudyPlotView{Width=400,Height=300};
            view.Measure(new Size(400,300));view.Arrange(new Rect(0,0,400,300));
            view.Show(StudyPlotGradientTests.Plate(),[]);
            using var bitmap=new RenderTargetBitmap(new PixelSize(400,300),new Vector(96,96));
            bitmap.Render(view);
            var bgra=new byte[400*300*4];
            var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
            try{bitmap.CopyPixels(new PixelRect(0,0,400,300),pinned.AddrOfPinnedObject(),bgra.Length,400*4);}
            finally{pinned.Free();}
            if(bitmap.Format is {} format&&format==PixelFormats.Rgba8888)for(int i=0;i<bgra.Length;i+=4)(bgra[i],bgra[i+2])=(bgra[i+2],bgra[i]);
            var (pixels,_,_)=view.Picture();
            Point Mix(double x,double y){var p0=view.PointOf(4);var p1=view.PointOf(5);var p3=view.PointOf(7);return new(p0.X+(p1.X-p0.X)*x/100+(p3.X-p0.X)*y/50,p0.Y+(p1.Y-p0.Y)*x/100+(p3.Y-p0.Y)*y/50);}
            return(bgra,pixels.ToArray(),new[]{Mix(10,45),Mix(30,45),Mix(50,45),new Point(1,1)});
        });
        foreach(var point in points)
        {
            int at=(int)point.Y*400+(int)point.X;
            var drawn=Avalonia.Media.Color.FromRgb(screen[at*4+2],screen[at*4+1],screen[at*4]);
            StudyPlotGradientTests.Near(Avalonia.Media.Color.FromUInt32(picture[at]),drawn,2,$"the screen at {point}");
        }
        StudyPlotGradientTests.Near(StudyPlotGradientTests.Lit(StudyPlotView.Interpolate(.3)),
            Avalonia.Media.Color.FromRgb(screen[((int)points[1].Y*400+(int)points[1].X)*4+2],screen[((int)points[1].Y*400+(int)points[1].X)*4+1],screen[((int)points[1].Y*400+(int)points[1].X)*4]),3,"the value 0.3 on the screen");
    }

    /// <summary>The printer whose driver <see cref="TwoSheetsComeOutOfARealPrintersDriverEachOnItsOwnPaper"/> prints through.</summary>
    internal const string PdfPrinter="Microsoft Print to PDF";

    /// <summary>
    /// Through a real printer's driver, as the drawing window prints after its dialog (<see cref="Win32PrintJob"/>: settings merged by the
    /// driver, ResetDC before each page, bands by StretchDIBits): an A4 sheet upright and an A3 sheet lying come out of Microsoft Print to PDF,
    /// which writes a file and needs no paper, as two pages, each on its own paper, with the drawing's frame on it.
    /// </summary>
    [Fact(Explicit=true)]
    public void TwoSheetsComeOutOfARealPrintersDriverEachOnItsOwnPaper()
    {
        var pdf=Path.Combine(Path.GetTempPath(),"cadoryx-print-"+Guid.NewGuid().ToString("N")+".pdf");
        using var job=Win32PrintJob.ForPrinter(PdfPrinter,"Cadoryx print test",pdf);
        Assert.SkipWhen(job is null,PdfPrinter+" is not installed.");
        try
        {
            var pages=new[]{DrawingPrintPlacementTests.Page(210,297),DrawingPrintPlacementTests.Page(420,297)};
            var plan=DrawingPrintDocument.Plan(pages,job!.Settings,new DrawingPrintOptions(),job.Prepare);
            Assert.All(plan,p=>Assert.True(p.HasPaper,$"{PdfPrinter} has no {p.Page.WidthMm} × {p.Page.HeightMm} mm paper."));
            skia.Run(()=>{DrawingPrintDocument.Print(job,plan);job.End();return 0;});
            // The spooler writes the file after the job is sent: wait until it is there and stops growing.
            var clock=Stopwatch.StartNew();long last=-1;
            while(clock.Elapsed<TimeSpan.FromSeconds(90))
            {
                long length=File.Exists(pdf)?new FileInfo(pdf).Length:-1;
                if(length>0&&length==last)break;
                last=length;Thread.Sleep(1000);
            }
            Assert.True(File.Exists(pdf),$"{PdfPrinter} wrote no file.");
            var sizes=PdfPages.Sizes(File.ReadAllBytes(pdf));
            Assert.Equal(2,sizes.Count);
            // In order: A4 upright, then A3 lying (points of 1/72 inch to millimetres).
            var mm=sizes.Select(s=>(Width:s.Width*25.4/72,Height:s.Height*25.4/72)).ToArray();
            Assert.True(Math.Abs(mm[0].Width-210)<2&&Math.Abs(mm[0].Height-297)<2,$"The first page is {mm[0].Width:0.#} × {mm[0].Height:0.#} mm.");
            Assert.True(Math.Abs(mm[1].Width-420)<2&&Math.Abs(mm[1].Height-297)<2,$"The second page is {mm[1].Width:0.#} × {mm[1].Height:0.#} mm.");
        }
        finally{try{File.Delete(pdf);}catch(IOException){}}
    }

    public const string FontsMissing="Segoe UI, Microsoft YaHei UI or Yu Gothic UI is not installed.";
    /// <summary>The fonts the text of a line was shaped in, each run with its text.</summary>
    private static List<(string Text,string Font)> Runs(string text,Avalonia.Media.FontFamily family)
    {
        var layout=new Avalonia.Media.TextFormatting.TextLayout(text,new Avalonia.Media.Typeface(family),12,Avalonia.Media.Brushes.Black);
        return [..layout.TextLines.SelectMany(l=>l.TextRuns).OfType<Avalonia.Media.TextFormatting.ShapedTextRun>()
            .Select(r=>(r.Text.ToString().Trim(),r.GlyphRun.GlyphTypeface.FamilyName)).Where(r=>r.Item1.Length>0)];
    }

    /// <summary>
    /// The text is shaped as WPF draws it with the interface's language: the Latin letters in Segoe UI, the Chinese interface's ideographs in
    /// Microsoft YaHei UI and the Japanese interface's kana and kanji in Yu Gothic UI, the whole line in one font each. Without the language's
    /// fallback fonts (Themes/UiFonts.cs) the system's fallback put a Chinese line in Meiryo and one ideograph in the traditional Chinese
    /// Microsoft JhengHei UI (2026-12-08). Changing the language changes the fonts of the text laid out afterwards.
    /// </summary>
    [Fact(Explicit=true)]
    public void ChineseAndJapaneseTextIsShapedInTheFontsOfTheInterfacesLanguage()
    {
        var installed=skia.Run(()=>Avalonia.Media.FontManager.Current.SystemFonts.Select(f=>f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        Assert.SkipUnless(installed.Contains("Segoe UI")&&installed.Contains("Microsoft YaHei UI")&&installed.Contains("Yu Gothic UI"),FontsMissing);
        var before=System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            var (chinese,japanese,english)=skia.Run(()=>
            {
                var zh=new System.Globalization.CultureInfo("zh-CN");Cadoryx.Ava.Themes.UiFonts.Apply(zh);
                var a=Runs("使用深色主题 Dark theme",Cadoryx.Ava.Themes.UiFonts.For(zh));
                var ja=new System.Globalization.CultureInfo("ja-JP");Cadoryx.Ava.Themes.UiFonts.Apply(ja);
                var b=Runs("ダークテーマを使用 Dark theme",Cadoryx.Ava.Themes.UiFonts.For(ja));
                Cadoryx.Ava.Themes.UiFonts.Apply(new System.Globalization.CultureInfo("en-US"));
                return(a,b,Cadoryx.Ava.Themes.UiFonts.Fallbacks.Count);
            });
            string Of(List<(string Text,string Font)> runs)=>string.Join(" ",runs.Select(r=>$"[{r.Text}]={r.Font}"));
            Assert.True(chinese.Where(r=>!r.Text.Contains("Dark")).All(r=>r.Font=="Microsoft YaHei UI"),Of(chinese));
            Assert.Contains(chinese,r=>r.Text.Contains('题'));
            Assert.True(chinese.Where(r=>r.Text.Contains("Dark")).Select(r=>r.Font).SequenceEqual(["Segoe UI"]),Of(chinese));
            Assert.True(japanese.Where(r=>!r.Text.Contains("Dark")).All(r=>r.Font=="Yu Gothic UI"),Of(japanese));
            Assert.Contains(japanese,r=>r.Text.Contains('を'));
            Assert.True(japanese.Where(r=>r.Text.Contains("Dark")).Select(r=>r.Font).SequenceEqual(["Segoe UI"]),Of(japanese));
            Assert.Equal(0,english);
        }
        finally{skia.Run(()=>{Cadoryx.Ava.Themes.UiFonts.Apply(before);return 0;});}
    }

    /// <summary>
    /// How dark WPF draws the raised button's shadow beside a white 100 x 32 border with corner radius 2 on white (255 less the blue): the
    /// four pixels below its middle, above it (nearest first) and right of it, at rest (Material Design's Dp2 at 45 %) and darkened (100 %).
    /// Measured 2026-12-08 from WPF's RenderTargetBitmap at 96 dpi (.local/evidence/avalonia-buttonsize-20261208/tools/mdshadowprofile.ps1).
    /// </summary>
    internal static readonly (string Name,int[] Below,int[] Above,int[] Right)[] WpfShadow=
    [
        ("at rest",[70,43,20,7],[20,7,1,0],[43,20,7,1]),
        ("darkened",[156,96,45,15],[45,15,3,0],[96,45,15,3]),
    ];

    /// <summary>The same darkness beside a white border drawn with <paramref name="shadow"/> by Skia.</summary>
    private static (int[] Below,int[] Above,int[] Right) ShadowBeside(Avalonia.Media.BoxShadows shadow)
    {
        var border=new Avalonia.Controls.Border{Width=100,Height=32,CornerRadius=new(2),Background=Avalonia.Media.Brushes.White,BoxShadow=shadow,
            HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Center,VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center};
        var ground=new Avalonia.Controls.Border{Width=140,Height=72,Background=Avalonia.Media.Brushes.White,Child=border};
        ground.Measure(new Size(140,72));ground.Arrange(new Rect(0,0,140,72));
        using var bitmap=new RenderTargetBitmap(new PixelSize(140,72),new Vector(96,96));
        bitmap.Render(ground);
        var bgra=new byte[140*72*4];
        var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
        try{bitmap.CopyPixels(new PixelRect(0,0,140,72),pinned.AddrOfPinnedObject(),bgra.Length,140*4);}finally{pinned.Free();}
        bool rgba=bitmap.Format is {} format&&format==PixelFormats.Rgba8888;
        int Dark(int x,int y)=>255-bgra[(y*140+x)*4+(rgba?2:0)];
        // The border covers x 20..119 and y 20..51.
        return ([..Enumerable.Range(52,4).Select(y=>Dark(70,y))],[..Enumerable.Range(16,4).Reverse().Select(y=>Dark(70,y))],[..Enumerable.Range(120,4).Select(x=>Dark(x,36))]);
    }

    /// <summary>
    /// The filled buttons' shadow (<see cref="Cadoryx.Ava.Themes.ButtonShadows"/>, Themes/Panels.axaml) as the application draws it, Skia on
    /// the GPU, is drawn as WPF draws Material Design's raised button's: each pixel below, above and beside the button within 12 of WPF's
    /// darkness, at rest and darkened on the pointer. Skia here draws on the CPU, a box shadow half a pixel larger all round than on the GPU
    /// (2026-12-08: the published pictures against this), so the shadow is drawn here without the half pixel it is spread by for the GPU.
    /// Avalonia's blur and offset are not WPF's BlurRadius and ShadowDepth: with WPF's 5 and 1.5 the shadow reaches further and lies
    /// lower than WPF draws it (blurs of 1 to 7 and offsets of 0.5 to 1.25 tried; 3 and 1 are within 7 everywhere). The published
    /// pictures are checked against WPF's in Viewport/PublishedLook.
    /// </summary>
    [Fact(Explicit=true)]
    public void TheFilledButtonsShadowIsDrawnAsWpfDrawsTheRaisedButtons()
    {
        static Avalonia.Media.BoxShadows AsOnTheGpu(Avalonia.Media.BoxShadows shadows)
        {
            var shadow=shadows[0];
            shadow.Spread-=Cadoryx.Ava.Themes.ButtonShadows.Spread;
            return new(shadow);
        }
        var drawn=skia.Run(()=>new[]{ShadowBeside(AsOnTheGpu(Cadoryx.Ava.Themes.ButtonShadows.Raised)),ShadowBeside(AsOnTheGpu(Cadoryx.Ava.Themes.ButtonShadows.Darkened))});
        var report=new List<string>();bool near=true;
        for(int i=0;i<WpfShadow.Length;i++)
        {
            var (name,below,above,right)=WpfShadow[i];
            foreach(var (side,wpf,here) in new[]{("below",below,drawn[i].Below),("above",above,drawn[i].Above),("right",right,drawn[i].Right)})
            {
                report.Add($"{name} {side}: WPF {string.Join(' ',wpf)}, here {string.Join(' ',here)}");
                near&=wpf.Zip(here).All(p=>Math.Abs(p.First-p.Second)<=12);
            }
        }
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n",report));
        Assert.True(near,"The shadow is not drawn as WPF draws it:\n"+string.Join("\n",report));
    }

    /// <summary>
    /// A filled button (Themes/Panels.axaml over Fluent) drawn by the compositor, as the screen and the published pictures are drawn, has the
    /// shadow its style gives it below, above and beside it, as a border with that shadow is drawn, within 6; a disabled one at 38 % of it;
    /// and the disabled one's edge is the colour of its fill, as in WPF (2026-12-08: the published pictures had no shadow, Fluent's button
    /// clipping it to its bounds, and a disabled button's edge was darker than its fill).
    /// </summary>
    [Fact(Explicit=true)]
    public void TheCompositorDrawsTheFilledButtonsWithTheirShadow()
    {
        var (enabled,disabled,edges,border)=skia.Run(async ()=>
        {
            Avalonia.Controls.Button Filled(bool on)
            {
                var b=new Avalonia.Controls.Button{Content=on?"New sheet":"Add view",IsEnabled=on,Margin=new(20),VerticalAlignment=Avalonia.Layout.VerticalAlignment.Center};
                b.Classes.Add("Filled");
                return b;
            }
            var (on,off)=(Filled(true),Filled(false));
            var window=new Avalonia.Controls.Window{Width=320,Height=120,Background=Avalonia.Media.Brushes.White,
                Content=new Avalonia.Controls.StackPanel{Orientation=Avalonia.Layout.Orientation.Horizontal,Children={on,off}}};
            window.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            window.Styles.Add(new Avalonia.Markup.Xaml.Styling.StyleInclude(new Uri("avares://Cadoryx.Avalonia/"))
                {Source=new Uri("avares://Cadoryx.Avalonia/Themes/Panels.axaml")});
            window.Show();
            try
            {
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Dispose();
                var visual=Avalonia.Rendering.Composition.ElementComposition.GetElementVisual(window)!;
                using var shot=await visual.Compositor.CreateCompositionVisualSnapshot(visual,1);
                using var copy=new RenderTargetBitmap(shot.PixelSize);
                using(var context=copy.CreateDrawingContext())
                    context.DrawImage(shot,new Rect(0,0,shot.PixelSize.Width,shot.PixelSize.Height),new Rect(0,0,shot.PixelSize.Width,shot.PixelSize.Height));
                int w=copy.PixelSize.Width,h=copy.PixelSize.Height;
                var bgra=new byte[w*h*4];
                var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
                try{copy.CopyPixels(new PixelRect(0,0,w,h),pinned.AddrOfPinnedObject(),bgra.Length,w*4);}finally{pinned.Free();}
                bool rgba=copy.Format is {} format&&format==PixelFormats.Rgba8888;
                (int R,int G,int B) Pixel(int x,int y){int i=(y*w+x)*4;return rgba?(bgra[i],bgra[i+1],bgra[i+2]):(bgra[i+2],bgra[i+1],bgra[i]);}
                int Dark(int x,int y)=>255-Pixel(x,y).B;
                (int[] Below,int[] Above,int[] Right) Shadow(Avalonia.Controls.Button b)
                {
                    var at=b.TranslatePoint(default,window)!.Value;
                    int left=(int)Math.Round(at.X),top=(int)Math.Round(at.Y),right=left+(int)b.Bounds.Width,bottom=top+(int)b.Bounds.Height,x=(left+right)/2,y=(top+bottom)/2;
                    return ([..Enumerable.Range(bottom,4).Select(r=>Dark(x,r))],[..Enumerable.Range(top-4,4).Reverse().Select(r=>Dark(x,r))],[..Enumerable.Range(right,4).Select(c=>Dark(c,y))]);
                }
                // The disabled button's top and bottom rows of pixels and its fill between them, above its text.
                var offAt=off.TranslatePoint(default,window)!.Value;
                int ox=(int)(offAt.X+off.Bounds.Width/2),oTop=(int)Math.Round(offAt.Y),oBottom=oTop+(int)off.Bounds.Height-1;
                return (Shadow(on),Shadow(off),(Pixel(ox,oTop),Pixel(ox,oTop+3),Pixel(ox,oBottom)),ShadowBeside(Cadoryx.Ava.Themes.ButtonShadows.Raised));
            }
            finally{window.Close();}
        });
        string Of(int[] values)=>string.Join(' ',values);
        string report=$"below {Of(enabled.Below)}, above {Of(enabled.Above)}, right {Of(enabled.Right)} (a border with the shadow: {Of(border.Below)}, {Of(border.Above)}, {Of(border.Right)}); "+
            $"disabled below {Of(disabled.Below)}, above {Of(disabled.Above)}, right {Of(disabled.Right)}; disabled edge {edges.Item1}, fill {edges.Item2}, edge {edges.Item3}";
        TestContext.Current.TestOutputHelper?.WriteLine(report);
        bool Within(int[] expected,int[] here,double share)=>expected.Zip(here).All(p=>Math.Abs(p.First*share-p.Second)<=6);
        Assert.True(Within(border.Below,enabled.Below,1)&&Within(border.Above,enabled.Above,1)&&Within(border.Right,enabled.Right,1),report);
        Assert.True(Within(border.Below,disabled.Below,0.38)&&Within(border.Above,disabled.Above,0.38)&&Within(border.Right,disabled.Right,0.38),report);
        static bool Same((int R,int G,int B) a,(int R,int G,int B) b)=>Math.Abs(a.R-b.R)<=4&&Math.Abs(a.G-b.G)<=4&&Math.Abs(a.B-b.B)<=4;
        Assert.True(Same(edges.Item1,edges.Item2)&&Same(edges.Item3,edges.Item2),report);
    }

    /// <summary>
    /// At 150 % the compositor, which draws the screen and the published self-check's pictures, draws a dialog's content where the layout
    /// puts it. RenderTargetBitmap does not in Avalonia 12.2.1: inside a Border with a shadow (the dialog host's card) it scales the content a
    /// second time from the window's corner (2026-12-08, the settings dialog's pictures at 125 % and 150 %), so the pictures are not taken
    /// with it.
    /// </summary>
    [Fact(Explicit=true)]
    public void TheCompositorDrawsADialogsContentWhereItIsLaidOutAt150Percent()
    {
        var (drawn,expected,size)=skia.Run(async ()=>
        {
            var red=new Avalonia.Controls.Shapes.Rectangle{Fill=Avalonia.Media.Brushes.Red,Width=40,Height=20,Margin=new(10,10,0,0),
                HorizontalAlignment=Avalonia.Layout.HorizontalAlignment.Left,VerticalAlignment=Avalonia.Layout.VerticalAlignment.Top};
            var host=new DialogHost{HostedContent=new Avalonia.Controls.Panel()};
            var window=new Avalonia.Controls.Window{Width=600,Height=400,Content=host};
            window.Show();
            try
            {
                _=host.Show(new Avalonia.Controls.Panel{Width=200,Height=100,Children={red}});
                Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Dispose();
                var visual=Avalonia.Rendering.Composition.ElementComposition.GetElementVisual(window)!;
                using var shot=await visual.Compositor.CreateCompositionVisualSnapshot(visual,1.5);
                // The snapshot's pixels are read through a picture of the same pixels (the part of an image to draw is in its pixels).
                using var copy=new RenderTargetBitmap(shot.PixelSize);
                using(var context=copy.CreateDrawingContext())
                    context.DrawImage(shot,new Rect(0,0,shot.PixelSize.Width,shot.PixelSize.Height),new Rect(0,0,shot.PixelSize.Width,shot.PixelSize.Height));
                int w=copy.PixelSize.Width,h=copy.PixelSize.Height;
                var bgra=new byte[w*h*4];
                var pinned=GCHandle.Alloc(bgra,GCHandleType.Pinned);
                try{copy.CopyPixels(new PixelRect(0,0,w,h),pinned.AddrOfPinnedObject(),bgra.Length,w*4);}finally{pinned.Free();}
                bool rgba=copy.Format is {} format&&format==PixelFormats.Rgba8888;
                int x0=int.MaxValue,y0=int.MaxValue,x1=-1,y1=-1;
                for(int y=0;y<h;y++)for(int x=0;x<w;x++)
                {
                    int at=(y*w+x)*4;byte r=rgba?bgra[at]:bgra[at+2],g=bgra[at+1],b=rgba?bgra[at+2]:bgra[at];
                    if(r>200&&g<60&&b<60){x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);}
                }
                var laid=red.TranslatePoint(default,window)!.Value;
                return (new PixelRect(x0,y0,x1-x0+1,y1-y0+1),new Rect(laid.X*1.5,laid.Y*1.5,40*1.5,20*1.5),(w,h));
            }
            finally{host.Close();window.Close();}
        });
        Assert.Equal((900,600),size);
        Assert.True(Math.Abs(drawn.X-expected.X)<=1&&Math.Abs(drawn.Y-expected.Y)<=1&&Math.Abs(drawn.Width-expected.Width)<=1&&Math.Abs(drawn.Height-expected.Height)<=1,
            $"The dialog's red rectangle is drawn at {drawn}, laid out at {expected} at 150 %.");
    }
}

/// <summary>The pages of a PDF file and their sizes in points, in the order of the page tree, page objects in object streams included.</summary>
internal static class PdfPages
{
    public static IReadOnlyList<(double Width,double Height)> Sizes(byte[] file)
    {
        // Every object's dictionary: those written plainly, and those in compressed object streams.
        var text=System.Text.Encoding.Latin1.GetString(file);
        var objects=new Dictionary<int,string>();
        foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,@"(\d+)\s+0\s+obj(.*?)endobj",System.Text.RegularExpressions.RegexOptions.Singleline))
            objects[int.Parse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)]=m.Groups[2].Value;
        foreach(var (number,body) in objects.ToArray())
        {
            if(!body.Contains("/ObjStm",StringComparison.Ordinal))continue;
            var data=Inflate(file,text,body);
            if(data is null)continue;
            int count=Int(body,"/N"),first=Int(body,"/First");
            var header=data[..first].Split((char[])[' ','\r','\n'],StringSplitOptions.RemoveEmptyEntries);
            for(int i=0;i<count;i++)
            {
                int id=int.Parse(header[2*i],System.Globalization.CultureInfo.InvariantCulture),offset=int.Parse(header[2*i+1],System.Globalization.CultureInfo.InvariantCulture);
                int end=i+1<count?int.Parse(header[2*i+3],System.Globalization.CultureInfo.InvariantCulture):data.Length-first;
                objects[id]=data.Substring(first+offset,end-offset);
            }
        }
        // The page tree from its root, in order.
        var root=objects.Values.First(o=>System.Text.RegularExpressions.Regex.IsMatch(o,@"/Type\s*/Pages\b")&&!System.Text.RegularExpressions.Regex.IsMatch(o,@"/Parent\s+\d"));
        var sizes=new List<(double,double)>();
        void Walk(string node,string? inheritedBox)
        {
            var box=System.Text.RegularExpressions.Regex.Match(node,@"/MediaBox\s*\[([^\]]*)\]") is {Success:true} b?b.Groups[1].Value:inheritedBox;
            if(System.Text.RegularExpressions.Regex.IsMatch(node,@"/Type\s*/Pages\b"))
            {
                var kids=System.Text.RegularExpressions.Regex.Match(node,@"/Kids\s*\[([^\]]*)\]").Groups[1].Value;
                foreach(System.Text.RegularExpressions.Match kid in System.Text.RegularExpressions.Regex.Matches(kids,@"(\d+)\s+0\s+R"))
                    Walk(objects[int.Parse(kid.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture)],box);
                return;
            }
            var v=box!.Split((char[])[' ','\r','\n'],StringSplitOptions.RemoveEmptyEntries).Select(s=>double.Parse(s,System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            double w=v[2]-v[0],h=v[3]-v[1];
            int rotate=System.Text.RegularExpressions.Regex.Match(node,@"/Rotate\s+(-?\d+)") is {Success:true} r?int.Parse(r.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture):0;
            sizes.Add(Math.Abs(rotate%180)==90?(h,w):(w,h));
        }
        Walk(root,null);
        return sizes;
    }
    private static int Int(string body,string key)=>int.Parse(System.Text.RegularExpressions.Regex.Match(body,System.Text.RegularExpressions.Regex.Escape(key)+@"\s+(\d+)").Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>The stream of the object whose dictionary is <paramref name="body"/>, inflated (FlateDecode).</summary>
    private static string? Inflate(byte[] file,string text,string body)
    {
        int at=text.IndexOf(body,StringComparison.Ordinal);
        int start=at<0?-1:text.IndexOf("stream",at,StringComparison.Ordinal);
        if(start<0)return null;
        start+="stream".Length;if(text[start]=='\r')start++;if(text[start]=='\n')start++;
        // Up to "endstream" (the length may be an indirect object); the inflater stops at the end of its data.
        int end=text.IndexOf("endstream",start,StringComparison.Ordinal);
        if(end<0)return null;
        using var input=new MemoryStream(file,start,end-start);
        using var inflater=new System.IO.Compression.ZLibStream(input,System.IO.Compression.CompressionMode.Decompress);
        using var output=new MemoryStream();inflater.CopyTo(output);
        return System.Text.Encoding.Latin1.GetString(output.ToArray());
    }
}
