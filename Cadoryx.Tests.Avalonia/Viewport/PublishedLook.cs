using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// The pictures the published application draws of its windows (the self-check's look steps, <c>look/*.png</c> with <c>look/look.json</c>):
/// the main window, the application settings dialog, a sketch editor and the drawing window, in the light and the dark theme, in English
/// and in Chinese, and light in Japanese (the satellite assemblies compiled into the executable). Read by their pixels: nothing is see-through, the texts of the ribbon, the status bar, the panels, the side buttons and
/// the windows are drawn, the side buttons show their icons, the dialog's card covers what is under it, the theme and the language are
/// the ones asked for, and no control was laid out with no width or height.
/// </summary>
internal static class PublishedLook
{
    public static readonly string[] Steps=["look-main-window","look-settings-dialog","look-editor-window","look-drawing-window"];
    private static readonly string[] Kinds=["main","settings","editor","drawing"];
    private static readonly string[] Variants=["light-en","dark-en","light-zh","dark-zh","light-ja"];
    /// <summary>The parts whose texts must be there (the panels' texts are checked when they have some).</summary>
    private static readonly string[] Texted=["TitleBar","Ribbon","StatusBar","DocumentTabs","SideStrips","Card","Editor","Drawing"];

    public sealed record Rect(int X,int Y,int Width,int Height);
    public sealed record Area(string Name,Rect Rect,List<LookText> Texts);
    public sealed record LookText(string Text,Rect Rect);
    public sealed record Icon(string Name,Rect Rect);
    public sealed record Picture(string File,string Kind,string Window,string Theme,string Language,string ActualTheme,int Width,int Height,
        List<Area> Areas,List<Icon> Icons,List<string> ZeroSized,List<string>? Cut);
    public sealed record Report(List<Picture> Pictures);

    /// <summary>Checks every picture in <paramref name="folder"/> and says what it found in each, one line a picture.</summary>
    public static IReadOnlyList<string> Check(string folder)
    {
        var path=Path.Combine(folder,"look.json");
        Assert.True(File.Exists(path),"The look steps wrote no look.json.");
        var report=JsonSerializer.Deserialize<Report>(File.ReadAllText(path))!;
        Assert.Equal(Kinds.SelectMany(k=>Variants.Select(v=>$"{k}-{v}.png")).Order(),report.Pictures.Select(p=>p.File).Order());
        var lines=new List<string>();
        foreach(var picture in report.Pictures)lines.Add(CheckPicture(folder,picture,()=>PngPicture.Read(Path.Combine(folder,$"main-{picture.Theme}-{picture.Language}.png"))));
        return lines;
    }

