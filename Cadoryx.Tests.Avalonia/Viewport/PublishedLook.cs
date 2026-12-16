using System.Text.Json;
using Xunit;

namespace Cadoryx.Tests.Ava.Viewport;

/// <summary>
/// The pictures the published application draws of its windows (the self-check's look steps, <c>look/*.png</c> with <c>look/look.json</c>):
/// the main window with its 3D view, the 3D view's right-click menu, the File menu, a ribbon button's tool tip, the application settings
/// dialog, a sketch editor and the drawing window, in the light and the dark theme, in English and in Chinese, light in Japanese (the
/// satellite assemblies compiled into the executable), and at Windows' scales of 125 % (light, English) and 150 % (dark, Chinese). Read by
/// their pixels: nothing is see-through, the texts of the ribbon, the status bar, the panels, the side buttons, the menus, the tool tip and
/// the windows are drawn, the side buttons show their icons, the 3D view shows the box, the dialog's card covers what is under it, the theme
/// and the language are the ones asked for, no control was laid out with no width or height, no scroll bar lies over a control, and at 125 %
/// and 150 % the main window is the one at 100 % scaled.
/// </summary>
internal static class PublishedLook
{
    public static readonly string[] Steps=["look-main-window","look-view-menu","look-file-menu","look-tool-tip","look-settings-dialog","look-editor-window","look-drawing-window"];
    private static readonly string[] Kinds=["main","menu","filemenu","tooltip","settings","editor","drawing"];
    private static readonly string[] Variants=["light-en","dark-en","light-zh","dark-zh","light-ja","light-en-125","dark-zh-150"];
    /// <summary>The parts whose texts must be there (the panels' texts are checked when they have some).</summary>
    private static readonly string[] Texted=["TitleBar","Ribbon","StatusBar","DocumentTabs","SideStrips","Card","Editor","Drawing","Menu","FileMenu","ToolTip"];

    public sealed record Rect(int X,int Y,int Width,int Height);
    public sealed record Area(string Name,Rect Rect,List<LookText> Texts);
    public sealed record LookText(string Text,Rect Rect);
    public sealed record Icon(string Name,Rect Rect);
    public sealed record Picture(string File,string Kind,string Window,string Theme,string Language,double Scale,string ActualTheme,int Width,int Height,
        List<Area> Areas,List<Icon> Icons,List<string> ZeroSized,List<string> UnderBars,List<string>? Cut,List<string>? Notes)
    {
        /// <summary>"light-en", "dark-zh-150": the file's name without its kind.</summary>
        public string Variant=>File[(Kind.Length+1)..^".png".Length];
    }
    public sealed record Report(List<Picture> Pictures);

    /// <summary>Checks every picture in <paramref name="folder"/> and says what it found in each, one line a picture.</summary>
    public static IReadOnlyList<string> Check(string folder)
    {
        var path=Path.Combine(folder,"look.json");
        Assert.True(File.Exists(path),"The look steps wrote no look.json.");
        var report=JsonSerializer.Deserialize<Report>(File.ReadAllText(path))!;
        Assert.Equal(Kinds.SelectMany(k=>Variants.Select(v=>$"{k}-{v}.png")).Order(),report.Pictures.Select(p=>p.File).Order());
        var lines=new List<string>();var unlike=new List<string>();
        foreach(var picture in report.Pictures)
        {
            lines.Add(CheckPicture(folder,picture,()=>PngPicture.Read(Path.Combine(folder,$"main-{picture.Variant}.png"))));
            if(picture.Scale!=1)
            {
                var plain=report.Pictures.Single(p=>p.Kind==picture.Kind&&p.Theme==picture.Theme&&p.Language==picture.Language&&p.Scale==1);
                lines.Add(CheckScaled(picture,plain));
                lines.Add(CheckShrunk(folder,picture,plain,unlike));
            }
        }
        // All the scaled pictures are compared before one that is not like its 100 % picture fails the check.
        Assert.True(unlike.Count==0,"Scaled pictures made small are not like the ones at 100 %:\n"+string.Join("\n",unlike)+"\nAll: "+string.Join("\n",lines.Where(l=>l.Contains("made small",StringComparison.Ordinal))));
        return lines;
    }

