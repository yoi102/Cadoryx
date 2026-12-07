using System.Diagnostics;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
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
    /// The look of the published application (2026-12-08): the main window, the application settings dialog, an editor window (a new
    /// sketch) and the drawing window, each drawn to a picture (<c>look/*.png</c>, <see cref="RenderTargetBitmap"/> at 96 dpi, so a pixel is
    /// a device-independent unit) in the light and the dark theme, in English and in Chinese. Beside the pictures, <c>look/look.json</c> says
    /// where the parts of each window are in its picture (the ribbon, the status bar, the panels, the side buttons' icons, the dialog's
    /// card), where their texts are drawn, and which controls were laid out with no width or no height; the tests read the pictures there.
    /// The native 3D view is not in the pictures (it is a window of its own): its place shows the background of the view's host.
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

/// <summary>The application's main window with a box selected in a new document, drawn in each theme and language.</summary>
internal sealed class LookSession : IAsyncDisposable
{
    private readonly ServiceProvider services;
    private readonly MainWindow window;
    private readonly MainWindowViewModel main;
    private readonly string folder;
    private readonly Window? previousMain;
    private readonly bool initialDark;
    private readonly int initialCulture;
    public LookReport Report {get;}=new();
    private LookSession(ServiceProvider services,MainWindow window,MainWindowViewModel main,string folder,Window? previousMain)
    {
        this.services=services;this.window=window;this.main=main;this.folder=folder;this.previousMain=previousMain;
        initialDark=main.IsDarkTheme;initialCulture=main.CurrentCultureLCID;
    }
    private static readonly (string Theme,string Language,bool Dark,string Lcid)[] Variants=
        [("light","en",false,"1033"),("dark","en",true,"1033"),("light","zh",false,"2052"),("dark","zh",true,"2052"),("light","ja",false,"1041")];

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
            var item=document.Scene.Items[0];
            document.Selection.Replace([new SelectionTarget(item.Path,item.BodyId,document.Session.Snapshot.Bodies[item.BodyId].Geometry.Revision)]);
            await Task.Delay(300);
            return new LookSession(services,window,main,folder,previousMain);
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
    /// <summary>Puts the application into the theme and the language of <paramref name="variant"/>, as the title bar's buttons do.</summary>
    private async Task ApplyAsync((string Theme,string Language,bool Dark,string Lcid) variant)
    {
        if(main.IsDarkTheme!=variant.Dark)main.IsDarkTheme=variant.Dark;
        if(main.CurrentCultureLCID.ToString(System.Globalization.CultureInfo.InvariantCulture)!=variant.Lcid)main.ChangeCultureCommand.Execute(variant.Lcid);
        await Task.Delay(400);
        var actual=Avalonia.Application.Current?.ActualThemeVariant;
        if(actual!=(variant.Dark?Avalonia.Styling.ThemeVariant.Dark:Avalonia.Styling.ThemeVariant.Light))
            throw new InvalidOperationException($"The application is in the {actual} theme, not the {variant.Theme} one.");
    }
    /// <summary>Each variant in turn: <paramref name="draw"/> draws one picture and says what is in it.</summary>
    private async Task<string> EachAsync(string kind,Func<(string Theme,string Language,bool Dark,string Lcid),string,Task<LookPicture>> draw)
    {
        var made=new List<string>();
        foreach(var variant in Variants)
        {
            await ApplyAsync(variant);
            var file=$"{kind}-{variant.Theme}-{variant.Language}.png";
            var picture=await draw(variant,file);
            picture.File=file;picture.Kind=kind;picture.Theme=variant.Theme;picture.Language=variant.Language;
            picture.ActualTheme=Avalonia.Application.Current?.ActualThemeVariant?.ToString()??"";
            Report.Pictures.Add(picture);
            if(picture.ZeroSized.Count>0)throw new InvalidOperationException($"{file}: laid out with no size: "+string.Join("; ",picture.ZeroSized));
            if(picture.Areas.Count==0||picture.Areas.Any(a=>a.Rect.Width<=0||a.Rect.Height<=0))
                throw new InvalidOperationException($"{file}: a part has no size: "+string.Join(", ",picture.Areas.Where(a=>a.Rect.Width<=0||a.Rect.Height<=0).Select(a=>a.Name)));
            CheckFonts(file,variant.Language,picture);
            made.Add($"{file} {picture.Width}x{picture.Height} ({picture.Areas.Count} parts, {picture.Areas.Sum(a=>a.Texts.Count)} texts, {picture.Icons.Count} icons"+
                (picture.Fonts.Count>0?$", CJK in {string.Join("/",picture.Fonts)}":"")+")");
        }
        return string.Join("; ",made);
    }
    /// <summary>Draws <paramref name="target"/> as it is now to <paramref name="file"/>, with the fonts of its Chinese and Japanese characters.</summary>
    private LookPicture Draw(Window target,string file)
    {
        var size=target.ClientSize;
        var pixels=new PixelSize(Math.Max(1,(int)Math.Ceiling(size.Width)),Math.Max(1,(int)Math.Ceiling(size.Height)));
        using(var bitmap=new RenderTargetBitmap(pixels,new Vector(96,96)))
        {
            bitmap.Render(target);
            bitmap.Save(Path.Combine(folder,file),PngBitmapEncoderOptions.Default);
        }
        var (fonts,texts)=FontsOf(target);
        return new LookPicture{Window=target.GetType().Name,Width=pixels.Width,Height=pixels.Height,Fonts=fonts,FontTexts=texts};
    }
    private static bool IsCjk(char c)=>c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿';
    /// <summary>
    /// The font families the shown texts' Chinese and Japanese characters were laid out in, and a few texts of each. A weight of a family
    /// ("Yu Gothic UI Semibold") counts as its family.
    /// </summary>
    private static (List<string> Fonts,List<string> Texts) FontsOf(Visual root)
    {
        var texts=new SortedDictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(var text in root.GetSelfAndVisualDescendants().OfType<TextBlock>())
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

    /// <summary>The main window: its command bar, ribbon, document tabs, status bar, open panels and the side strips' buttons.</summary>
    public Task<string> MainWindowAsync()=>EachAsync("main",(_,file)=>
    {
        var picture=Draw(window,file);
        void Add(string name,Control? control)
        {
            if(control is null||!control.IsEffectivelyVisible)throw new InvalidOperationException($"The main window's {name} is not shown.");
            picture.Areas.Add(Area(name,control,window));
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
            picture.Icons.Add(new LookIcon{Name=AutomationProperties.GetAutomationId(button)!,Rect=LookRect.Of(icon is null?default:VisibleRect(icon,window)??default)});
        }
        picture.Areas.Add(new LookArea{Name="SideStrips",Rect=LookRect.Of(strips),Texts=Texts(buttons,window)});
        picture.ZeroSized.AddRange(ZeroSized(window));picture.Cut.AddRange(Cut(window,window));
        return Task.FromResult(picture);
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
            var picture=Draw(window,file);
            picture.Areas.Add(new LookArea{Name="Card",Rect=LookRect.Of(Bounds(card!,window)),Texts=Texts([card!],window)});
            picture.ZeroSized.AddRange(ZeroSized(card!));picture.Cut.AddRange(Cut(card!,window));
            return picture;
        }
        finally{host.Close(bool.FalseString);await Until(()=>!host.IsOpen,()=>"The settings dialog did not close.");}
    });
    /// <summary>The card of the dialog host's open dialog: the dimmed layer's only child.</summary>
    private static Border? Card(DialogHost host)=>host.Children.OfType<Border>().FirstOrDefault(b=>b.IsVisible&&b.Child is Border)?.Child as Border;

