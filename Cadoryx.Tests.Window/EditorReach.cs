using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MahApps.Metro.Controls;

namespace Cadoryx.Tests;

/// <summary>
/// What a window holds and the user cannot get at (2026-12-16; Avalonia: Cadoryx.Tests.Avalonia/EditorsB/EditorReach.cs): inputs, buttons,
/// lists and texts that end outside the window, or in a place too small for them, where nothing scrolls them into sight; those that were
/// given no room; those that stand on each other; and a 3D view too small to click a face in.
/// </summary>
internal static class EditorReach
{
    /// <summary>Layout rounds to whole pixels.</summary>
    private const double Tolerance=1.5;
    /// <summary>The least room in which rows can be read and one of them chosen: a header and a row, as wide as a name.</summary>
    private static readonly Size Rows=new(100,56);
    /// <summary>The least 3D view of an editor in which its faces and edges are clicked.</summary>
    private static readonly Size View=new(200,120);

    private static bool Holds(DependencyObject v)=>v is Button or ToggleButton or TextBoxBase or PasswordBox or ComboBox or NumericUpDown or ListBox or DataGrid or TreeView or Slider or TabItem;
    /// <summary>What has rows scrolls them itself: it is in reach when some of its rows are.</summary>
    private static bool HasRows(DependencyObject v)=>v is ListBox or DataGrid or TreeView or TextBoxBase {AcceptsReturn:true};