    /// <summary>
    /// A window at 125 % or 150 % is the one at 100 % scaled: the picture is that many times as large, and every part of the window is
    /// where it is at 100 %, that many times further and larger, within 4 pixels.
    /// </summary>
    private static string CheckScaled(Picture scaled,Picture plain)
    {
        double s=scaled.Scale;
        static bool Near(int a,double b)=>Math.Abs(a-b)<=4;
        Assert.True(Near(scaled.Width,plain.Width*s)&&Near(scaled.Height,plain.Height*s),$"{scaled.File}: {scaled.Width}x{scaled.Height}, {plain.File} times {s}: {plain.Width*s:0}x{plain.Height*s:0}");
        var problems=new List<string>();var upward=new List<string>();
        foreach(var area in plain.Areas)
        {
            var at=scaled.Areas.SingleOrDefault(a=>a.Name==area.Name);
            if(at is null){problems.Add($"{area.Name} is not in it");continue;}
            // A menu is a stack of rows, each rounded to whole pixels at its scale: its far edges may move by 1.5 % of its size more
            // (the view menu at 125 %: 12 rows and 4 separators, 515 pixels high where 508 would be 100 % times 1.25).
            bool stack=area.Name is "Menu" or "FileMenu";
            // So does the top of the sketch editor's "Delete selected", by 1.5 % of its distance from the top: it lies below the panel's rows,
            // each rounded at its scale (at 125 % 759 where 754 would be 100 % times 1.25).
            bool row=area.Name=="DeleteSelected";
            bool Far(int a,double b,int size)=>Math.Abs(a-b)<=4+(stack||row?0.015*size:0);
            // The 3D view's menu opens down from the point clicked, or up to it where the screen has no room below: the screen does not grow
            // with the window's scale (at 150 % the menu ends at the point, 670 where it starts at 668 at 100 % times 1.5).
            bool up=area.Name=="Menu"&&Near(at.Rect.Y+at.Rect.Height,area.Rect.Y*s)&&!Near(at.Rect.Y,area.Rect.Y*s);
            bool placed=Near(at.Rect.X,area.Rect.X*s)&&Far(at.Rect.X+at.Rect.Width,(area.Rect.X+area.Rect.Width)*s,at.Rect.Width)&&(up
                ?Math.Abs(at.Rect.Height-area.Rect.Height*s)<=4+0.015*at.Rect.Height
                :(row?Far(at.Rect.Y,area.Rect.Y*s,at.Rect.Y):Near(at.Rect.Y,area.Rect.Y*s))
                    &&Far(at.Rect.Y+at.Rect.Height,(area.Rect.Y+area.Rect.Height)*s,row?at.Rect.Y+at.Rect.Height:at.Rect.Height));
            if(!placed)problems.Add($"{area.Name} at {at.Rect}, at 100 % times {s}: ({area.Rect.X*s:0},{area.Rect.Y*s:0}) {area.Rect.Width*s:0}x{area.Rect.Height*s:0}");
            else if(up)upward.Add(area.Name);
        }
        Assert.True(problems.Count==0,$"{scaled.File} is not {plain.File} scaled: {string.Join("; ",problems)}");
        return $"{scaled.File}: {plain.File} times {s}, its {plain.Areas.Count} parts in place within 4 pixels"+(upward.Count>0?$" ({string.Join(", ",upward)} opened upward)":"");
    }

