using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

internal static partial class SelfCheck
{
    /// <summary>
    /// The look of the published application (2026-12-08): the main window, the 3D view's right-click menu, the File menu, a ribbon button's
    /// tool tip, the application settings dialog, an editor window (a new sketch) and the drawing window, each drawn to a picture
    /// (<c>look/*.png</c>) in the light and the dark theme, in English, Chinese and Japanese, and at Windows' scales of 125 % and 150 %.
    /// A window is drawn by <see cref="RenderTargetBitmap"/> at its scale (a pixel of the picture is a pixel of the screen); what Avalonia does
    /// not draw into it is put in where the screen shows it: the native 3D view (its own picture, at the place of its native window, which
    /// must be where Avalonia put the view) and the menus and tool tips (windows of their own, drawn on their own). Beside the pictures,
    /// <c>look/look.json</c> says where the parts of each window are in its picture (the ribbon, the status bar, the panels, the side buttons'
    /// icons, the 3D view, the menu, the dialog's card), where their texts are drawn, and which controls were laid out with no width or no
    /// height; the tests read the pictures there.
    /// </summary>
    private static async Task LookAsync(SelfCheckReport report,string output)
    {
        var folder=Path.Combine(output,"look");
        LookSession? look=null;
        Task Run(string name,Func<LookSession,Task<string>> step)=>
            Step(report,name,()=>look is {} open?step(open):throw new InvalidOperationException("The main window of the look steps was not made."));
        try
        {
            await Step(report,"look-main-window",async ()=>{look=await LookSession.OpenAsync(folder);return await look.MainWindowAsync();});
            await Run("look-view-menu",l=>l.ViewMenuAsync());
            await Run("look-file-menu",l=>l.FileMenuAsync());
            await Run("look-tool-tip",l=>l.ToolTipAsync());
            await Run("look-settings-dialog",l=>l.SettingsDialogAsync());
            await Run("look-editor-window",l=>l.EditorWindowAsync());
            await Run("look-drawing-window",l=>l.DrawingWindowAsync());
        }
        finally
        {
            if(look is not null)
            {
                await File.WriteAllTextAsync(Path.Combine(folder,"look.json"),System.Text.Json.JsonSerializer.Serialize(look.Report,LookJson.Default.LookReport));
                await look.DisposeAsync();
            }
        }
    }
}

/// <summary>A theme, a language and a scale the windows are drawn in.</summary>
internal readonly record struct LookVariant(string Theme,string Language,bool Dark,string Lcid,double Scale)
{
    /// <summary>"light-en"; with the scale when it is not 100 %: "light-en-125".</summary>
    public string Name=>$"{Theme}-{Language}"+(Scale==1?"":$"-{Math.Round(Scale*100):0}");
}

/// <summary>The application's main window with a box selected in a new document, drawn in each theme, language and scale.</summary>
internal sealed class LookSession : IAsyncDisposable
{
    private readonly ServiceProvider services;
    private readonly MainWindow window;
    private readonly MainWindowViewModel main;
    private readonly string folder;
    private readonly Window? previousMain;
    private readonly bool initialDark;
    private readonly int initialCulture;
    private readonly SelectionTarget box;
    public LookReport Report {get;}=new();
    private LookSession(ServiceProvider services,MainWindow window,MainWindowViewModel main,string folder,Window? previousMain,SelectionTarget box)
    {
        this.services=services;this.window=window;this.main=main;this.folder=folder;this.previousMain=previousMain;this.box=box;
        initialDark=main.IsDarkTheme;initialCulture=main.CurrentCultureLCID;
    }
    private static readonly LookVariant[] Variants=
    [
        new("light","en",false,"1033",1),new("dark","en",true,"1033",1),new("light","zh",false,"2052",1),new("dark","zh",true,"2052",1),
        new("light","ja",false,"1041",1),
        // Windows' scales of 125 % and 150 % (a monitor of 120 or 144 dpi), as the windows take them when they come onto such a monitor
        // (LookDpi: the desktop the self-check runs on has one monitor at 96 dpi).
        new("light","en",false,"1033",1.25),new("dark","zh",true,"2052",1.5)
    ];