    private static IEnumerable<DependencyObject> Within(DependencyObject root)
    {
        yield return root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var x in Within(VisualTreeHelper.GetChild(root,i)))yield return x;
    }
    private static IEnumerable<DependencyObject> Above(DependencyObject v)
    {
        for(var a=VisualTreeHelper.GetParent(v);a is not null;a=VisualTreeHelper.GetParent(a))yield return a;
    }
    private static string Name(DependencyObject v)
    {
        string text=(v switch
        {
            TextBlock t=>t.Text,
            HeaderedContentControl {Header:string h}=>h,
            ContentControl {Content:string s}=>s,
            _=>Within(v).OfType<TextBlock>().Select(t=>t.Text).FirstOrDefault(t=>!string.IsNullOrWhiteSpace(t))
        }??"").ReplaceLineEndings(" ");
        if(text.Length>32)text=text[..32]+"…";
        return v.GetType().Name+((v as FrameworkElement)?.Name is {Length:>0} name?" "+name:"")+(text.Length>0?$" '{text}'":"");
    }
    private static Rect In(UIElement v,Visual root)=>v.TransformToAncestor(root).TransformBounds(new Rect(v.RenderSize));

    /// <summary>Everything out of reach in <paramref name="window"/> as it is laid out now; empty when all is well.</summary>
    public static List<string> Problems(Window window)
    {
        var problems=new List<string>();var root=(UIElement)window.Content;
        // The window's content below the title bar, which has buttons of its own.
        var client=((Visual)VisualTreeHelper.GetParent(root)).TransformToAncestor(window).TransformBounds(LayoutInformation.GetLayoutSlot((FrameworkElement)root));
        var seen=new List<(UIElement Control,Rect Rect)>();
        foreach(var v in Within(root).OfType<FrameworkElement>())
        {
            if(!v.IsVisible)continue;
            if(v is Border {Name:"ViewportContainer"})
            {
                var view=In(v,window);view.Intersect(client);
                if(view.IsEmpty||view.Width<View.Width||view.Height<View.Height)problems.Add($"The 3D view has only {(view.IsEmpty?0:view.Width):0}x{(view.IsEmpty?0:view.Height):0}");
            }
            var holder=Above(v).FirstOrDefault(Holds);
            bool header=holder is DataGrid&&Above(v).Any(a=>a is DataGridColumnHeader);
            if(v is TextBlock {Text.Length:>0} text&&(header||holder is null or Button or ToggleButton or TabItem)&&Cut(text,header) is {} cut)problems.Add($"{(header?Name(holder!)+"'s header ":"")}{Name(v)} is cut: {cut}");
            if(holder is not null||!Holds(v)&&v is not TextBlock {Text.Length:>0}||Above(v).Any(a=>a is ScrollBar))continue;
            if(v.ActualWidth<4||v.ActualHeight<4){if(!AsHighAsItsRows(v))problems.Add($"{Name(v)} has no room ({v.ActualWidth:0}x{v.ActualHeight:0})");continue;}
            // Where it is once it is scrolled into sight as far as it can be, and what still cuts it there.
            var rect=In(v,window);string? cutBy=null;double missing=0;
            void Inside(Rect place,string what,bool across,bool down)
            {
                double x=across?Math.Max(Math.Max(0,place.X-rect.X),rect.Right-place.Right):0,y=down?Math.Max(Math.Max(0,place.Y-rect.Y),rect.Bottom-place.Bottom):0;
                if(Math.Max(x,y)>Math.Max(Tolerance,missing)){missing=Math.Max(x,y);cutBy=what;}
            }
            foreach(var a in Above(v).Prepend(v).OfType<UIElement>())
            {
                if(ReferenceEquals(a,window))break;
                if(a is ScrollContentPresenter {ScrollOwner:{} viewer} port&&VisualTreeHelper.GetChildrenCount(port)>0&&VisualTreeHelper.GetChild(port,0) is UIElement content)
                {
                    bool across=Scrolls(viewer.HorizontalScrollBarVisibility),down=Scrolls(viewer.VerticalScrollBarVisibility);
                    var place=In(port,window);
                    Inside(In(content,window),"what "+Name(viewer)+" scrolls",across,down);
                    Inside(place,Name(viewer),!across,!down);
                    if((across||down)&&(place.Width<Rows.Width||place.Height<Rows.Height))problems.Add($"{Name(v)} is scrolled in only {place.Width:0}x{place.Height:0}");
                    // Scrolled into sight: whole when it is not larger than the place it is seen in.
                    double width=across?Math.Min(rect.Width,place.Width):rect.Width,height=down?Math.Min(rect.Height,place.Height):rect.Height;
                    rect=new(across?Math.Clamp(rect.X,place.X,Math.Max(place.X,place.Right-width)):rect.X,down?Math.Clamp(rect.Y,place.Y,Math.Max(place.Y,place.Bottom-height)):rect.Y,width,height);
                    if(!HasRows(v)&&v is not TextBlock&&(across&&v.ActualWidth>place.Width+Tolerance||down&&v.ActualHeight>place.Height+Tolerance))
                        problems.Add($"{Name(v)} is larger ({v.ActualWidth:0}x{v.ActualHeight:0}) than the {place.Width:0}x{place.Height:0} it is scrolled in");
                }
                // The clip WPF gives what is larger than its place, and a clip the element asks for.
                else if(VisualTreeHelper.GetClip(a) is {} clip)Inside(Seen(a,clip,window),ReferenceEquals(a,v)?"its place":Name(a),true,true);
            }
            Inside(client,"the window",true,true);
            if(cutBy is not null)problems.Add($"{Name(v)} ends {missing:0} px outside {cutBy}");
            else if(HasRows(v)&&(rect.Width<Rows.Width||rect.Height<Rows.Height&&!AsHighAsItsRows(v)))problems.Add($"{Name(v)} has only {rect.Width:0}x{rect.Height:0} for its rows");
            // What is in sight of it now.
            var now=In(v,window);now.Intersect(client);
            foreach(var a in Above(v).Prepend(v).OfType<UIElement>())
            {
                if(ReferenceEquals(a,window)||now.IsEmpty)break;
                if(a is ScrollContentPresenter)now.Intersect(In(a,window));else if(VisualTreeHelper.GetClip(a) is {} clip)now.Intersect(Seen(a,clip,window));
            }
            if(!now.IsEmpty&&now.Width>0&&now.Height>0)seen.Add((v,now));
        }
        for(int i=0;i<seen.Count;i++)for(int j=i+1;j<seen.Count;j++)
        {
            if(SaysWhyEmpty(seen[i].Control,seen[j].Control)||SaysWhyEmpty(seen[j].Control,seen[i].Control))continue;
            var both=seen[i].Rect;both.Intersect(seen[j].Rect);
            if(!both.IsEmpty&&both.Width>Tolerance+1&&both.Height>Tolerance+1)problems.Add($"{Name(seen[i].Control)} and {Name(seen[j].Control)} stand on each other ({both.Width:0}x{both.Height:0})");
        }
        return problems;
    }
    private static Rect Seen(UIElement v,Geometry clip,Visual root)
    {
        var bounds=clip.Bounds;
        return bounds.IsEmpty?new(0,0,0,0):v.TransformToAncestor(root).TransformBounds(bounds);
    }
    private static bool Scrolls(ScrollBarVisibility bar)=>bar is ScrollBarVisibility.Auto or ScrollBarVisibility.Visible;
    /// <summary>A list in a stack is as high as its rows, and low without any.</summary>
    private static bool AsHighAsItsRows(FrameworkElement v)=>HasRows(v)&&double.IsNaN(v.Height)&&VisualTreeHelper.GetParent(v) is StackPanel {Orientation:Orientation.Vertical};
    /// <summary>The text in the middle of a list without rows, which says what it is for.</summary>
    private static bool SaysWhyEmpty(UIElement text,UIElement list)=>text is TextBlock&&list is ItemsControl {Items.Count:0};
    /// <summary>What a text needs when it does not show all of itself and does not say so with an ellipsis. A table's header is never short of its words: "T…" names no column.</summary>
    private static string? Cut(TextBlock text,bool header)
    {
        // (Not by its Inlines: asked for them, WPF turns a plain text into a run, which is laid out again in the language of runs and its fonts.)
        if(text.TextTrimming!=TextTrimming.None&&!header)return null;
        Size Needs(string words,bool wraps)
        {
            // (The language decides which font Chinese and Japanese characters are drawn in.)
            var whole=new TextBlock{Text=words,Language=text.Language,FontFamily=text.FontFamily,FontSize=text.FontSize,FontWeight=text.FontWeight,FontStyle=text.FontStyle,FontStretch=text.FontStretch,
                TextWrapping=wraps?text.TextWrapping:TextWrapping.NoWrap,Padding=text.Padding,LineHeight=text.LineHeight,LineStackingStrategy=text.LineStackingStrategy,UseLayoutRounding=text.UseLayoutRounding};
            TextOptions.SetTextFormattingMode(whole,TextOptions.GetTextFormattingMode(text));
            whole.Measure(new Size(wraps?Math.Max(1,text.ActualWidth):double.PositiveInfinity,double.PositiveInfinity));
            return whole.DesiredSize;
        }
        bool wrapped=text.TextWrapping!=TextWrapping.NoWrap;var needs=Needs(text.Text,wrapped);
        if(needs.Width>text.ActualWidth+Tolerance||needs.Height>text.ActualHeight+Tolerance)return $"it needs {needs.Width:0}x{needs.Height:0} and has {text.ActualWidth:0}x{text.ActualHeight:0}";
        return wrapped&&Words(text.Text).FirstOrDefault(w=>Needs(w,false).Width>text.ActualWidth+Tolerance) is {} broken?$"'{broken}' is broken, it has {text.ActualWidth:0} of {Needs(broken,false).Width:0} px":null;
    }
    /// <summary>What a line is not broken within: a word, or the first three characters of Chinese and Japanese, which are written without spaces.</summary>
    private static IEnumerable<string> Words(string text)=>text.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Select(w=>w.Any(c=>c>='\u3000')?string.Concat(w.TakeWhile(char.IsLetterOrDigit).Take(3)):w);
}
