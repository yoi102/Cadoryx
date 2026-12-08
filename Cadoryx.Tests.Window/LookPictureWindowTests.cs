using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cadoryx.Commands;
using Cadoryx.Editor;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Settings;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// A test that writes the WPF interface's pictures for the comparison with the Avalonia interface; it runs only when CADORYX_WPF_LOOK names
/// the folder for them (and the software OpenGL of the 3D view is there).
/// </summary>
public sealed class LookFactAttribute:FactAttribute
{
    public LookFactAttribute()
    {
        if(SoftwareOpenGl.Folder is null)Skip="Software OpenGL (Mesa) is not on this machine.";
        else if(Environment.GetEnvironmentVariable("CADORYX_WPF_LOOK") is not {Length:>0})Skip="CADORYX_WPF_LOOK does not name a folder for the pictures.";
    }
}

/// <summary>
/// 2026-12-08: the WPF interface's windows drawn to pictures as the Avalonia interface's self-check draws its own (its look steps,
/// Cadoryx.Avalonia/Diagnostics/SelfCheck.Look.cs), so that the two can be compared colour by colour in both themes: the main window (1450x900,
/// a new document with a 40x30x20 box selected), the application settings dialog over it, a new sketch's editor window and the technical
/// drawing window, in the light and the dark theme in English, each drawn by WPF at 96 dpi (<c>main-light-en.png</c> and so on), with
/// <c>look.json</c> saying where the same named parts are in each picture (TitleBar, Ribbon, DocumentTabs, StatusBar, the panels, SideStrips,
/// Dock, the dialog's Card, Editor, Drawing) and where their texts are. The theme is changed as the title bar's button changes it. The
/// native 3D view is not in the pictures (it is a window of its own), as in the Avalonia ones.
/// </summary>
public sealed partial class EditorWindowTests
{
    private sealed record LookRect(int X,int Y,int Width,int Height)
    {
        public static LookRect Of(Rect r)
        {
            int left=(int)Math.Ceiling(r.X),top=(int)Math.Ceiling(r.Y),right=(int)Math.Floor(r.Right),bottom=(int)Math.Floor(r.Bottom);
            return new(left,top,Math.Max(0,right-left),Math.Max(0,bottom-top));
        }
    }
    private sealed record LookText(string Text,LookRect Rect);
    private sealed record LookArea(string Name,LookRect Rect,List<LookText> Texts);
    private sealed record LookPicture(string File,string Kind,string Window,string Theme,string Language,int Width,int Height,List<LookArea> Areas,bool Active)
    {
        /// <summary>The main picture's: the brushes of the theme as they are resolved (Material Design's and MahApps' by name, the docking theme's by its keys).</summary>
        public SortedDictionary<string,string>? Brushes {get;init;}
        /// <summary>The main picture's: each side button's state and the colours its template draws it in.</summary>
        public List<LookSideButton>? SideButtons {get;init;}
    }
    private sealed record LookSideButton(string Name,LookRect Rect,bool? Checked,bool? PanelFocused,string? Foreground,string? Background,string? Border);

