using System.Text.RegularExpressions;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Controls.Shell;
using Cadoryx.Ava.Localization;
using Cadoryx.Ava.Views;
using Xunit;
using static Cadoryx.Tests.Ava.Shell.ShellUi;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The keys beside the rows of the menus are written as the WPF interface writes them (its MenuItems' InputGestureText: "Num 9",
/// "Shift+←", "Alt+→", "Del"), not as Avalonia names the keys ("NumPad9", "Shift+Left Arrow", "Delete"): the ribbon's list of the
/// standard views, the 3D view's right-click menu and the File menu, each opened, compared row by row with the WPF XAML.
/// </summary>
public sealed class MenuGestureTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly Regex TextKey=new(@"^\{I18N \{x:Static r:LangKeys\.(\w+)\}\}$",RegexOptions.CultureInvariant);
    private static string? Attribute(XElement element,string name)=>element.Attributes().FirstOrDefault(a=>a.Name.LocalName==name)?.Value;
    private static string HeaderOf(XElement item)=>TextKey.Match(Attribute(item,"Header")??"") is {Success:true} m?Localizer.Get(m.Groups[1].Value):"";

    /// <summary>The WPF menu rows that show keys, in <paramref name="xaml"/>: what names the row, and its InputGestureText.</summary>
    private static Dictionary<string,string> WpfGestures(string xaml,Func<XElement,string> key)=>
        XDocument.Load(xaml).Descendants(Presentation+"MenuItem").Where(i=>Attribute(i,"InputGestureText") is not null).ToDictionary(key,i=>Attribute(i,"InputGestureText")!);

    /// <summary>What the row shows on its right, in its template's text for the keys (null when it shows none).</summary>
    private static string? Shown(MenuItem item)
    {
        item.ApplyTemplate();Dispatcher.UIThread.RunJobs();
        var text=item.GetVisualDescendants().OfType<TextBlock>().SingleOrDefault(t=>t.Name=="PART_InputGestureText");
        Assert.True(text is not null,$"{item.Header}: no text for the keys");
        return string.IsNullOrEmpty(text!.Text)?null:text.Text;
    }
    /// <summary>
    /// Every row of <paramref name="rows"/> shows the keys the WPF row of the same name shows, and none where that shows none; every WPF row
    /// with keys is among them.
    /// </summary>
    private static void SameAsWpf(IEnumerable<MenuItem> rows,Func<MenuItem,string> key,IReadOnlyDictionary<string,string> wpf,string menu)
    {
        var problems=new List<string>();var seen=new HashSet<string>();
        foreach(var row in rows)
        {
            var name=key(row);
            var expected=wpf.GetValueOrDefault(name);
            if(expected is not null)seen.Add(name);
            var shown=Shown(row);
            if(shown!=expected)problems.Add($"{menu} {name}: shows \"{shown}\" where WPF shows \"{expected}\"");
        }
        foreach(var missing in wpf.Keys.Where(k=>!seen.Contains(k)))problems.Add($"{menu} {missing}: not found");
        Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
    }

    [AvaloniaFact]
    public async Task TheMenusShowTheKeysAsTheWpfMenusDo()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Ui.Settle(window);
                var document=main.ActiveDocument!;

                // The ribbon: the list of the standard views (Ctrl+1 to Ctrl+7, Num 9, Shift+← and Shift+→, Shift+End, End).
                var ribbonWpf=WpfGestures(WpfView("MainRibbonView.xaml"),HeaderOf);
                Assert.Equal(12,ribbonWpf.Count);
                Assert.Equal("Num 9",ribbonWpf[Localizer.Get("ViewOpposite")]);Assert.Equal("Shift+←",ribbonWpf[Localizer.Get("ViewRollLeft")]);
                var views=ById<Button>(window.Ribbon,"AxonometricMenuButton");
                var viewsMenu=views.ContextMenu!;
                viewsMenu.Open(views);Ui.Settle(window);
                try
                {
                    Assert.True(viewsMenu.IsOpen);
                    SameAsWpf(viewsMenu.Items.OfType<MenuItem>(),r=>(string)r.Header!,ribbonWpf,"Standard views");
                }
                finally{viewsMenu.Close();Ui.Settle(window);}
                // No other menu of the ribbon has keys in either interface.
                var others=Tree(window.Ribbon).OfType<MenuItem>().Distinct().Where(r=>!viewsMenu.Items.Contains(r)&&r.InputGesture is not null).Select(r=>r.Header).ToArray();
                Assert.Empty(others);

                // The 3D view's right-click menu, its rows by their tags (H, Shift+H, G, R, Shift+D, Del, F, Alt+←, Alt+→, Alt+H).
                var viewportWpf=WpfGestures(WpfView("ViewportPane.xaml"),i=>Attribute(i,"Tag")!);
                Assert.Equal(10,viewportWpf.Count);Assert.Equal("Del",viewportWpf["DeleteSelection"]);Assert.Equal("Alt+→",viewportWpf["SelectionForward"]);
                var pane=window.GetVisualDescendants().OfType<ViewportPane>().Single(p=>!p.IsSecondary&&ReferenceEquals(p.DataContext,document));
                var review=pane.ReviewMenu;
                review.DataContext=document.Review;
                review.Open(pane);Ui.Settle(window);
                try
                {
                    Assert.True(review.IsOpen);
                    SameAsWpf(review.Items.OfType<MenuItem>(),r=>(string)r.Tag!,viewportWpf,"3D view");
                }
                finally{review.Close();Ui.Settle(window);}

                // The File menu in the title bar (Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S, Ctrl+P).
                var fileWpf=WpfGestures(Path.Combine(Repository(),"Cadoryx.wpf","MainWindow.xaml"),HeaderOf);
                Assert.Equal(new[]{"Ctrl+N","Ctrl+O","Ctrl+S","Ctrl+Shift+S","Ctrl+P"},fileWpf.Values);
                window.FileMenu.Open();Ui.Settle(window);
                try
                {
                    Assert.True(window.FileMenu.IsSubMenuOpen);
                    SameAsWpf(window.FileMenu.Items.OfType<MenuItem>(),r=>(string)r.Header!,fileWpf,"File");
                }
                finally{window.FileMenu.Close();Ui.Settle(window);}
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// A row's own text for its keys wins; without one, its gesture is written as the shortcut table writes keys ("Ctrl+1", not Avalonia's
    /// "Ctrl+D1"), so that keys the user chose show as in the WPF interface too.
    /// </summary>
    [Fact]
    public void TheKeysAreWrittenAsTheShortcutTableWritesThem()
    {
        Assert.Equal("Ctrl+1",MenuGesture.Format(new KeyGesture(Key.D1,KeyModifiers.Control)));
        Assert.Equal("Ctrl+Shift+S",MenuGesture.Format(new KeyGesture(Key.S,KeyModifiers.Control|KeyModifiers.Shift)));
        Assert.Null(MenuGesture.Format(null));
        Assert.Equal("Del",MenuGesture.Shown(new KeyGesture(Key.Delete),"Del"));
        Assert.Equal("Ctrl+7",MenuGesture.Shown(new KeyGesture(Key.D7,KeyModifiers.Control),null));
        Assert.Null(MenuGesture.Shown(null,null));
        var row=new MenuItem{InputGesture=new KeyGesture(Key.Left,KeyModifiers.Alt)};
        MenuGesture.SetText(row,"Alt+←");
        Assert.Equal("Alt+←",MenuGesture.Shown(row));
        // The search of the commands lists a menu row with the keys the row shows (WPF lists its InputGestureText).
        row.Header="Back";row.Command=new CommunityToolkit.Mvvm.Input.RelayCommand(()=>{});
        Assert.Equal("Alt+←",Assert.Single(CommandPalette.Collect([new ContextMenu{Items={row}}],null)).Gesture);
    }
}