    public static async Task<LookSession> OpenAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        var collection=new ServiceCollection();
        Services.AppComposition.ConfigureServices(collection);
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        var main=(MainWindowViewModel)window.DataContext!;
        var lifetime=Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var previousMain=lifetime?.MainWindow;
        try
        {
            window.OpensWithDocument=true;window.ShowActivated=false;window.Width=1450;window.Height=900;
            // The editors and the drawing window open beside the application's main window, as they do for the user.
            if(lifetime is not null)lifetime.MainWindow=window;
            window.Show();
            await Until(()=>main.ActiveDocument is not null,()=>"The main window made no document.");
            var document=main.ActiveDocument!;
            await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Block"));
            await Until(()=>document.Scene.Items.Length==1,()=>"The box is not in the document's scene.");
            // The box in the 3D view, fitted as the user would (F), so that it is in the middle of the view.
            await Until(()=>PrimaryPane(window,main) is {Viewport.VisibleBodyCount:1,IsSceneLoading:false},()=>"The box is not shown in the main window's 3D view.");
            document.FitView();
            await Until(()=>PrimaryPane(window,main) is {IsCameraAnimationActive:false},()=>"The 3D view's camera did not come to rest.");
            var item=document.Scene.Items[0];
            var box=new SelectionTarget(item.Path,item.BodyId,document.Session.Snapshot.Bodies[item.BodyId].Geometry.Revision);
            document.Selection.Replace([box]);
            await Task.Delay(300);
            return new LookSession(services,window,main,folder,previousMain,box);
        }
        catch
        {
            if(lifetime is not null)lifetime.MainWindow=previousMain;
            window.CloseAfterSmoke();await Task.Delay(200);await services.DisposeAsync();
            throw;
        }
    }
    public async ValueTask DisposeAsync()
    {
        try
        {
            if(EditorWindows.Current is {} editor)editor.Close();
            DialogHosts.Root?.Close(bool.FalseString);
            await LookDpi.SetAsync(window,1);
            if(main.IsDarkTheme!=initialDark)main.IsDarkTheme=initialDark;
            if(main.CurrentCultureLCID!=initialCulture)main.ChangeCultureCommand.Execute(initialCulture.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        finally
        {
            if(Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime&&ReferenceEquals(lifetime.MainWindow,window))
                lifetime.MainWindow=previousMain;
            window.CloseAfterSmoke();
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }

    private static async Task Until(Func<bool> done,Func<string> state,int milliseconds=20000)
    {
        var clock=Stopwatch.StartNew();
        while(!done())
        {
            if(clock.ElapsedMilliseconds>milliseconds)throw new InvalidOperationException("Not in time: "+state());
            await Task.Delay(20);
        }
    }
    /// <summary>The 3D view of the main window's document (the language's change makes the dock's views again, so it is looked for each time).</summary>
    private static ViewportPane? PrimaryPane(MainWindow window,MainWindowViewModel main)=>
        window.GetVisualDescendants().OfType<ViewportPane>().FirstOrDefault(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,main.ActiveDocument));
    /// <summary>Puts the application into the theme, the language and the scale of <paramref name="variant"/>, as the title bar's buttons and a monitor of that scale do.</summary>
    private async Task ApplyAsync(LookVariant variant)
    {
        if(main.IsDarkTheme!=variant.Dark)main.IsDarkTheme=variant.Dark;
        if(main.CurrentCultureLCID.ToString(System.Globalization.CultureInfo.InvariantCulture)!=variant.Lcid)main.ChangeCultureCommand.Execute(variant.Lcid);
        await Task.Delay(400);
        var actual=Avalonia.Application.Current?.ActualThemeVariant;
        if(actual!=(variant.Dark?Avalonia.Styling.ThemeVariant.Dark:Avalonia.Styling.ThemeVariant.Light))
            throw new InvalidOperationException($"The application is in the {actual} theme, not the {variant.Theme} one.");
        await LookDpi.SetAsync(window,variant.Scale);
    }
    /// <summary>Each variant in turn: <paramref name="draw"/> draws one picture and says what is in it. The main window is at 100 % again afterwards.</summary>
    private async Task<string> EachAsync(string kind,Func<LookVariant,string,Task<LookPicture>> draw)
    {
        var made=new List<string>();
        try
        {
            foreach(var variant in Variants)
            {
                await ApplyAsync(variant);
                var file=$"{kind}-{variant.Name}.png";
                var picture=await draw(variant,file);
                picture.File=file;picture.Kind=kind;picture.Theme=variant.Theme;picture.Language=variant.Language;picture.Scale=variant.Scale;
                picture.ActualTheme=Avalonia.Application.Current?.ActualThemeVariant?.ToString()??"";
                Report.Pictures.Add(picture);
                if(picture.ZeroSized.Count>0)throw new InvalidOperationException($"{file}: laid out with no size: "+string.Join("; ",picture.ZeroSized));
                if(picture.UnderBars.Count>0)throw new InvalidOperationException($"{file}: under a scroll bar: "+string.Join("; ",picture.UnderBars));
                if(picture.Areas.Count==0||picture.Areas.Any(a=>a.Rect.Width<=0||a.Rect.Height<=0))
                    throw new InvalidOperationException($"{file}: a part has no size: "+string.Join(", ",picture.Areas.Where(a=>a.Rect.Width<=0||a.Rect.Height<=0).Select(a=>a.Name)));
                CheckFonts(file,variant.Language,picture);
                made.Add($"{file} {picture.Width}x{picture.Height} ({picture.Areas.Count} parts, {picture.Areas.Sum(a=>a.Texts.Count)} texts, {picture.Icons.Count} icons"+
                    (picture.Fonts.Count>0?$", CJK in {string.Join("/",picture.Fonts)}":"")+(picture.Notes.Count>0?"; "+string.Join("; ",picture.Notes):"")+")");
            }
        }
        finally
        {
            // Back at 100 %, at the size it had (the scaled frame rounds the window by a pixel on the way).
            await LookDpi.SetAsync(window,1);
            if(window.Width!=1450||window.Height!=900){window.Width=1450;window.Height=900;await Task.Delay(300);}
        }
        return string.Join("; ",made);
    }

    // ---- Drawing ----

    /// <summary>
    /// Draws <paramref name="target"/> as it is now at its scale to <paramref name="file"/>, with <paramref name="over"/> drawn over it (the 3D
    /// view, a menu: at their places in the window, in its units), and notes the fonts of the Chinese and Japanese characters of the window
    /// and of <paramref name="popups"/>.
    /// </summary>
    private async Task DrawAsync(TopLevel target,string file,LookPicture picture,IReadOnlyList<(Bitmap Image,Rect At)> over,params TopLevel[] popups)
    {
        double scale=target.RenderScaling;
        var size=target.ClientSize;
        var pixels=new PixelSize(Math.Max(1,(int)Math.Ceiling(size.Width*scale)),Math.Max(1,(int)Math.Ceiling(size.Height*scale)));
        using(var shot=await SnapshotAsync(target))
        using(var bitmap=new RenderTargetBitmap(pixels,new Vector(96*scale,96*scale)))
        {
            // The part of an image to draw is in its pixels (Size is in units: a popup drawn at 150 % is two thirds of its pixels).
            using(var context=bitmap.CreateDrawingContext(true))
            {
                context.DrawImage(shot,new Rect(0,0,shot.PixelSize.Width,shot.PixelSize.Height),new Rect(0,0,shot.PixelSize.Width/scale,shot.PixelSize.Height/scale));
                foreach(var (image,at) in over)context.DrawImage(image,new Rect(0,0,image.PixelSize.Width,image.PixelSize.Height),at);
            }
            bitmap.Save(Path.Combine(folder,file),PngBitmapEncoderOptions.Default);
        }
        var (fonts,texts)=FontsOf([target,..popups]);
        picture.Window=target.GetType().Name;picture.Width=pixels.Width;picture.Height=pixels.Height;picture.Fonts=fonts;picture.FontTexts=texts;
    }
    /// <summary>
    /// <paramref name="top"/> as the compositor draws it on the screen, at its scale. Not <see cref="RenderTargetBitmap"/>: above 100 % it
    /// draws what is inside a Border with a shadow (the dialog's card) scaled a second time, from the window's corner, in Avalonia 12.2.1
    /// (2026-12-08, the settings dialog at 125 % and 150 %; the compositor puts it where the layout has it).
    /// </summary>
    private static async Task<Bitmap> SnapshotAsync(TopLevel top)
    {
        for(int attempt=0;;attempt++)
        {
            var visual=ElementComposition.GetElementVisual(top)??throw new InvalidOperationException($"The {top.GetType().Name} has no composition visual.");
            try
            {
                return await visual.Compositor.CreateCompositionVisualSnapshot(visual,top.RenderScaling);
            }
            catch(InvalidOperationException) when(attempt<3&&top.IsVisible)
            {
                await Task.Delay(150);
            }
        }
    }
    /// <summary>From a window's units to its picture's pixels.</summary>
    private static Func<Rect,Rect> Pixels(TopLevel target)
    {
        double scale=target.RenderScaling;
        return r=>new Rect(r.X*scale,r.Y*scale,r.Width*scale,r.Height*scale);
    }
    /// <summary>
    /// The main window's 3D view as the screen shows it, to be drawn over the window's picture (which leaves the native view's place empty):
    /// the view's own picture, at the host's place. Where Windows has the view's native window must be where Avalonia put the host, at the
    /// window's scale, within a pixel; and the view's picture must be the native window's size. Null while the view is hidden (a dialog of
    /// the main window hides the native views).
    /// </summary>
    private async Task<(Bitmap Image,Rect At)?> ViewAsync(LookPicture picture,bool expectVisible=true)
    {
        ViewportPane? pane=null;
        await Until(()=>(pane=PrimaryPane(window,main)) is {Viewport.VisibleBodyCount:1,IsSceneLoading:false,IsCameraAnimationActive:false,Host.WindowHandle:not 0}&&
            (!expectVisible||LookDpi.IsWindowVisible(pane.Host.WindowHandle)),
            ()=>"The main window's 3D view is not ready.");
        var host=pane!.Host!;nint handle=host.WindowHandle;
        if(!LookDpi.IsWindowVisible(handle)){picture.Notes.Add("3D view hidden");return null;}
        await Task.Delay(150);
        var at=Bounds(host,window);
        double scale=window.RenderScaling;
        if(!LookDpi.GetWindowRect(handle,out var r)||!LookDpi.GetClientRect(handle,out var client))throw new InvalidOperationException("The 3D view's native window has no place.");
        var origin=window.PointToScreen(default);
        var native=new Rect(r.Left-origin.X,r.Top-origin.Y,r.Right-r.Left,r.Bottom-r.Top);
        var expected=Pixels(window)(at);
        static bool Near(double a,double b)=>Math.Abs(a-b)<=1.5;
        if(!Near(native.X,expected.X)||!Near(native.Y,expected.Y)||!Near(native.Right,expected.Right)||!Near(native.Bottom,expected.Bottom))
            throw new InvalidOperationException($"At {scale:P0} the 3D view's native window is at {Format(native)} in the main window, the view's place is {Format(expected)}.");
        var path=Path.Combine(folder,$"view-{Guid.NewGuid():N}.bmp");
        Bitmap image;
        try
        {
            pane.Viewport!.SaveScreenshot(path);
            using var stream=new MemoryStream(await File.ReadAllBytesAsync(path));
            image=new Bitmap(stream);
        }
        finally{File.Delete(path);}
        if(image.PixelSize.Width!=client.Right||image.PixelSize.Height!=client.Bottom)
        {
            image.Dispose();
            throw new InvalidOperationException($"At {scale:P0} the 3D view's picture is {image.PixelSize}, its native window {client.Right}x{client.Bottom}.");
        }
        picture.Areas.Add(new LookArea{Name="Viewport",Rect=LookRect.Of(expected)});
        picture.Notes.Add($"3D view {image.PixelSize.Width}x{image.PixelSize.Height} at {Format(native)}");
        return (image,at);
    }
    /// <summary>
    /// A popup (a menu, a tool tip: a window of its own) drawn on its own at its scale, and its place over the main window's picture, in the
    /// main window's units; with the way from the popup's units to the picture's pixels.
    /// </summary>
    private async Task<(Bitmap Image,Rect At,Func<Rect,Rect> Pixels)> PopupAsync(TopLevel root)
    {
        double scale=root.RenderScaling,windowScale=window.RenderScaling;
        var bitmap=await SnapshotAsync(root);
        var at=root.PointToScreen(default);var origin=window.PointToScreen(default);
        double x=at.X-origin.X,y=at.Y-origin.Y;
        return (bitmap,new Rect(x/windowScale,y/windowScale,bitmap.PixelSize.Width/windowScale,bitmap.PixelSize.Height/windowScale),
            r=>new Rect(x+r.X*scale,y+r.Y*scale,r.Width*scale,r.Height*scale));
    }
    private static string Format(Rect r)=>$"({r.X:0},{r.Y:0}) {r.Width:0}x{r.Height:0}";
    /// <summary>A popup opened for <paramref name="variant"/> is at its scale: one that opened at the monitor's 96 dpi is put onto the variant's monitor.</summary>
    private static async Task<TopLevel> OpenedAsync(Control content,LookVariant variant,string what,LookPicture picture)
    {
        TopLevel? root=null;
        await Until(()=>(root=TopLevel.GetTopLevel(content)) is {} r&&r is not Window&&content.Bounds.Width>0,()=>what+" did not open.");
        if(variant.Scale!=1)picture.Notes.Add($"opened at {root!.RenderScaling:P0}");
        await LookDpi.SetAsync(root!,variant.Scale);
        await Task.Delay(250);
        return root!;
    }

    private static bool IsCjk(char c)=>c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿';
    /// <summary>
    /// The font families the shown texts' Chinese and Japanese characters were laid out in, and a few texts of each. A weight of a family
    /// ("Yu Gothic UI Semibold") counts as its family.
    /// </summary>
    private static (List<string> Fonts,List<string> Texts) FontsOf(IEnumerable<Visual> roots)
    {
        var texts=new SortedDictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(var text in roots.SelectMany(r=>r.GetSelfAndVisualDescendants()).OfType<TextBlock>())
        {
            if(string.IsNullOrEmpty(text.Text)||!text.IsEffectivelyVisible||!text.Text.Any(IsCjk))continue;
            foreach(var line in text.TextLayout.TextLines)
                foreach(var run in line.TextRuns.OfType<Avalonia.Media.TextFormatting.ShapedTextRun>())
                    if(run.Text.Span.IndexOfAnyInRange('぀','ヿ')>=0||run.Text.Span.IndexOfAnyInRange('一','鿿')>=0)
                    {
                        var typeface=run.GlyphRun.GlyphTypeface;
                        string family=string.IsNullOrEmpty(typeface.TypographicFamilyName)?typeface.FamilyName:typeface.TypographicFamilyName;
                        if(!texts.TryGetValue(family,out var list))texts[family]=list=[];
                        string sample=run.Text.ToString().Trim();
                        if(sample.Length>24)sample=sample[..24]+"…";
                        if(list.Count<3&&!list.Contains(sample))list.Add(sample);
                    }
        }
        return([..texts.Keys],[..texts.SelectMany(t=>t.Value.Select(s=>$"{t.Key}: {s}"))]);
    }
    /// <summary>
    /// The Chinese interface's characters are in a Chinese font and the Japanese one's in a Japanese font, as WPF takes them by the elements'
    /// language (Themes/UiFonts.cs), when such a font is installed; the English interface has none of them.
    /// </summary>
    private static void CheckFonts(string file,string language,LookPicture picture)
    {
        if(language is not ("zh" or "ja"))return;
        string[] wanted=language=="ja"?Themes.UiFonts.Japanese:Themes.UiFonts.Chinese,other=language=="ja"?Themes.UiFonts.Chinese:Themes.UiFonts.Japanese;
        var installed=Avalonia.Media.FontManager.Current.SystemFonts.Select(f=>f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(!wanted.Any(installed.Contains))return;
        static bool In(string font,string[] names)=>names.Any(n=>font.Equals(n,StringComparison.OrdinalIgnoreCase)||font.StartsWith(n+" ",StringComparison.OrdinalIgnoreCase));
        var fonts=picture.Fonts;
        if(fonts.Count==0||!fonts.All(f=>In(f,wanted)))
            throw new InvalidOperationException($"{file}: the {(language=="ja"?"Japanese":"Chinese")} characters are in {string.Join(", ",fonts)}, not in {string.Join(" or ",wanted.Where(installed.Contains))}"+
                (fonts.Any(f=>In(f,other))?" (the other language's font)":"")+"; "+
                string.Join("; ",picture.FontTexts.Where(t=>!In(t[..t.IndexOf(": ",StringComparison.Ordinal)],wanted)))+".");
    }

    // ---- The windows ----

    /// <summary>
    /// The main window: its command bar, ribbon, document tabs, status bar, open panels, the side strips' buttons and the 3D view. The title
    /// bar is asked what is under its free part and under the File menu (WM_NCHITTEST, in the screen's pixels at the window's scale).
    /// </summary>
    public Task<string> MainWindowAsync()=>EachAsync("main",async (_,file)=>
    {
        var picture=new LookPicture();
        var view=await ViewAsync(picture);
        try{await DrawAsync(window,file,picture,view is {} v?[v]:[]);}
        finally{view?.Image.Dispose();}
        var pixels=Pixels(window);
        void Add(string name,Control? control)
        {
            if(control is null||!control.IsEffectivelyVisible)throw new InvalidOperationException($"The main window's {name} is not shown.");
            picture.Areas.Add(Area(name,control,window,pixels));
        }
        Add("TitleBar",window.TitleBar);
        Add("Ribbon",window.FindControl<Control>("Ribbon"));
        Add("DocumentTabs",window.FindControl<Control>("DocumentTabs"));
        Add("StatusBar",window.FindControl<Control>("MainStatusBar"));
        var panels=window.GetVisualDescendants().OfType<UserControl>().Where(c=>c.GetType().Name.EndsWith("ToolboxView",StringComparison.Ordinal)&&c.IsEffectivelyVisible).ToArray();
        if(panels.Length==0)throw new InvalidOperationException("No panel is open in the main window.");
        foreach(var panel in panels)Add("Panel:"+panel.GetType().Name,panel);
        // The side buttons: their icons, and their labels as one part.
        var buttons=window.GetVisualDescendants().OfType<ToggleButton>()
            .Where(b=>AutomationProperties.GetAutomationId(b)?.StartsWith("ToggleDockButton_",StringComparison.Ordinal)==true&&b.IsEffectivelyVisible).ToArray();
        if(buttons.Length==0)throw new InvalidOperationException("The side strips have no buttons.");
        Rect strips=default;
        foreach(var button in buttons)
        {
            var bounds=Bounds(button,window);
            strips=strips==default?bounds:strips.Union(bounds);
            var icon=button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().FirstOrDefault();
            picture.Icons.Add(new LookIcon{Name=AutomationProperties.GetAutomationId(button)!,Rect=LookRect.Of(icon is null?default:pixels(VisibleRect(icon,window)??default))});
        }
        picture.Areas.Add(new LookArea{Name="SideStrips",Rect=LookRect.Of(pixels(strips)),Texts=Texts(buttons,window,pixels)});
        picture.ZeroSized.AddRange(ZeroSized(window));picture.Cut.AddRange(Cut(window,window));picture.UnderBars.AddRange(UnderBars(window));
        // The title bar at this scale: its free part is the caption, the File menu the window's content.
        var handle=window.TryGetPlatformHandle()?.Handle??throw new InvalidOperationException("The main window has no window handle.");
        var bar=window.TitleBar;var left=window.LeftWindowCommands;
        var free=bar.PointToScreen(new Point(left.TranslatePoint(new Point(left.Bounds.Width,0),bar)!.Value.X+20,bar.Bounds.Height/2));
        var fileMenu=window.FileMenu.PointToScreen(new Point(window.FileMenu.Bounds.Width/2,window.FileMenu.Bounds.Height/2));
        string onFree=TitleBarCheck.HitAt(handle,free),onFile=TitleBarCheck.HitAt(handle,fileMenu);
        if(onFree!="HTCAPTION"||onFile!="HTCLIENT")
            throw new InvalidOperationException($"At {window.RenderScaling:P0} the title bar's free part at {free} is {onFree} and the File menu at {fileMenu} {onFile}, not HTCAPTION and HTCLIENT.");
        picture.Notes.Add($"title bar {onFree}, File menu {onFile}");
        return picture;
    });

    /// <summary>
    /// The 3D view's right-click menu over the main window, opened as a right click in the middle of the view opens it: the box is there (the
    /// view is fitted), so the click selects it and the menu shows what is done to a body. That the box is found under the click is the
    /// screen's pixels taken to the view's at the window's scale.
    /// </summary>
    public Task<string> ViewMenuAsync()=>EachAsync("menu",async (variant,file)=>
    {
        var document=main.ActiveDocument!;
        ViewportPane? pane=null;
        await Until(()=>(pane=PrimaryPane(window,main)) is {Viewport.VisibleBodyCount:1,IsSceneLoading:false,IsCameraAnimationActive:false,Host.WindowHandle:not 0},
            ()=>"The main window's 3D view is not ready.");
        var host=pane!.Host!;
        document.Selection.Replace([]);await Task.Delay(200);
        var middle=host.PointToScreen(new Point(host.Bounds.Width/2,host.Bounds.Height/2));
        pane!.OpenReviewMenu(new Point(middle.X,middle.Y));
        var menu=pane.ReviewMenu;
        try
        {
            var picture=new LookPicture();
            var root=await OpenedAsync(menu,variant,"The 3D view's menu",picture);
            int selected=document.Selection.Items.Count();
            if(selected!=1)
                throw new InvalidOperationException($"At {window.RenderScaling:P0} a right click in the middle of the 3D view ({middle}) selected {selected} bodies, not the box there.");
            // The Properties panel shows the box the click selected, with its layer (the panel's lists are made again for the new selection).
            var layers=window.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c=>c.Name=="LayerInput"&&c.IsEffectivelyVisible);
            await Until(()=>layers?.SelectedItem is CadLayer,()=>"The Properties panel shows no layer for the box the right click selected.");
            var layer=(CadLayer)layers!.SelectedItem!;
            if(layer.Id!=document.Session.Snapshot.Bodies[box.BodyId].LayerId)throw new InvalidOperationException($"The Properties panel shows the layer {layer.Name}, not the box's.");
            var view=await ViewAsync(picture);
            var popup=await PopupAsync(root);
            try{await DrawAsync(window,file,picture,view is {} v?[v,(popup.Image,popup.At)]:[(popup.Image,popup.At)],root);}
            finally{view?.Image.Dispose();popup.Image.Dispose();}
            picture.Areas.Add(Area("Menu",menu,root,popup.Pixels));
            picture.ZeroSized.AddRange(ZeroSized(root));picture.Cut.AddRange(Cut(root,root));picture.UnderBars.AddRange(UnderBars(root));
            picture.Notes.Add($"menu at {root.RenderScaling:P0}, {menu.Items.OfType<MenuItem>().Count(i=>i.IsVisible)} rows; the panel shows the layer {layer.Name}");
            return picture;
        }
        finally
        {
            menu.Close();
            await Until(()=>!menu.IsOpen,()=>"The 3D view's menu did not close.");
            document.Selection.Replace([box]);await Task.Delay(150);
        }
    });

    /// <summary>The File menu of the title bar, open over the main window.</summary>
    public Task<string> FileMenuAsync()=>EachAsync("filemenu",async (variant,file)=>
    {
        var item=window.FileMenu;
        item.Open();
        try
        {
            Popup? popup=null;
            await Until(()=>(popup=item.GetVisualDescendants().OfType<Popup>().FirstOrDefault()) is {IsOpen:true,Child:not null},()=>"The File menu did not open.");
            var content=(Control)popup!.Child!;
            var picture=new LookPicture();
            var root=await OpenedAsync(content,variant,"The File menu",picture);
            var view=await ViewAsync(picture);
            var drawn=await PopupAsync(root);
            try{await DrawAsync(window,file,picture,view is {} v?[v,(drawn.Image,drawn.At)]:[(drawn.Image,drawn.At)],root);}
            finally{view?.Image.Dispose();drawn.Image.Dispose();}
            picture.Areas.Add(Area("FileMenu",content,root,drawn.Pixels));
            picture.ZeroSized.AddRange(ZeroSized(root));picture.Cut.AddRange(Cut(root,root));picture.UnderBars.AddRange(UnderBars(root));
            picture.Notes.Add($"menu at {root.RenderScaling:P0}");
            return picture;
        }
        finally
        {
            item.Close();
            await Until(()=>!item.IsSubMenuOpen,()=>"The File menu did not close.");
        }
    });

    /// <summary>The tool tip shown last (a window of its own; Avalonia gives no way from the control to it).</summary>
    private static ToolTip? shownTip;
    static LookSession()=>Control.LoadedEvent.AddClassHandler<ToolTip>((tip,_)=>shownTip=tip);
    /// <summary>The tool tip of the ribbon's first button that has one, shown over the main window as a pointer resting on the button shows it.</summary>
    public Task<string> ToolTipAsync()=>EachAsync("tooltip",async (variant,file)=>
    {
        var ribbon=window.FindControl<Control>("Ribbon")??throw new InvalidOperationException("The main window has no ribbon.");
        var button=ribbon.GetVisualDescendants().OfType<Button>().FirstOrDefault(b=>b.IsEffectivelyVisible&&b.Bounds.Width>0&&ToolTip.GetTip(b) is not null)
            ??throw new InvalidOperationException("No button of the ribbon has a tool tip.");
        shownTip=null;
        // A tool tip opens at the pointer, which a program cannot move on the self-check's desktop (it is not the input desktop): the
        // pointer stays in the screen's corner, and the tip opened there, outside the window. Here it opens under the button, where a
        // pointer resting on the button puts it; the button's own placement comes back afterwards.
        ToolTip.SetPlacement(button,PlacementMode.Bottom);
        ToolTip.SetIsOpen(button,true);
        try
        {
            await Until(()=>shownTip is not null,()=>"The tool tip did not open.");
            var tip=shownTip!;
            var picture=new LookPicture();
            var root=await OpenedAsync(tip,variant,"The tool tip",picture);
            var view=await ViewAsync(picture);
            var drawn=await PopupAsync(root);
            try{await DrawAsync(window,file,picture,view is {} v?[v,(drawn.Image,drawn.At)]:[(drawn.Image,drawn.At)],root);}
            finally{view?.Image.Dispose();drawn.Image.Dispose();}
            picture.Areas.Add(Area("ToolTip",tip,root,drawn.Pixels));
            picture.ZeroSized.AddRange(ZeroSized(root));picture.Cut.AddRange(Cut(root,root));picture.UnderBars.AddRange(UnderBars(root));
            picture.Notes.Add($"tip \"{ToolTip.GetTip(button)}\" at {root.RenderScaling:P0}");
            return picture;
        }
        finally{ToolTip.SetIsOpen(button,false);button.ClearValue(ToolTip.PlacementProperty);}
    });

    /// <summary>The application settings in the main window's dialog: its card and the texts on it.</summary>
    public Task<string> SettingsDialogAsync()=>EachAsync("settings",async (_,file)=>
    {
        var host=DialogHosts.Root??throw new InvalidOperationException("The main window has no dialog host.");
        main.OpenApplicationSettingsCommand.Execute(null);
        Border? card=null;
        await Until(()=>host.IsOpen&&(card=Card(host)) is {Bounds.Width:>0,Bounds.Height:>0},()=>"The settings dialog did not open.");
        await Task.Delay(400);
        try
        {
            var picture=new LookPicture();
            var view=await ViewAsync(picture,expectVisible:false);
            try{await DrawAsync(window,file,picture,view is {} v?[v]:[]);}
            finally{view?.Image.Dispose();}
            var pixels=Pixels(window);
            picture.Areas.Add(new LookArea{Name="Card",Rect=LookRect.Of(pixels(Bounds(card!,window))),Texts=Texts([card!],window,pixels)});
            picture.ZeroSized.AddRange(ZeroSized(card!));picture.Cut.AddRange(Cut(card!,window));picture.UnderBars.AddRange(UnderBars(card!));
            return picture;
        }
        finally{host.Close(bool.FalseString);await Until(()=>!host.IsOpen,()=>"The settings dialog did not close.");}
    });
    /// <summary>The card of the dialog host's open dialog: the dimmed layer's only child.</summary>
    private static Border? Card(DialogHost host)=>host.Children.OfType<Border>().FirstOrDefault(b=>b.IsVisible&&b.Child is Border)?.Child as Border;

    /// <summary>A new sketch's editor window, as New sketch opens it beside the main window, at the variant's scale.</summary>
    public Task<string> EditorWindowAsync()=>EachAsync("editor",async (variant,file)=>
    {
        var running=main.NewSketchCommand.ExecuteAsync(null);
        Window? editor=null;
        try
        {
            await Until(()=>(editor=EditorWindows.Current) is SketchEditorWindow {IsVisible:true,Bounds.Width:>0},()=>"The sketch editor did not open.");
            await LookDpi.SetAsync(editor!,variant.Scale);
            await Task.Delay(600);
            var picture=new LookPicture();
            await DrawAsync(editor!,file,picture,[]);
            picture.Areas.Add(Area("Editor",editor!,editor!,Pixels(editor!)));
            // The part of the constraint panel in view and its "Delete selected" (2026-12-08: it kept to the left, and Fluent's taller inputs put
            // it half below the panel's scroll area; PublishedLook checks it is whole in view and as wide as the panel, as in the WPF editor).
            if(editor is SketchEditorWindow sketch&&sketch.DeleteConstraintButton.FindAncestorOfType<ScrollViewer>() is {} panel&&
               panel.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().FirstOrDefault() is {} inView)
            {
                picture.Areas.Add(new LookArea{Name="ConstraintPanel",Rect=LookRect.Of(Pixels(editor!)(Bounds(inView,editor!)))});
                picture.Areas.Add(new LookArea{Name="DeleteSelected",Rect=LookRect.Of(Pixels(editor!)(Bounds(sketch.DeleteConstraintButton,editor!)))});
            }
            picture.ZeroSized.AddRange(ZeroSized(editor!));picture.Cut.AddRange(Cut(editor!,editor!));picture.UnderBars.AddRange(UnderBars(editor!));
            return picture;
        }
        finally
        {
            if(EditorWindows.Current is {} open){open.Close();await Until(()=>EditorWindows.Current is null,()=>"The sketch editor did not close.");}
            await Task.WhenAny(running,Task.Delay(30000));
        }
    });

    /// <summary>The document's technical drawing window, as the ribbon opens it, at the variant's scale.</summary>
    public Task<string> DrawingWindowAsync()=>EachAsync("drawing",async (variant,file)=>
    {
        main.OpenTechnicalDrawingCommand.Execute(null);
        TechnicalDrawingWindow? drawing=null;
        try
        {
            await Until(()=>(drawing=window.OwnedWindows.OfType<TechnicalDrawingWindow>().FirstOrDefault()) is {IsVisible:true,Bounds.Width:>0},
                ()=>"The drawing window did not open: "+main.StatusText);
            await LookDpi.SetAsync(drawing!,variant.Scale);
            await Task.Delay(800);
            var picture=new LookPicture();
            await DrawAsync(drawing!,file,picture,[]);
            picture.Areas.Add(Area("Drawing",drawing!,drawing!,Pixels(drawing!)));
            // A filled button and, while there is no sheet, a disabled one, whose shadow and edge PublishedLook checks against the WPF
            // pictures' (2026-12-08: Fluent's button clipped the shadow away, and a disabled one's edge was darker than its fill).
            picture.Areas.Add(new LookArea{Name="FilledButton",Rect=LookRect.Of(Pixels(drawing!)(Bounds(drawing!.AddSheetButton,drawing!)))});
            if(!drawing!.AddViewButton.IsEffectivelyEnabled)
                picture.Areas.Add(new LookArea{Name="DisabledFilledButton",Rect=LookRect.Of(Pixels(drawing!)(Bounds(drawing!.AddViewButton,drawing!)))});
            picture.ZeroSized.AddRange(ZeroSized(drawing!));picture.Cut.AddRange(Cut(drawing!,drawing!));picture.UnderBars.AddRange(UnderBars(drawing!));
            return picture;
        }
        finally
        {
            if(drawing is not null)
            {
                var closing=drawing;closing.Close();
                await Until(()=>!window.OwnedWindows.Contains(closing),()=>"The drawing window did not close.");
            }
        }
    });

    // ---- Where things are in a picture ----

    private static LookArea Area(string name,Control control,Visual root,Func<Rect,Rect> pixels)=>
        new(){Name=name,Rect=LookRect.Of(pixels(Bounds(control,root))),Texts=Texts([control],root,pixels)};
    /// <summary>The box <paramref name="control"/> takes in <paramref name="root"/>, in its units.</summary>
    private static Rect Bounds(Visual control,Visual root)=>
        control.TransformToVisual(root) is {} m?new Rect(control.Bounds.Size).TransformToAABB(m):default;
    /// <summary>The part of <paramref name="control"/> its clipping ancestors and the root leave in sight, or null when hardly anything is.</summary>
    private static Rect? VisibleRect(Visual control,Visual root)
    {
        if(control.TransformToVisual(root) is not {} m)return null;
        var rect=new Rect(control.Bounds.Size).TransformToAABB(m);
        for(var parent=control.GetVisualParent();parent is not null&&!ReferenceEquals(parent,root);parent=parent.GetVisualParent())
            if(parent.ClipToBounds&&parent.TransformToVisual(root) is {} pm)rect=rect.Intersect(new Rect(parent.Bounds.Size).TransformToAABB(pm));
        rect=rect.Intersect(new Rect(root.Bounds.Size));
        return rect.Width>=4&&rect.Height>=4?rect:null;
    }
    private static double Opacity(Visual control,Visual root)
    {
        double opacity=1;
        for(Visual? v=control;v is not null;v=ReferenceEquals(v,root)?null:v.GetVisualParent())opacity*=v.Opacity;
        return opacity;
    }
    /// <summary>The texts drawn in <paramref name="parts"/>: visible, not faded out, with something in sight; the largest first; in the picture's pixels.</summary>
    private static List<LookText> Texts(IEnumerable<Control> parts,Visual root,Func<Rect,Rect> pixels)=>
    [
        ..parts.SelectMany(p=>p.GetSelfAndVisualDescendants()).OfType<TextBlock>().Distinct()
            .Where(t=>!string.IsNullOrWhiteSpace(t.Text)&&t.IsEffectivelyVisible&&Opacity(t,root)>=0.3)
            .Select(t=>(Text:t.Text!,Rect:VisibleRect(t,root))).Where(t=>t.Rect is not null)
            .OrderByDescending(t=>t.Rect!.Value.Width*t.Rect.Value.Height).Take(60)
            .Select(t=>new LookText{Text=t.Text,Rect=LookRect.Of(pixels(t.Rect!.Value))})
    ];
    /// <summary>
    /// The controls laid out with no width or no height though they are shown: texts, buttons, menus, inputs, lists and icons. Only the
    /// outermost of them is named (what is inside it has no room either); the scroll bars' own parts are left out.
    /// </summary>
    private static IEnumerable<string> ZeroSized(Visual root)
    {
        var found=new List<string>();
        void Walk(Visual visual)
        {
            if(!visual.IsVisible||visual.Opacity<0.05||visual is ScrollBar)return;
            if(visual is Control control&&Checked(control)&&(control.Bounds.Width<1||control.Bounds.Height<1))
            {
                found.Add(Describe(control,root));
                return;
            }
            foreach(var child in visual.GetVisualChildren())Walk(child);
        }
        Walk(root);
        return found;
    }
    /// <summary>
    /// What a scroll bar lies over: the inputs, buttons, texts and table cells in sight that a bar in sight covers by a pixel or more. The
    /// bars stand beside what they scroll (2026-12-16, Themes/Panels.axaml): Fluent's lay over it, on the arrows of the choices and on the
    /// up and down buttons of the number boxes.
    /// </summary>
    internal static IEnumerable<string> UnderBars(Visual root)
    {
        var bars=Bars(root);
        if(bars.Count==0)yield break;
        foreach(var control in root.GetVisualDescendants().OfType<Control>())
        {
            if(control is not (Button or ComboBox or TextBox or NumericUpDown or DataGridCell)&&!(control is TextBlock {Text:{} text}&&!string.IsNullOrWhiteSpace(text)))continue;
            if(!control.IsEffectivelyVisible||control.FindAncestorOfType<ScrollBar>() is not null||VisibleRect(control,root) is not {} rect)continue;
            foreach(var (bar,at) in bars)
            {
                // A text box of several lines has its bar inside it.
                if(control.IsVisualAncestorOf(bar))continue;
                var over=rect.Intersect(at);
                if(over.Width>=1&&over.Height>=1)yield return $"{Describe(control,root)} under {bar.Name} by {over.Width:0.#}x{over.Height:0.#}";
            }
        }
    }
    /// <summary>The scroll bars in sight in <paramref name="root"/> and where they are.</summary>
    internal static IReadOnlyList<(ScrollBar Bar,Rect Rect)> Bars(Visual root)=>
    [
        ..root.GetVisualDescendants().OfType<ScrollBar>().Where(b=>b.IsEffectivelyVisible&&Opacity(b,root)>=0.05)
            .Select(b=>(Bar:b,Rect:VisibleRect(b,root))).Where(b=>b.Rect is not null).Select(b=>(b.Bar,b.Rect!.Value))
    ];
    private static bool Checked(Control control)=>control switch
    {
        TextBlock text=>!string.IsNullOrWhiteSpace(text.Text),
        // A list with nothing in it takes no room by design (the command line's suggestions, as in the WPF interface).
        ListBox list=>list.ItemCount>0,
        Button or MenuItem or ComboBox or TextBox or NumericUpDown or Avalonia.Controls.Shapes.Path=>true,
        _=>control.GetType().Name=="MaterialIcon"
    };
    /// <summary>
    /// The texts shown only in part: a label or a text box whose text the boxes around it cut by two pixels or more (told in look.json, not
    /// refused). A text a scrolled list or panel cuts at its edge is scrolled, not cut, and is left out; a text box's own text is cut by
    /// its box.
    /// </summary>
    private static IEnumerable<string> Cut(Visual part,Visual root)
    {
        foreach(var control in part.GetSelfAndVisualDescendants().OfType<Control>())
        {
            var (text,layout,offset)=control switch
            {
                TextBlock t=>(t.Text,t.TextLayout,new Point(t.Padding.Left,t.Padding.Top)),
                Avalonia.Controls.Presenters.TextPresenter p=>(p.Text,p.TextLayout,default(Point)),
                _=>(null,null,default)
            };
            if(string.IsNullOrWhiteSpace(text)||layout is null||!control.IsEffectivelyVisible||Opacity(control,root)<0.3||control.TransformToVisual(root) is not {} m)continue;
            // Where the lines are drawn in the box: an aligned line starts further in.
            double start=layout.TextLines.Count>0?layout.TextLines.Min(l=>l.Start):0,end=layout.TextLines.Count>0?layout.TextLines.Max(l=>l.Start+l.WidthIncludingTrailingWhitespace):layout.WidthIncludingTrailingWhitespace;
            var full=new Rect(offset.X+start,offset.Y,end-start,layout.Height).TransformToAABB(m);
            if(full.Width<4||full.Height<4)continue;
            var seen=full;bool scrolled=false;
            for(var parent=control.GetVisualParent();parent is not null&&!ReferenceEquals(parent,root);parent=parent.GetVisualParent())
            {
                if(!parent.ClipToBounds||parent.TransformToVisual(root) is not {} pm)continue;
                var clip=seen.Intersect(new Rect(parent.Bounds.Size).TransformToAABB(pm));
                if(clip.Width*clip.Height<seen.Width*seen.Height-0.5&&parent is Avalonia.Controls.Presenters.ScrollContentPresenter&&control is TextBlock)scrolled=true;
                seen=clip;
            }
            seen=seen.Intersect(new Rect(root.Bounds.Size));
            double shown=seen.Width*seen.Height/(full.Width*full.Height);
            if(scrolled||shown<=0||full.Width-seen.Width<2&&full.Height-seen.Height<2)continue;
            yield return $"{Describe(control,root)}{(control is TextBlock?"":$" \"{text}\"")}: {shown:P0} shown ({seen.Width:0}x{seen.Height:0} of {full.Width:0}x{full.Height:0})";
        }
    }
    private static string Describe(Control control,Visual root)
    {
        var chain=new List<string>();
        for(Visual? v=control;v is not null&&!ReferenceEquals(v,root)&&chain.Count<6;v=v.GetVisualParent())
            chain.Add(v is Control {Name:{Length:>0} name}?$"{v.GetType().Name}#{name}":v.GetType().Name);
        string what=control switch{TextBlock t=>$" \"{t.Text}\"",ContentControl {Content:string s}=>$" \"{s}\"",_=>""};
        return $"{string.Join(" < ",chain)}{what} {control.Bounds.Width:0.#}x{control.Bounds.Height:0.#}";
    }
}