    [LookFact]
    public Task TheWindowsAreDrawnToPicturesInBothThemesForTheComparisonWithAvalonia()
    {
        var folder=Environment.GetEnvironmentVariable("CADORYX_WPF_LOOK")!;
        Directory.CreateDirectory(folder);
        var pictures=new List<LookPicture>();
        return InMainWindow(settings=>settings.General.CultureLcid=1033,async (window,main,_)=>
        {
            window.Width=1450;window.Height=900;await HiddenDesktop.Settle(400);
            var document=main.ActiveDocument!;
            await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
            await Until(()=>document.Scene.Items.Length==1);
            var item=document.Scene.Items[0];
            document.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,document.Session.Snapshot.Bodies[item.BodyId].Geometry.Revision)]);
            await HiddenDesktop.Settle(400);
            bool initial=main.IsDarkTheme;
            try
            {
                foreach(var (theme,dark) in new[]{("light",false),("dark",true)})
                {
                    if(main.IsDarkTheme!=dark)main.IsDarkTheme=dark;
                    // As the user works in it: the main window active (its title bar in the primary colour; grey while another window is).
                    window.Activate();await HiddenDesktop.Settle(600);
                    pictures.Add(MainPicture(window,folder,theme));
                    pictures.Add(await SettingsPicture(window,main,folder,theme));
                    pictures.Add(await EditorPicture(main,folder,theme));
                    pictures.Add(await DrawingPicture(window,main,folder,theme));
                }
            }
            finally{if(main.IsDarkTheme!=initial)main.IsDarkTheme=initial;await HiddenDesktop.Settle(200);}
            File.WriteAllText(Path.Combine(folder,"look.json"),JsonSerializer.Serialize(new{Pictures=pictures},new JsonSerializerOptions{WriteIndented=true}));
            Assert.Equal(8,pictures.Count);
            Assert.All(pictures,p=>Assert.True(p.Areas.Count>0&&p.Areas.All(a=>a.Rect.Width>0&&a.Rect.Height>0),p.File));
        });
    }

    // ---- The windows ----

    private static LookPicture MainPicture(Window window,string folder,string theme)
    {
        window.UpdateLayout();
        string file=$"main-{theme}-en.png";
        LookSave(LookDraw(window),Path.Combine(folder,file));
        var areas=new List<LookArea>();
        void Add(string name,FrameworkElement? element)
        {
            Assert.True(element is {IsVisible:true,ActualWidth:>0,ActualHeight:>0},$"The main window's {name} is not shown.");
            areas.Add(LookAreaOf(name,element!,window));
        }
        var title=window.Template?.FindName("PART_WindowTitleBackground",window) as FrameworkElement??window.Template?.FindName("PART_TitleBar",window) as FrameworkElement;
        Add("TitleBar",title);
        Add("Ribbon",window.FindName("Ribbon") as FrameworkElement);
        Add("DocumentTabs",Tree(window).OfType<FrameworkElement>().Where(e=>e.GetType().Name=="LayoutDocumentPaneControl"&&e.IsVisible&&e.ActualWidth>0).OrderByDescending(e=>e.ActualWidth*e.ActualHeight).FirstOrDefault());
        Add("StatusBar",window.FindName("MainStatusBar") as FrameworkElement);
        Add("Dock",window.FindName("dockManager") as FrameworkElement);
        foreach(var panel in Tree(window).OfType<UserControl>().Where(c=>c.GetType().Name.EndsWith("ToolboxView",StringComparison.Ordinal)&&c.IsVisible&&c.ActualWidth>0))
            areas.Add(LookAreaOf("Panel:"+panel.GetType().Name,panel,window));
        var buttons=Tree(window).OfType<FrameworkElement>().Where(e=>e.GetType().Name=="ToggleDockButton"&&e.IsVisible&&e.ActualWidth>0).ToArray();
        Assert.NotEmpty(buttons);
        Rect strips=Rect.Empty;foreach(var b in buttons)strips.Union(LookBounds(b,window));
        areas.Add(new("SideStrips",LookRect.Of(strips),LookTexts(buttons,window)));
        var sideButtons=buttons.Select(b=>
        {
            var bd=(b as Control)?.Template?.FindName("Bd",b) as Border;
            return new LookSideButton((b as ContentControl)?.Content?.ToString()??"",LookRect.Of(LookBounds(b,window)),
                b.GetType().GetProperty("IsChecked")?.GetValue(b) as bool?,b.GetType().GetProperty("IsAnchorableFocused")?.GetValue(b) as bool?,
                LookColour((b as Control)?.Foreground),LookColour(bd?.Background),LookColour(bd?.BorderBrush));
        }).ToList();
        return new(file,"main",window.GetType().Name,theme,"en",(int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),areas,window.IsActive)
            {Brushes=LookBrushes(window),SideButtons=sideButtons};
    }

    /// <summary>
    /// The colours of the theme by name: every solid brush of the application's resources named MaterialDesign… or MahApps.Brushes…, and every
    /// key of the docking theme (AvalonDock.Themes.Arc's ResourceKeys) as the dock resolves it.
    /// </summary>
    private static SortedDictionary<string,string> LookBrushes(Window window)
    {
        var brushes=new SortedDictionary<string,string>(StringComparer.Ordinal);
        IEnumerable<ResourceDictionary> All(ResourceDictionary dictionary)=>[dictionary,..dictionary.MergedDictionaries.SelectMany(All)];
        foreach(var key in All(Application.Current.Resources).SelectMany(d=>d.Keys.OfType<string>()).Distinct())
            if((key.StartsWith("MaterialDesign",StringComparison.Ordinal)||key.StartsWith("MahApps.Brushes",StringComparison.Ordinal))&&
               LookColour(window.TryFindResource(key)) is {} colour)
                brushes[key]=colour;
        if(window.FindName("dockManager") is FrameworkElement dock&&Type.GetType("AvalonDock.Themes.Arc.Themes.ResourceKeys, AvalonDock.Themes.Arc") is {} keys)
            foreach(var (name,key) in keys.GetFields(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static).Select(f=>(f.Name,f.GetValue(null)))
                         .Concat(keys.GetProperties(System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.Static).Select(p=>(p.Name,p.GetValue(null)))))
                if(key is not null&&LookColour(dock.TryFindResource(key)) is {} colour)brushes["Arc."+name]=colour;
        return brushes;
    }
    private static string? LookColour(object? value)=>value switch
    {
        SolidColorBrush brush=>$"#{(byte)Math.Round(brush.Color.A*brush.Opacity):X2}{brush.Color.R:X2}{brush.Color.G:X2}{brush.Color.B:X2}",
        Color c=>$"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}",
        _=>null,
    };

    /// <summary>The application settings in the main window's dialog host; the card is drawn over the dimmed window where it is shown.</summary>
    private static async Task<LookPicture> SettingsPicture(Window window,MainWindowViewModel main,string folder,string theme)
    {
        main.OpenApplicationSettingsCommand.Execute(null);
        ApplicationSettingsWindow? dialog=null;
        await Until(()=>(dialog=DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost)?.Content as ApplicationSettingsWindow) is {IsLoaded:true,ActualWidth:>0},()=>"The settings dialog did not open.");
        // Long enough for the dialog host's dimming to end (it fades in).
        await HiddenDesktop.Settle(1500);
        try
        {
            window.UpdateLayout();dialog!.UpdateLayout();
            // The card: the dialog content's outermost element in its own visual tree (a popup's) or its Card in the window's.
            var root=LookRoot(dialog);
            FrameworkElement card=LookAncestors(dialog).OfType<Card>().LastOrDefault() as FrameworkElement??dialog;
            string file=$"settings-{theme}-en.png";
            var picture=LookDraw(window);
            if(!ReferenceEquals(root,window)&&root is Visual popup)
            {
                // The card is in a popup of its own: drawn at its place over the window, as Windows composes them.
                var at=popup.PointToScreen(new Point(0,0))-window.PointToScreen(new Point(0,0));
                var drawn=LookDraw((FrameworkElement)popup);
                var visual=new DrawingVisual();
                using(var dc=visual.RenderOpen())
                {
                    dc.DrawImage(picture,new Rect(0,0,picture.PixelWidth,picture.PixelHeight));
                    dc.DrawImage(drawn,new Rect(at.X,at.Y,drawn.PixelWidth,drawn.PixelHeight));
                }
                var composed=new RenderTargetBitmap(picture.PixelWidth,picture.PixelHeight,96,96,PixelFormats.Pbgra32);composed.Render(visual);
                picture=composed;
            }
            LookSave(picture,Path.Combine(folder,file));
            var rect=LookBoundsOnScreen(card,window);
            return new(file,"settings",window.GetType().Name,theme,"en",picture.PixelWidth,picture.PixelHeight,
                [new("Card",LookRect.Of(rect),LookTexts([card],card,rect.TopLeft))],window.IsActive);
        }
        finally
        {
            DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost)?.Close();
            await Until(()=>DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost) is null,()=>"The settings dialog did not close.");
            await HiddenDesktop.Settle(200);
        }
    }

    /// <summary>A new sketch's editor window, as New sketch opens it beside the main window.</summary>
    private static async Task<LookPicture> EditorPicture(MainWindowViewModel main,string folder,string theme)
    {
        var running=main.NewSketchCommand.ExecuteAsync(null);
        Window? editor=null;
        try
        {
            await Until(()=>(editor=EditorWindows.Current) is SketchEditorWindow {IsLoaded:true,ActualWidth:>0},()=>"The sketch editor did not open.");
            await HiddenDesktop.Settle(800);editor!.UpdateLayout();
            string file=$"editor-{theme}-en.png";
            var picture=LookDraw(editor);LookSave(picture,Path.Combine(folder,file));
            return new(file,"editor",editor.GetType().Name,theme,"en",picture.PixelWidth,picture.PixelHeight,[LookAreaOf("Editor",editor,editor)],editor.IsActive);
        }
        finally
        {
            if(EditorWindows.Current is {} open){open.Close();await Until(()=>EditorWindows.Current is null,()=>"The sketch editor did not close.");}
            await Task.WhenAny(running,Task.Delay(30000));await HiddenDesktop.Settle(200);
        }
    }

    /// <summary>The document's technical drawing window, as the ribbon opens it.</summary>
    private static async Task<LookPicture> DrawingPicture(Window window,MainWindowViewModel main,string folder,string theme)
    {
        main.OpenTechnicalDrawingCommand.Execute(null);
        TechnicalDrawingWindow? drawing=null;
        try
        {
            await Until(()=>(drawing=Application.Current.Windows.OfType<TechnicalDrawingWindow>().FirstOrDefault()) is {IsLoaded:true,ActualWidth:>0},()=>"The drawing window did not open: "+main.StatusText);
            await HiddenDesktop.Settle(1000);drawing!.UpdateLayout();
            string file=$"drawing-{theme}-en.png";
            var picture=LookDraw(drawing);LookSave(picture,Path.Combine(folder,file));
            return new(file,"drawing",drawing.GetType().Name,theme,"en",picture.PixelWidth,picture.PixelHeight,[LookAreaOf("Drawing",drawing,drawing)],drawing.IsActive);
        }
        finally
        {
            if(drawing is not null){var closing=drawing;closing.Close();await Until(()=>!closing.IsLoaded,()=>"The drawing window did not close.");}
            await HiddenDesktop.Settle(200);
        }
    }

    // ---- Drawing and measuring ----

    private static RenderTargetBitmap LookDraw(FrameworkElement element)
    {
        var bitmap=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(element.ActualWidth)),Math.Max(1,(int)Math.Ceiling(element.ActualHeight)),96,96,PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }
    private static void LookSave(BitmapSource bitmap,string path)
    {
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file=File.Create(path);encoder.Save(file);
    }
    private static Visual LookRoot(DependencyObject element)
    {
        DependencyObject current=element;
        while(VisualTreeHelper.GetParent(current) is {} parent)current=parent;
        return (Visual)current;
    }
    private static IEnumerable<DependencyObject> LookAncestors(DependencyObject element)
    {
        for(var current=VisualTreeHelper.GetParent(element);current is not null;current=VisualTreeHelper.GetParent(current))yield return current;
    }
    private static Rect LookBounds(FrameworkElement element,Visual root)=>
        element.TransformToAncestor(root).TransformBounds(new Rect(0,0,element.ActualWidth,element.ActualHeight));
    /// <summary>The box of <paramref name="element"/> in <paramref name="window"/>'s picture, also when it is in a popup of its own.</summary>
    private static Rect LookBoundsOnScreen(FrameworkElement element,Window window)
    {
        var a=element.PointToScreen(new Point(0,0))-window.PointToScreen(new Point(0,0));
        return new Rect(a.X,a.Y,element.ActualWidth,element.ActualHeight);
    }
    private static LookArea LookAreaOf(string name,FrameworkElement element,Visual root)
    {
        var rect=ReferenceEquals(element,root)?new Rect(0,0,element.ActualWidth,element.ActualHeight):LookBounds(element,root);
        return new(name,LookRect.Of(rect),LookTexts([element],root));
    }
    private static List<LookText> LookTexts(IEnumerable<FrameworkElement> parts,Visual root)=>
    [
        ..parts.SelectMany(p=>Tree(p)).OfType<TextBlock>().Distinct()
            .Where(t=>!string.IsNullOrWhiteSpace(t.Text)&&t.IsVisible&&t.ActualWidth>=4&&t.ActualHeight>=4&&t.Opacity>=0.3)
            .Select(t=>(t.Text,Rect:LookBounds(t,root)))
            .OrderByDescending(t=>t.Rect.Width*t.Rect.Height).Take(60)
            .Select(t=>new LookText(t.Text,LookRect.Of(t.Rect)))
    ];
    /// <summary>The texts in <paramref name="part"/>, placed in the picture with <paramref name="origin"/> as the part's top left corner.</summary>
    private static List<LookText> LookTexts(IEnumerable<FrameworkElement> parts,FrameworkElement part,Point origin)=>
    [
        ..parts.SelectMany(p=>Tree(p)).OfType<TextBlock>().Distinct()
            .Where(t=>!string.IsNullOrWhiteSpace(t.Text)&&t.IsVisible&&t.ActualWidth>=4&&t.ActualHeight>=4&&t.Opacity>=0.3)
            .Select(t=>(t.Text,Rect:Rect.Offset(LookBounds(t,part),(Vector)origin)))
            .OrderByDescending(t=>t.Rect.Width*t.Rect.Height).Take(60)
            .Select(t=>new LookText(t.Text,LookRect.Of(t.Rect)))
    ];
}