    /// <summary>The parts that are windows of their own, placed where the screen has room for them.</summary>
    private static readonly string[] Popups=["Menu","FileMenu","ToolTip"];
    /// <summary>
    /// A picture at 125 % or 150 %, made small again, looks like the one at 100 %: in blocks of 12 pixels of the 100 % picture, the mean
    /// brightness differs by more than 24 in at most 2 % of the blocks. The window is compared without the 3D view where only the view is
    /// (its lines are drawn anew at each size) and without the popups and their shadows where either picture has them (the view's menu may
    /// open the other way at another scale); each popup is compared by itself, from its corner. The parts' places alone did not show it when
    /// a window's picture had the dialog's content scaled twice (2026-12-08, the settings at 125 %: the texts still fell on ink). A picture
    /// not like its 100 % one is added to <paramref name="unlike"/>.
    /// </summary>
    private static string CheckShrunk(string folder,Picture scaled,Picture plain,List<string> unlike)
    {
        var big=PngPicture.Read(Path.Combine(folder,scaled.File));var small=PngPicture.Read(Path.Combine(folder,plain.File));
        double s=scaled.Scale;const int block=12;const double most=24;const int shadow=24;
        var view=plain.Areas.SingleOrDefault(a=>a.Name=="Viewport")?.Rect;
        var card=plain.Areas.SingleOrDefault(a=>a.Name=="Card")?.Rect;
        var popups=plain.Areas.Where(a=>Popups.Contains(a.Name)).Select(a=>a.Rect)
            .Concat(scaled.Areas.Where(a=>Popups.Contains(a.Name)).Select(a=>new Rect((int)(a.Rect.X/s),(int)(a.Rect.Y/s),(int)Math.Ceiling(a.Rect.Width/s),(int)Math.Ceiling(a.Rect.Height/s))))
            .Select(r=>new Rect(r.X-shadow,r.Y-shadow,r.Width+2*shadow,r.Height+2*shadow)).ToList();
        static bool Inside(Rect r,int x,int y)=>x>=r.X&&y>=r.Y&&x<r.X+r.Width&&y<r.Y+r.Height;
        static double Mean(PngPicture png,double x0,double y0,double x1,double y1)
        {
            double sum=0;int count=0;
            for(int y=Math.Max(0,(int)y0);y<Math.Min(png.Height,(int)Math.Ceiling(y1));y++)
                for(int x=Math.Max(0,(int)x0);x<Math.Min(png.Width,(int)Math.Ceiling(x1));x++){sum+=Luminance(png[x,y]);count++;}
            return count==0?0:sum/count;
        }
        int compared=0,differing=0;double worst=0;string worstAt="";
        // The blocks of the part at (x0,y0) of the 100 % picture, that part being at (bx0,by0) of the scaled one.
        void Compare(string part,int x0,int y0,int width,int height,double bx0,double by0,Func<int,int,bool> skip)
        {
            for(int y=0;y+block<=height;y+=block)
                for(int x=0;x+block<=width;x+=block)
                {
                    int px=x0+x,py=y0+y;
                    if(px<0||py<0||px+block>small.Width||py+block>small.Height||skip(px+block/2,py+block/2))continue;
                    double a=Mean(small,px,py,px+block,py+block),b=Mean(big,bx0+x*s,by0+y*s,bx0+(x+block)*s,by0+(y+block)*s);
                    compared++;
                    double d=Math.Abs(a-b);
                    if(d>most)differing++;
                    if(d>worst){worst=d;worstAt=$"{part} ({px},{py})";}
                }
        }
        Compare("window",0,0,small.Width,small.Height,0,0,(x,y)=>view is {} v&&Inside(v,x,y)&&!(card is {} c&&Inside(c,x,y))||popups.Any(p=>Inside(p,x,y)));
        foreach(var area in plain.Areas.Where(a=>Popups.Contains(a.Name)))
            if(scaled.Areas.SingleOrDefault(a=>a.Name==area.Name) is {} at)
                Compare(area.Name,area.Rect.X,area.Rect.Y,area.Rect.Width,area.Rect.Height,at.Rect.X,at.Rect.Y,(_,_)=>false);
        double share=compared==0?1:(double)differing/compared;
        string line=$"{scaled.File}: made small, {differing} of {compared} blocks differ from {plain.File} by more than {most} ({share:P1}), the most {worst:0} at {worstAt}";
        if(compared==0||share>0.02)unlike.Add(line);
        return line;
    }