/// <summary>
/// Windows' scale for a window, as a monitor of another dpi gives it: WM_DPICHANGED with the new dpi and the window's place with its size
/// scaled, the message Windows sends a window that comes onto such a monitor. The desktop the self-check runs on (and the hidden desktop of
/// the tests) has the one monitor of the machine, whose dpi a program cannot change; the windows take the message as they take Windows'
/// own (Avalonia's window procedure lays them out again at the new scale, and NativeControlHost moves the 3D view's native window).
/// What this cannot show is what Windows itself draws at a scale (the caption buttons' size, the non-client frame): the window's own dpi
/// stays the monitor's.
/// </summary>
internal static partial class LookDpi
{
    private const uint WmDpiChanged=0x02E0;
    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect32 {public int Left,Top,Right,Bottom;}

    public static async Task SetAsync(TopLevel top,double scale)
    {
        if(Math.Abs(top.RenderScaling-scale)<0.001)return;
        var handle=top.TryGetPlatformHandle()?.Handle??throw new InvalidOperationException($"The {top.GetType().Name} has no window handle.");
        if(!GetWindowRect(handle,out var now)||!GetClientRect(handle,out var client))throw new InvalidOperationException($"The {top.GetType().Name} has no place.");
        double factor=scale/top.RenderScaling;
        int width=(int)Math.Round(client.Right*factor),height=(int)Math.Round(client.Bottom*factor);
        var suggested=new Rect32{Left=now.Left,Top=now.Top,Right=now.Left+(int)Math.Round((now.Right-now.Left)*factor),Bottom=now.Top+(int)Math.Round((now.Bottom-now.Top)*factor)};
        int dpi=(int)Math.Round(96*scale);
        SendMessageW(handle,WmDpiChanged,(nint)((dpi<<16)|dpi),ref suggested);
        for(int i=0;i<200&&Math.Abs(top.RenderScaling-scale)>=0.001;i++)await Task.Delay(10);
        if(Math.Abs(top.RenderScaling-scale)>=0.001)
            throw new InvalidOperationException($"The {top.GetType().Name} stayed at {top.RenderScaling:P0} after WM_DPICHANGED for {dpi} dpi.");
        // The client area exactly scaled. The suggested place scales the whole window, frame included, as a real change of monitor does;
        // but Windows draws a standard frame (an editor window's title bar and borders) at the monitor's dpi, which a message does not
        // change, so there the client area came out larger by a part of the frame; the main window's own frame is scaled by Avalonia.
        // A popup takes the size of its content and is left as it is.
        if(top is Window&&GetWindowRect(handle,out var placed)&&GetClientRect(handle,out var inside)&&(inside.Right!=width||inside.Bottom!=height))
            SetWindowPos(handle,0,0,0,placed.Right-placed.Left+width-inside.Right,placed.Bottom-placed.Top+height-inside.Bottom,SwpNoMove|SwpNoZOrder|SwpNoActivate);
        // Laid out again, and the native 3D view moved and drawn at its new size.
        await Task.Delay(400);
    }

