using System.Reflection;
using AvalonDock.Core;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The ribbon of the real main window after its regroupings (2026-11-27, 2026-12-01): at 1280 px every tab shows all its groups without
/// scrolling, every button and name stays in its group's row in the three interface languages, and the display modes show the active document's mode.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Rect Bounds(FrameworkElement element,Visual ancestor)=>element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    [ViewportFact]
    public Task TheRibbonShowsEveryButtonAndNameInTheThreeLanguages()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        // 1280 px, a common small screen (2026-12-01: the modeling tab scrolled below about 1350 px before its features were split over three tabs).
        window.Width=1280;await HiddenDesktop.Settle(100);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();var problems=new List<string>();
        foreach(var lcid in new[]{"2052","1033","1041"})
        {
            main.ChangeCultureCommand.Execute(lcid);await HiddenDesktop.Settle(100);
            foreach(TabItem tab in ribbon.RibbonTabs.Items)
            {
                tab.IsSelected=true;await HiddenDesktop.Settle(50);
                var scroll=Assert.IsType<ScrollViewer>(tab.Content);
                if(scroll.ScrollableWidth>0)problems.Add($"{lcid} {tab.Name}: {scroll.ExtentWidth:0} px of groups in {scroll.ViewportWidth:0} px ("+
                    string.Join(", ",Tree(scroll).OfType<HeaderedContentControl>().Select(g=>$"{g.Header} {g.ActualWidth:0}"))+")");
                foreach(var group in Tree(scroll).OfType<HeaderedContentControl>())
                {
                    foreach(var control in Tree(group).OfType<ButtonBase>().Where(b=>b.IsVisible))
                        if(Bounds(control,group) is var r&&(r.Top< -0.5||r.Bottom>66.5))problems.Add($"{lcid} {group.Header}: {control.ToolTip} at {r.Top:0}..{r.Bottom:0} px");
                    foreach(var text in Tree(group).OfType<TextBlock>().Where(t=>t.IsVisible&&t.Text.Length>0))
                    {
                        if(text.DesiredSize.Width>text.ActualWidth+0.5)problems.Add($"{lcid} {group.Header}: '{text.Text}' cut to {text.ActualWidth:0} of {text.DesiredSize.Width:0} px");
                        if(Tree(group).OfType<ButtonBase>().FirstOrDefault(b=>b.IsAncestorOf(text)) is {} owner&&Bounds(text,owner) is var t&&
                           (t.Left< -0.5||t.Right>owner.ActualWidth+0.5||t.Bottom>owner.ActualHeight+0.5))problems.Add($"{lcid} {group.Header}: '{text.Text}' leaves its button");
                    }
                }
            }
        }
        Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
        main.ChangeCultureCommand.Execute("2052");await HiddenDesktop.Settle(50);
    });

    /// <summary>
    /// The difference on the ribbon (2026-12-01: the booleans were only at the foot of the modeling panel) subtracts the bodies selected after the
    /// first from the first, and brings the Properties panel forward, since the preview is confirmed there (2026-12-04: in the
    /// modeling panel before, which is gone).
    /// </summary>
    [ViewportFact]
    public Task TheRibbonDifferenceKeepsTheFirstSelectedBodyAndIsConfirmedInThePropertiesPanel()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new Cadoryx.Commands.AddBodyCommand(Block,"Block"));
        await document.Session.ExecuteAsync(new Cadoryx.Commands.AddBodyCommand(new Cadoryx.Db.Features.BoxRecipe(10,10,40,RigidTransform3d.Translate(5,5,-10)),"Tool"));
        main.LayoutService.HideAnchorable(main.Properties);await HiddenDesktop.Settle(200);Assert.False(main.Properties.IsOpen);
        document.SelectAllBodies();
        Assert.Equal(new[]{"Block","Tool"},document.Selection.Items.Select(i=>document.Session.Snapshot.Bodies[i.BodyId].Name));
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ModelingTab.IsSelected=true;await HiddenDesktop.Settle(100);
        var difference=Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="BooleanDifference");
        Assert.Equal("差集",AutomationProperties.GetName(difference));
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(difference)
            .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
        await Until(()=>document.HasPreview&&!document.IsWorking,()=>document.ToolStatus);
        Assert.True(main.Properties.IsOpen);Assert.Equal(Cadoryx.ViewModels.CadModelingMode.Boolean,document.ModelingMode);await HiddenDesktop.Settle(200);
        var properties=Tree(window).OfType<Cadoryx.wpf.Views.Toolboxes.PropertiesToolboxView>().Single(v=>v.IsVisible);
        var pending=(FrameworkElement)properties.FindName("BooleanPending");var title=(TextBlock)properties.FindName("BooleanPendingTitle");
        Assert.True(pending.IsVisible);Assert.Equal("差集：结果已预览，按“确认”生效。",title.Text);
        Assert.False(((FrameworkElement)properties.FindName("ModelingParameters")).IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);
        await document.ConfirmCommand.ExecuteAsync(null);
        await Until(()=>document.Session.Snapshot.Bodies.Count==1,()=>document.ToolStatus);
        var result=document.Session.Snapshot.Bodies.Values.Single();
        var mass=await document.MeasureMassAsync(result);
        // 40 x 30 x 20 less the 10 x 10 x 20 the tool cuts through it.
        Assert.Equal(24000-2000,mass!.VolumeMm3,3);
    });

    [ViewportFact]
    public Task TheDisplayModeTogglesShowTheActiveDocumentsMode()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(50);
        CheckBox Toggle(string id)=>Tree(ribbon).OfType<CheckBox>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
        var (shaded,wireframe,xray,hiddenLine)=(Toggle("DisplayShaded"),Toggle("DisplayWireframe"),Toggle("DisplayXRay"),Toggle("DisplayHiddenLine"));
        string Checked()=>string.Concat(new[]{shaded,wireframe,xray}.Select(c=>c.IsChecked==true?"1":"0"));
        // A click as the mouse gives it: the toggle changes and the button runs its command.
        var click=typeof(ButtonBase).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance)!;
        async Task Click(CheckBox toggle){Assert.True(toggle.IsEnabled);click.Invoke(toggle,null);await HiddenDesktop.Settle(50);}

        var document=main.ActiveDocument!;
        Assert.Equal(CadDisplayMode.Shaded,document.CurrentDisplayMode);Assert.Equal("100",Checked());
        await Click(wireframe);Assert.Equal(CadDisplayMode.Wireframe,document.CurrentDisplayMode);Assert.Equal("010",Checked());
        // Clicking the mode that is on leaves it on.
        await Click(wireframe);Assert.Equal(CadDisplayMode.Wireframe,document.CurrentDisplayMode);Assert.Equal("010",Checked());
        // The mode set elsewhere (DISPLAY XRAY on the command line) shows too.
        document.SetDisplay(CadDisplayMode.XRay);await HiddenDesktop.Settle(50);Assert.Equal("001",Checked());Assert.False(hiddenLine.IsChecked);
        // The hidden line display (2026-12-04) is the fourth toggle: on, the three others are off.
        await Click(hiddenLine);Assert.Equal(CadDisplayMode.HiddenLine,document.CurrentDisplayMode);Assert.Equal("000",Checked());Assert.True(hiddenLine.IsChecked);
        await Click(xray);Assert.Equal("001",Checked());Assert.False(hiddenLine.IsChecked);
        // Each document has its own mode.
        main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2&&main.ActiveDocument!=document);await HiddenDesktop.Settle(50);
        Assert.Equal("100",Checked());
        main.ActiveDocument=document;document.IsActive=true;await HiddenDesktop.Settle(50);Assert.Equal("001",Checked());
    });
}