    /// <param name="mainWindow">The main window's picture in the same theme, language and scale, without the dialog.</param>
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
        Assert.True(picture.UnderBars.Count==0,$"{name}: under a scroll bar: {string.Join("; ",picture.UnderBars)}");
        Assert.NotEmpty(picture.Areas);
        foreach(var area in picture.Areas)Assert.True(area.Rect.Width>0&&area.Rect.Height>0,$"{name}: {area.Name} has no size.");
        // The sketch editor's panel shows its "Delete selected" whole and as wide as the panel, as the WPF editor does (2026-12-08: the button
        // kept to the left as Fluent's do, and Fluent's 32-high inputs put it half below the panel's scroll area).
        if(picture.Kind=="editor")
        {
            var panel=picture.Areas.Single(a=>a.Name=="ConstraintPanel").Rect;var delete=picture.Areas.Single(a=>a.Name=="DeleteSelected").Rect;
            Assert.True(delete.Y>=panel.Y&&delete.Y+delete.Height<=panel.Y+panel.Height,$"{name}: Delete selected at {delete}, the panel's part in view {panel}.");
            Assert.True(delete.Width>=panel.Width*0.9,$"{name}: Delete selected is {delete.Width} wide in a panel {panel.Width} wide.");
        }
        // A filled button's shadow below and above it as WPF draws its raised button's (Parity.ParityRenderingTests.WpfShadow, measured on
        // white, here on the light theme's ground), within 12; a disabled one's fill WPF's (#ADB4DA on its #F1F1F1) and no darker edge
        // round it (2026-12-08: there was no shadow at all, Fluent's button clipping it; Skia on the GPU draws it half a pixel smaller than
        // the tests' Skia on the CPU; a disabled button's edge was darker than its fill. Its edge pixel is lighter now, where WPF's is
        // even: docs/AVALONIA_PORT.md).
        if(picture.Kind=="drawing"&&picture.Scale==1&&picture.Theme=="light")
        {
            var b=picture.Areas.Single(a=>a.Name=="FilledButton").Rect;
            int x=b.X+b.Width/2,ground=(int)(png[x,b.Y+b.Height+7]&0xFF);
            int Dark(int y)=>ground-(int)(png[x,y]&0xFF);
            int[] below=[..Enumerable.Range(b.Y+b.Height,4).Select(Dark)],above=[..Enumerable.Range(b.Y-4,4).Reverse().Select(Dark)];
            var (_,wpfBelow,wpfAbove,_)=Parity.ParityRenderingTests.WpfShadow[0];
            string Of(IEnumerable<double> values)=>string.Join(' ',values.Select(v=>Math.Round(v)));
            bool LikeWpf(int[] wpf,int[] here)=>wpf.Zip(here).All(p=>Math.Abs(p.First*ground/255.0-p.Second)<=12);
            Assert.True(LikeWpf(wpfBelow,below)&&LikeWpf(wpfAbove,above),
                $"{name}: the filled button at {b} has a shadow {Of(below.Select(v=>(double)v))} below and {Of(above.Select(v=>(double)v))} above darker than the ground; "+
                $"WPF's {Of(wpfBelow.Select(v=>v*ground/255.0))} and {Of(wpfAbove.Select(v=>v*ground/255.0))}.");
            if(picture.Areas.SingleOrDefault(a=>a.Name=="DisabledFilledButton") is {} off)
            {
                int ox=off.Rect.X+off.Rect.Width/2;
                uint top=png[ox,off.Rect.Y],fill=png[ox,off.Rect.Y+3],bottom=png[ox,off.Rect.Y+off.Rect.Height-1];
                static bool NotDarker(uint edge,uint fill)=>new[]{16,8,0}.All(shift=>(int)(edge>>shift&0xFF)>=(int)(fill>>shift&0xFF)-4);
                Assert.True(Near(fill,0xADB4DA,6)&&NotDarker(top,fill)&&NotDarker(bottom,fill),
                    $"{name}: the disabled button's edge #{top&0xFFFFFF:X6} and #{bottom&0xFFFFFF:X6}, its fill #{fill&0xFFFFFF:X6}; WPF's fill #ADB4DA.");
            }
        }

        // The texts are drawn: each stands out from the colour around it.
        int texts=0,inked=0;var backgrounds=new List<double>();string view="";
        foreach(var area in picture.Areas)
        {
            // The 3D view shows the box: much of it stands out from the view's background, in shades.
            if(area.Name=="Viewport")
            {
                int least=Math.Max(200,area.Rect.Width*area.Rect.Height/200);
                Assert.True(Inked(png,area.Rect,least,out var ground),$"{name}: the 3D view at {area.Rect} shows nothing on its background #{ground&0xFFFFFF:X6}.");
                int shades=Colours(png,area.Rect);
                Assert.True(shades>16,$"{name}: the 3D view at {area.Rect} has {shades} colours.");
                view=$", 3D view {area.Rect.Width}x{area.Rect.Height} on #{ground&0xFFFFFF:X6} in {shades} colours";
                continue;
            }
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
        var notes=picture.Notes is {Count:>0} said?$"; {string.Join("; ",said)}":"";
        return $"{name}: {png.Width}x{png.Height}, opaque, {picture.Areas.Count} parts, {inked} of {texts} texts drawn, {picture.Icons.Count} icons drawn{view}, "+
            $"text background median luminance {median:0}, {chinese} of {all.Length} texts Chinese, {kana} with kana{card}{notes}{cut}";
    }
    /// <summary>How many colours <paramref name="rect"/> has.</summary>
    private static int Colours(PngPicture png,Rect rect)
    {
        var seen=new HashSet<uint>();
        for(int y=Math.Max(0,rect.Y);y<Math.Min(png.Height,rect.Y+rect.Height);y++)
            for(int x=Math.Max(0,rect.X);x<Math.Min(png.Width,rect.X+rect.Width);x++)seen.Add(png[x,y]|0xFF000000);
        return seen.Count;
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