    /// <summary>A new sketch's editor window, as New sketch opens it beside the main window.</summary>
    public Task<string> EditorWindowAsync()=>EachAsync("editor",async (_,file)=>
    {
        var running=main.NewSketchCommand.ExecuteAsync(null);
        Window? editor=null;
        try
        {
            await Until(()=>(editor=EditorWindows.Current) is SketchEditorWindow {IsVisible:true,Bounds.Width:>0},()=>"The sketch editor did not open.");
            await Task.Delay(600);
            var picture=Draw(editor!,file);
            picture.Areas.Add(Area("Editor",editor!,editor!));
            picture.ZeroSized.AddRange(ZeroSized(editor!));picture.Cut.AddRange(Cut(editor!,editor!));
            return picture;
        }
        finally
        {
            if(EditorWindows.Current is {} open){open.Close();await Until(()=>EditorWindows.Current is null,()=>"The sketch editor did not close.");}
            await Task.WhenAny(running,Task.Delay(30000));
        }
    });

    /// <summary>The document's technical drawing window, as the ribbon opens it.</summary>
    public Task<string> DrawingWindowAsync()=>EachAsync("drawing",async (_,file)=>
    {
        main.OpenTechnicalDrawingCommand.Execute(null);
        TechnicalDrawingWindow? drawing=null;
        try
        {
            await Until(()=>(drawing=window.OwnedWindows.OfType<TechnicalDrawingWindow>().FirstOrDefault()) is {IsVisible:true,Bounds.Width:>0},
                ()=>"The drawing window did not open: "+main.StatusText);
            await Task.Delay(800);
            var picture=Draw(drawing!,file);
            picture.Areas.Add(Area("Drawing",drawing!,drawing!));
            picture.ZeroSized.AddRange(ZeroSized(drawing!));picture.Cut.AddRange(Cut(drawing!,drawing!));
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

    private static LookArea Area(string name,Control control,Visual root)=>new(){Name=name,Rect=LookRect.Of(Bounds(control,root)),Texts=Texts([control],root)};
    /// <summary>The box <paramref name="control"/> takes in <paramref name="root"/>'s picture.</summary>
    private static Rect Bounds(Visual control,Visual root)=>
        control.TransformToVisual(root) is {} m?new Rect(control.Bounds.Size).TransformToAABB(m):default;
    /// <summary>The part of <paramref name="control"/> its clipping ancestors and the picture leave in sight, or null when hardly anything is.</summary>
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
    /// <summary>The texts drawn in <paramref name="parts"/>: visible, not faded out, with something in sight; the largest first.</summary>
    private static List<LookText> Texts(IEnumerable<Control> parts,Visual root)=>
    [
        ..parts.SelectMany(p=>p.GetSelfAndVisualDescendants()).OfType<TextBlock>().Distinct()
            .Where(t=>!string.IsNullOrWhiteSpace(t.Text)&&t.IsEffectivelyVisible&&Opacity(t,root)>=0.3)
            .Select(t=>(Text:t.Text!,Rect:VisibleRect(t,root))).Where(t=>t.Rect is not null)
            .OrderByDescending(t=>t.Rect!.Value.Width*t.Rect.Value.Height).Take(60)
            .Select(t=>new LookText{Text=t.Text,Rect=LookRect.Of(t.Rect!.Value)})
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

internal sealed class LookReport {public List<LookPicture> Pictures {get;set;}=[];}
internal sealed class LookPicture
{
    public string File {get;set;}="";
    /// <summary>main, settings, editor or drawing.</summary>
    public string Kind {get;set;}="";
    public string Window {get;set;}="";
    public string Theme {get;set;}="";
    public string Language {get;set;}="";
    public string ActualTheme {get;set;}="";
    public int Width {get;set;}
    public int Height {get;set;}
    public List<LookArea> Areas {get;set;}=[];
    public List<LookIcon> Icons {get;set;}=[];
    public List<string> ZeroSized {get;set;}=[];
    /// <summary>Texts shown only in part (told, not refused).</summary>
    public List<string> Cut {get;set;}=[];
    /// <summary>The fonts the window's Chinese and Japanese characters were laid out in (their glyph runs' font families).</summary>
    public List<string> Fonts {get;set;}=[];
    /// <summary>For each of <see cref="Fonts"/>, a few of the texts laid out in it ("font: text").</summary>
    public List<string> FontTexts {get;set;}=[];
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
