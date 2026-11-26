using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Cadoryx.Rendering;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The ribbon of the real main window after its regrouping (2026-11-27): at the window's first width every tab shows all its groups without
/// scrolling, every button and name stays in its group's row in the three interface languages, and the display modes show the active document's mode.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Rect Bounds(FrameworkElement element,Visual ancestor)=>element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    [ViewportFact]
    public Task TheRibbonShowsEveryButtonAndNameInTheThreeLanguages()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        // 1450 px: the width the main window opens with.
        window.Width=1450;await HiddenDesktop.Settle(100);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();var problems=new List<string>();
        foreach(var lcid in new[]{"2052","1033","1041"})
        {
            main.ChangeCultureCommand.Execute(lcid);await HiddenDesktop.Settle(100);
            foreach(TabItem tab in ribbon.RibbonTabs.Items)
            {
                tab.IsSelected=true;await HiddenDesktop.Settle(50);
                var scroll=Assert.IsType<ScrollViewer>(tab.Content);
                if(scroll.ScrollableWidth>0)problems.Add($"{lcid} {tab.Name}: {scroll.ExtentWidth:0} px of groups in {scroll.ViewportWidth:0} px");
                foreach(var group in Tree(scroll).OfType<HeaderedContentControl>())
                {
                    foreach(var control in Tree(group).OfType<ButtonBase>().Where(b=>b.IsVisible))
                        if(Bounds(control,group) is var r&&(r.Top< -0.5||r.Bottom>62.5))problems.Add($"{lcid} {group.Header}: {control.ToolTip} at {r.Top:0}..{r.Bottom:0} px");
                    foreach(var text in Tree(group).OfType<TextBlock>().Where(t=>t.IsVisible&&t.Text.Length>0))
                    {
                        if(text.DesiredSize.Width>text.ActualWidth+0.5)problems.Add($"{lcid} {group.Header}: '{text.Text}' cut to {text.ActualWidth:0} of {text.DesiredSize.Width:0} px");
                        if(Tree(group).OfType<ButtonBase>().FirstOrDefault(b=>b.IsAncestorOf(text)) is {} owner&&Bounds(text,owner) is var t&&
                           (t.Left< -0.5||t.Right>owner.ActualWidth+0.5||t.Bottom>owner.ActualHeight+0.5))problems.Add($"{lcid} {group.Header}: '{text.Text}' leaves its button");
                    }
                }
            }
        }
        Assert.Empty(problems);
        main.ChangeCultureCommand.Execute("2052");await HiddenDesktop.Settle(50);
    });

    [ViewportFact]
    public Task TheDisplayModeTogglesShowTheActiveDocumentsMode()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(50);
        CheckBox Toggle(string id)=>Tree(ribbon).OfType<CheckBox>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
        var (shaded,wireframe,xray)=(Toggle("DisplayShaded"),Toggle("DisplayWireframe"),Toggle("DisplayXRay"));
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
        document.SetDisplay(CadDisplayMode.XRay);await HiddenDesktop.Settle(50);Assert.Equal("001",Checked());
        // Each document has its own mode.
        main.NewCommand.Execute(null);await Until(()=>main.Documents.Count==2&&main.ActiveDocument!=document);await HiddenDesktop.Settle(50);
        Assert.Equal("100",Checked());
        main.ActiveDocument=document;document.IsActive=true;await HiddenDesktop.Settle(50);Assert.Equal("001",Checked());
    });
}