    [LibraryImport("user32.dll",EntryPoint="SendMessageW")]
    private static partial nint SendMessageW(nint window,uint message,nint wParam,ref Rect32 lParam);
    private const uint SwpNoMove=0x0002,SwpNoZOrder=0x0004,SwpNoActivate=0x0010;
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetWindowRect(nint window,out Rect32 rect);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetClientRect(nint window,out Rect32 rect);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    internal static partial bool IsWindowVisible(nint window);
}

internal sealed class LookReport {public List<LookPicture> Pictures {get;set;}=[];}
internal sealed class LookPicture
{
    public string File {get;set;}="";
    /// <summary>main, menu, filemenu, tooltip, settings, editor or drawing.</summary>
    public string Kind {get;set;}="";
    public string Window {get;set;}="";
    public string Theme {get;set;}="";
    public string Language {get;set;}="";
    /// <summary>Windows' scale the window was drawn at (1 at 96 dpi); the picture's pixels are the screen's.</summary>
    public double Scale {get;set;}=1;
    public string ActualTheme {get;set;}="";
    public int Width {get;set;}
    public int Height {get;set;}
    public List<LookArea> Areas {get;set;}=[];
    public List<LookIcon> Icons {get;set;}=[];
    public List<string> ZeroSized {get;set;}=[];
    /// <summary>The controls a scroll bar lies over (<see cref="LookSession.UnderBars"/>).</summary>
    public List<string> UnderBars {get;set;}=[];
    /// <summary>Texts shown only in part (told, not refused).</summary>
    public List<string> Cut {get;set;}=[];
    /// <summary>The fonts the window's Chinese and Japanese characters were laid out in (their glyph runs' font families).</summary>
    public List<string> Fonts {get;set;}=[];
    /// <summary>For each of <see cref="Fonts"/>, a few of the texts laid out in it ("font: text").</summary>
    public List<string> FontTexts {get;set;}=[];
    /// <summary>What else was found: where the 3D view's native window is, the title bar's hits, the menu's scale.</summary>
    public List<string> Notes {get;set;}=[];
}
internal sealed class LookArea
{
    public string Name {get;set;}="";
    public LookRect Rect {get;set;}=new();
    public List<LookText> Texts {get;set;}=[];
}
internal sealed class LookText {public string Text {get;set;}="";public LookRect Rect {get;set;}=new();}
internal sealed class LookIcon {public string Name {get;set;}="";public LookRect Rect {get;set;}=new();}
/// <summary>A box in a picture's pixels, rounded inwards.</summary>
internal sealed class LookRect
{
    public int X {get;set;}
    public int Y {get;set;}
    public int Width {get;set;}
    public int Height {get;set;}
    public static LookRect Of(Rect rect)
    {
        int left=(int)Math.Ceiling(rect.X),top=(int)Math.Ceiling(rect.Y),right=(int)Math.Floor(rect.Right),bottom=(int)Math.Floor(rect.Bottom);
        return new LookRect{X=left,Y=top,Width=Math.Max(0,right-left),Height=Math.Max(0,bottom-top)};
    }
}

[JsonSourceGenerationOptions(WriteIndented=true)]
[JsonSerializable(typeof(LookReport))]
internal sealed partial class LookJson:JsonSerializerContext;