    /// <param name="mainWindow">The main window's picture in the same theme and language, without the dialog.</param>
    private static string CheckPicture(string folder,Picture picture,Func<PngPicture> mainWindow)
    {
        string name=picture.File;
        var png=PngPicture.Read(Path.Combine(folder,name));
        Assert.Equal((picture.Width,picture.Height),(png.Width,png.Height));
        Assert.True(png.Width>=300&&png.Height>=200,$"{name}: {png.Width}x{png.Height}");
        Assert.Equal(picture.Theme=="dark"?"Dark":"Light",picture.ActualTheme);
        // Nothing is see-through: every pixel is opaque.
        int clear=png.Pixels.Count(p=>p>>24!=0xFF);
        Assert.True(clear==0,$"{name}: {clear} pixels are not opaque.");
        Assert.True(picture.ZeroSized.Count==0,$"{name}: laid out with no size: {string.Join("; ",picture.ZeroSized)}");
        Assert.NotEmpty(picture.Areas);
        foreach(var area in picture.Areas)Assert.True(area.Rect.Width>0&&area.Rect.Height>0,$"{name}: {area.Name} has no size.");

        // The texts are drawn: each stands out from the colour around it.
        int texts=0,inked=0;var backgrounds=new List<double>();
        foreach(var area in picture.Areas)
        {
            if(Texted.Contains(area.Name))Assert.True(area.Texts.Count>0,$"{name}: {area.Name} has no texts.");
            if(area.Texts.Count==0)continue;
            var drawn=area.Texts.Where(t=>Inked(png,t.Rect,4,out _)).ToArray();
            Assert.True(drawn.Length>0&&drawn.Length>=area.Texts.Count*0.6,
                $"{name}: {area.Name}: {drawn.Length} of {area.Texts.Count} texts drawn; not drawn: {string.Join(" | ",area.Texts.Except(drawn).Take(12).Select(t=>$"\"{t.Text}\" at {t.Rect}"))}");
            texts+=area.Texts.Count;inked+=drawn.Length;
            if(area.Name!="DocumentTabs")foreach(var text in area.Texts){Inked(png,text.Rect,4,out var ground);backgrounds.Add(Luminance(ground));}
        }
        // The side buttons show their icons.
        if(picture.Kind=="main")Assert.NotEmpty(picture.Icons);
        foreach(var icon in picture.Icons)
        {
            Assert.True(icon.Rect.Width>0&&icon.Rect.Height>0,$"{name}: the icon of {icon.Name} is not in sight.");
            Assert.True(Inked(png,icon.Rect,6,out _),$"{name}: the icon of {icon.Name} is not drawn at {icon.Rect}.");
        }
        // A dialog's card covers what is under it: one colour of its own fills much of it, and the main window, dimmed as the dialog host
        // dims it (black at half opacity), does not show through it. Where the dimmed window differs from the card's colour, the card's
        // pixels are compared with it: a card that lets the window through matches it there. How much of the band around the card has
        // the card's colour is told too (a card the colour of the dimmed window has no edge on it).
        string card="";
        if(picture.Areas.SingleOrDefault(a=>a.Name=="Card") is {} dialog)
        {
            var colour=Dominant(png,dialog.Rect,out double share);
            Assert.True(share>=0.3,$"{name}: the card's own colour covers {share:P0} of it.");
            var under=mainWindow();
            Assert.Equal((png.Width,png.Height),(under.Width,under.Height));
            static uint Dimmed(uint p)=>0xFF000000|(uint)((p>>16&0xFF)*127/255)<<16|(uint)((p>>8&0xFF)*127/255)<<8|(p&0xFF)*127/255;
            int compared=0,through=0;
            for(int y=dialog.Rect.Y+8;y<dialog.Rect.Y+dialog.Rect.Height-8;y++)
                for(int x=dialog.Rect.X+8;x<dialog.Rect.X+dialog.Rect.Width-8;x++)
                {
                    var dimmed=Dimmed(under[x,y]);
                    if(Near(dimmed,colour,12))continue;
                    compared++;if(Near(png[x,y],dimmed,3))through++;
                }
            Assert.True(compared>=500,$"{name}: only {compared} pixels of the window under the card differ from the card's colour #{colour&0xFFFFFF:X6}.");
            Assert.True(through<=compared*0.05,$"{name}: {through} of {compared} pixels of the card are the dimmed window under it: the card does not cover the window.");
            var (around,band)=(0,0);
            for(int y=dialog.Rect.Y-12;y<dialog.Rect.Y+dialog.Rect.Height+12;y++)
                for(int x=dialog.Rect.X-12;x<dialog.Rect.X+dialog.Rect.Width+12;x++)
                {
                    if(x<0||y<0||x>=png.Width||y>=png.Height)continue;
                    if(x>=dialog.Rect.X&&x<dialog.Rect.X+dialog.Rect.Width&&y>=dialog.Rect.Y&&y<dialog.Rect.Y+dialog.Rect.Height)continue;
                    band++;if(Near(png[x,y],colour,4))around++;
                }
            card=$", card #{colour&0xFFFFFF:X6} fills {share:P0} of it, {through} of {compared} compared pixels show the window under it, its colour is {(double)around/Math.Max(1,band):P0} of the band around it";
            backgrounds.Add(Luminance(colour));
        }
        // The theme asked for: the texts stand on light colours in the light theme and on dark ones in the dark theme.
        backgrounds.Sort();
        double median=backgrounds[backgrounds.Count/2];
        Assert.True(picture.Theme=="dark"?median<128:median>128,$"{name}: the texts stand on colours of median luminance {median:0} in the {picture.Theme} theme.");
        // The language asked for: Chinese texts in Chinese, Japanese ones (kana) in Japanese, hardly any of either in English.
        var all=picture.Areas.SelectMany(a=>a.Texts).ToArray();
        int chinese=all.Count(t=>t.Text.Any(c=>c is >= '一' and <= '鿿'));
        int kana=all.Count(t=>t.Text.Any(c=>c is >= '぀' and <= 'ヿ'));
        if(picture.Language=="zh")
        {
            Assert.True(chinese>=all.Length*0.25,$"{name}: {chinese} of {all.Length} texts are Chinese.");
            Assert.True(kana<=all.Length*0.05,$"{name}: {kana} of {all.Length} texts have kana.");
        }
        else if(picture.Language=="ja")Assert.True(kana>=all.Length*0.2,$"{name}: {kana} of {all.Length} texts have kana.");
        else Assert.True(chinese+kana<=all.Length*0.05,$"{name}: {chinese+kana} of {all.Length} texts are Chinese or Japanese: {string.Join(" | ",all.Where(t=>t.Text.Any(c=>c is >= '一' and <= '鿿' or >= '぀' and <= 'ヿ')).Take(8).Select(t=>t.Text))}");
        // Texts shown only in part are told, not refused (the windows' layout is not this test's).
        var cut=picture.Cut is {Count:>0} parts?$"; cut texts: {string.Join(" | ",parts)}":"";
        return $"{name}: {png.Width}x{png.Height}, opaque, {picture.Areas.Count} parts, {inked} of {texts} texts drawn, {picture.Icons.Count} icons drawn, "+
            $"text background median luminance {median:0}, {chinese} of {all.Length} texts Chinese, {kana} with kana{card}{cut}";
    }

    private static double Luminance(uint argb)=>0.2126*(argb>>16&0xFF)+0.7152*(argb>>8&0xFF)+0.0722*(argb&0xFF);
    private static bool Near(uint a,uint b,int tolerance)=>
        Math.Abs((int)(a>>16&0xFF)-(int)(b>>16&0xFF))<=tolerance&&Math.Abs((int)(a>>8&0xFF)-(int)(b>>8&0xFF))<=tolerance&&Math.Abs((int)(a&0xFF)-(int)(b&0xFF))<=tolerance;
    /// <summary>The most frequent colour in <paramref name="rect"/> and the share of it it covers.</summary>
    private static uint Dominant(PngPicture png,Rect rect,out double share)
    {
        var counts=new Dictionary<uint,int>();int total=0;
        for(int y=Math.Max(0,rect.Y);y<Math.Min(png.Height,rect.Y+rect.Height);y++)
            for(int x=Math.Max(0,rect.X);x<Math.Min(png.Width,rect.X+rect.Width);x++)
            {
                var p=png[x,y]|0xFF000000;counts[p]=counts.GetValueOrDefault(p)+1;total++;
            }
        if(total==0){share=0;return 0;}
        var best=counts.MaxBy(c=>c.Value);share=(double)best.Value/total;return best.Key;
    }
    /// <summary>
    /// Whether something is drawn in <paramref name="rect"/>: at least <paramref name="least"/> pixels differ in luminance by 40 or more
    /// from the colour that fills most of it (<paramref name="ground"/>).
    /// </summary>
    private static bool Inked(PngPicture png,Rect rect,int least,out uint ground)
    {
        ground=Dominant(png,rect,out _);double background=Luminance(ground);int ink=0;
        for(int y=Math.Max(0,rect.Y);y<Math.Min(png.Height,rect.Y+rect.Height);y++)
            for(int x=Math.Max(0,rect.X);x<Math.Min(png.Width,rect.X+rect.Width);x++)
                if(Math.Abs(Luminance(png[x,y])-background)>=40&&++ink>=least)return true;
        return false;
    }
}
