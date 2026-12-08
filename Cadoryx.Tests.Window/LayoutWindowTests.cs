using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AvalonDock;
using AvalonDock.Core;
using AvalonDock.Layout;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The side panels (2026-12-01). Before, the messages and command panels ran 220 px tall under the whole window and left
/// the 3D view 290 px of height on a 1366x768 screen, the properties shared one slot with the modeling and review panels
/// (a selection never brought them forward), and the AI assistant cut the right column in half. Now the side columns run
/// the full height, the model tree sits above the properties, the right column shows one panel at a time, the bottom
/// panel holds the commands (or the messages instead) under the 3D view only, and "Reset layout" brings that back.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Rect Bounds(FrameworkElement element,FrameworkElement root)=>
        element.TransformToAncestor(root).TransformBounds(new Rect(0,0,element.ActualWidth,element.ActualHeight));

    private static string LayoutText(ILayoutElement element,string indent="")
    {
        var name=element switch
        {
            LayoutAnchorable a=>"Anchorable "+a.ContentId,LayoutAnchorablePaneGroup g=>"PaneGroup "+g.Orientation,LayoutAnchorablePane=>"Pane",
            LayoutPanel p=>"Panel "+p.Orientation,LayoutDocumentPaneGroup=>"DocumentGroup",LayoutDocumentPane=>"DocumentPane",_=>element.GetType().Name
        };
        var text=indent+name+Environment.NewLine;
        if(element is LayoutRoot root)return LayoutText(root.RootPanel,indent);
        if(element is ILayoutContainer container&&element is not LayoutDocumentPane)
            foreach(var child in container.Children)text+=LayoutText(child,indent+"  ");
        return text;
    }

    [ViewportFact]
    public Task TheSideColumnsRunTheFullHeightWithTheTreeAboveThePropertiesAndTheCommandsUnderTheView()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(400);
        var dock=(ToggleDockingManager)window.FindName("dockManager");
        string Where()=>LayoutText(dock.Layout);
        T Shown<T>() where T:FrameworkElement=>Tree(window).OfType<T>().SingleOrDefault(v=>v.IsVisible)??throw new Xunit.Sdk.XunitException(typeof(T).Name+" is not shown."+Environment.NewLine+Where());
        void Hidden<T>() where T:FrameworkElement=>Assert.False(Tree(window).OfType<T>().Any(v=>v.IsVisible),typeof(T).Name+" is shown."+Environment.NewLine+Where());
        Rect At(FrameworkElement e)=>Bounds(e,dock);
        double height=dock.ActualHeight;
        void FullHeight(FrameworkElement e,string what)
        {
            var r=At(e);Assert.True(r.Top<45&&r.Bottom>height-12,$"{what} runs {r.Top:0}-{r.Bottom:0} of {height:0}."+Environment.NewLine+Where());
        }
        void Defaults()
        {
            var tree=Shown<ModelTreeToolboxView>();var properties=Shown<PropertiesToolboxView>();var commands=Shown<CommandLineToolboxView>();
            // 2026-12-04: no panel of modeling values takes the right column; they show in the Properties panel while a tool is at work.
            Hidden<ModelingToolboxView>();
            Hidden<MessagesToolboxView>();Hidden<ReviewToolboxView>();Hidden<BomToolboxView>();Hidden<AiAssistantToolboxView>();
            var t=At(tree);var p=At(properties);var c=At(commands);double right=dock.ActualWidth;
            Assert.True(t.Top<45&&t.Bottom<=p.Top+1&&p.Bottom>height-12&&Math.Abs(t.Left-p.Left)<2,$"Tree {t}, properties {p} in {height:0}."+Environment.NewLine+Where());
            // Three to two for the tree, which has its search and history above and below its rows (2026-12-01).
            Assert.True(t.Height>p.Height*1.3,$"Tree {t.Height:0} px, properties {p.Height:0} px."+Environment.NewLine+Where());
            Assert.True(c.Left>=t.Right-1&&c.Right>right-60&&c.Bottom>height-12,$"Commands {c} from the tree {t} to the right edge {right:0}."+Environment.NewLine+Where());
            Assert.InRange(c.Height,100,200);
            var view=Tree(window).OfType<OcctViewportHost>().Single(v=>v.IsVisible);var v=At(view);
            Assert.True(v.Height>height*0.55&&v.Left>=t.Right-1&&v.Right>right-60,$"The 3D view is {v} in {dock.ActualWidth:0}x{height:0}."+Environment.NewLine+Where());
        }
        Defaults();
        // With the session history open the tree keeps room for its rows (the installed smoke test found 50 px with an equal split).
        var treeView=Shown<ModelTreeToolboxView>();treeView.HistoryExpander.IsExpanded=true;await HiddenDesktop.Settle(300);
        Assert.True(treeView.ModelTree.ActualHeight>=60,$"The tree has {treeView.ModelTree.ActualHeight:0} px of {treeView.ActualHeight:0} with the history open.");
        treeView.HistoryExpander.IsExpanded=false;await HiddenDesktop.Settle(100);

        // The assistant takes the right column, at full height.
        main.ShowAiAssistantCommand.Execute(null);await HiddenDesktop.Settle(300);
        FullHeight(Shown<AiAssistantToolboxView>(),"The assistant");Hidden<ModelingToolboxView>();
        Shown<PropertiesToolboxView>();
        // The messages take the bottom panel's place under the 3D view.
        main.LayoutService.ShowAnchorable(main.Messages);await HiddenDesktop.Settle(300);
        Shown<MessagesToolboxView>();Hidden<CommandLineToolboxView>();
        Assert.True(At(Shown<MessagesToolboxView>()).Left>=At(Shown<ModelTreeToolboxView>()).Right-1,Where());

        // Rearranged by hand, then back to the default.
        var properties=dock.Layout.Descendents().OfType<LayoutAnchorable>().Single(a=>ReferenceEquals(a.Content,main.Properties));
        dock.MoveAnchorableToZone(properties,DockZone.RightTop);await HiddenDesktop.Settle(300);
        Assert.True(At(Shown<PropertiesToolboxView>()).Left>At(Tree(window).OfType<OcctViewportHost>().Single(v=>v.IsVisible)).Right-1,Where());
        // Hidden with the first item of its side button's menu.
        var button=Tree(window).OfType<AvalonDock.Controls.ToggleDockButton>().Single(b=>ReferenceEquals(b.Anchorable?.Content,main.Messages));
        button.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,0,System.Windows.Input.MouseButton.Right)
            {RoutedEvent=UIElement.MouseRightButtonUpEvent});
        await HiddenDesktop.Settle(200);
        var menu=PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s=>s.RootVisual).OfType<Visual>()
            .SelectMany(Tree).OfType<ContextMenu>().First(m=>m.IsOpen);
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.MenuItemAutomationPeer(menu.Items.OfType<MenuItem>().First())
            .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        menu.IsOpen=false;await HiddenDesktop.Settle(200);
        Assert.Contains(dock.Layout.Hidden,a=>ReferenceEquals(a.Content,main.Messages));
        main.ResetWindowLayoutCommand.Execute(null);await HiddenDesktop.Settle(400);
        Defaults();
        Assert.True(main.Properties.IsOpen&&main.CommandLine.IsOpen&&!main.AiAssistant.IsOpen&&!main.Messages.IsOpen&&!main.Review.IsOpen);
        Assert.DoesNotContain(dock.Layout.Hidden,a=>ReferenceEquals(a.Content,main.Messages));
        Assert.Single(Tree(window).OfType<AvalonDock.Controls.ToggleDockButton>(),b=>ReferenceEquals(b.Anchorable?.Content,main.Messages));
    });

    /// <summary>
    /// Opening a side panel makes the dock rebuild its grids, which takes the 3D view's pane out of the window and back. The
    /// pane used to build a new native view each time (eight in a row of eight panel switches), and the view flashed on every
    /// switch (2026-12-02). The same native view now stays through every switch, also when the right column closes and opens.
    /// </summary>
    [ViewportFact]
    public Task SwitchingSidePanelsKeepsTheSameNativeView()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(400);
        var pane=Tree(window).OfType<Cadoryx.wpf.Views.ViewportPane>().Single(p=>p.IsVisible);
        var host=Tree(pane).OfType<OcctViewportHost>().Single();var native=host.Handle;int built=pane.HostsBuilt;
        Assert.NotEqual(0,native);
        foreach(var show in new Action[]{()=>main.LayoutService.ShowAnchorable(main.Review),()=>main.LayoutService.HideAnchorable(main.Review),
            ()=>main.ShowAiAssistantCommand.Execute(null),()=>main.LayoutService.HideAnchorable(main.AiAssistant),()=>main.LayoutService.ShowAnchorable(main.Review),
            ()=>main.LayoutService.HideAnchorable(main.Properties),()=>main.LayoutService.ShowAnchorable(main.Properties),
            ()=>main.LayoutService.ShowAnchorable(main.Messages),()=>main.LayoutService.ShowAnchorable(main.CommandLine)})
        {
            show();await HiddenDesktop.Settle(250);
            Assert.Same(host,Tree(pane).OfType<OcctViewportHost>().Single());
            Assert.True(host.IsLoaded&&host.IsVisible&&host.Viewport is not null,"The 3D view is not shown after the switch.");
            Assert.Equal(native,host.Handle);Assert.Equal(built,pane.HostsBuilt);
            Assert.True(pane.RadialWindowHooked,"The radial menu lost its hook on the window.");
        }
    });

    /// <summary>
    /// WPF draws Chinese and Japanese text by the element's Language: left at en-US, Chinese labels on a Japanese Windows
    /// came out in Japanese glyph forms and a mix of fonts (2026-12-01). The window, its text and a window opened after a
    /// language switch take the interface language.
    /// </summary>
    [ViewportFact]
    public Task TheWindowAndItsTextTakeTheInterfaceLanguage()=>InMainWindow(s=>s.General.CultureLcid=2052,async (window,main,_)=>
    {
        static string Tag(FrameworkElement e)=>e.Language.IetfLanguageTag.ToLowerInvariant();
        var label=Tree(window).OfType<TextBlock>().First(t=>t.IsVisible&&t.Text.Length>0);
        Assert.Equal("zh-cn",Tag(window));Assert.Equal("zh-cn",Tag(label));
        // The dock's own panel menu ("Move To", "Float"...) opens in the interface language.
        var title=Tree(window).OfType<AvalonDock.Controls.ToggleAnchorablePaneTitle>().First(t=>t.IsVisible);
        var options=Assert.IsType<Button>(title.Template.FindName("PART_OptionsButton",title));
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(options)
            .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await HiddenDesktop.Settle(200);
        var menu=PresentationSource.CurrentSources.OfType<System.Windows.Interop.HwndSource>().Select(s=>s.RootVisual).OfType<Visual>()
            .SelectMany(Tree).OfType<ContextMenu>().First(m=>m.IsOpen);
        var headers=menu.Items.OfType<MenuItem>().SelectMany(i=>i.Items.OfType<MenuItem>().Prepend(i)).Select(i=>i.Header as string).ToList();
        menu.IsOpen=false;
        Assert.Contains("移动到",headers);Assert.Contains("浮动",headers);Assert.Contains("左侧下方",headers);
        Assert.DoesNotContain(headers,h=>h is not null&&System.Text.RegularExpressions.Regex.IsMatch(h,"[A-Za-z]{3}"));
        main.ChangeCultureCommand.Execute("1041");await HiddenDesktop.Settle(200);
        Assert.Equal("ja-jp",Tag(window));Assert.Equal("ja-jp",Tag(label));
        var other=new Window{ShowActivated=false,Width=200,Height=100,Content=new TextBlock{Text="零件"}};
        other.Show();
        try{await HiddenDesktop.Settle(50);Assert.Equal("ja-jp",Tag((TextBlock)other.Content));}
        finally{other.Close();}
    });
}
