using Cadoryx.Rendering;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (Blender's shading pie, from the candidates left): the radial menu has the four display modes as actions, and
/// its Alt page offers them by default.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheRadialMenuChoosesTheDisplayMode()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        await Ready(window);var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        // The page shown while Alt is held begins with the four modes.
        Assert.Equal(new[]{CadoryxRadialAction.Shaded,CadoryxRadialAction.Wireframe,CadoryxRadialAction.HiddenLine,CadoryxRadialAction.XRay},
            main.ApplicationSettings.RadialMenu.Get(CadoryxRadialPage.Alt).Take(4));
        // Each sets the document's mode, which the views draw and the ribbon's switch shows, as the ribbon's button and the keys 1 to 4 do.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();
        foreach(var (action,mode) in new[]{(CadoryxRadialAction.Wireframe,CadDisplayMode.Wireframe),(CadoryxRadialAction.HiddenLine,CadDisplayMode.HiddenLine),
            (CadoryxRadialAction.XRay,CadDisplayMode.XRay),(CadoryxRadialAction.Shaded,CadDisplayMode.Shaded)})
        {
            pane.ExecuteRadialAction(action);await HiddenDesktop.Settle(80);
            Assert.Equal(action,pane.LastRadialExecutedAction);
            Assert.Equal(mode,document.CurrentDisplayMode);
            Assert.True(Logical(ribbon).OfType<System.Windows.Controls.CheckBox>().Single(c=>System.Windows.Automation.AutomationProperties.GetAutomationId(c)=="Display"+mode).IsChecked);
        }
        // Each has an icon of its own among the menu's actions, not the empty slot's circle.
        var icons=Enum.GetValues<CadoryxRadialAction>().Where(a=>a!=CadoryxRadialAction.None).ToDictionary(a=>a,CadoryxRadialActionIcon.KindFor);
        foreach(var action in new[]{CadoryxRadialAction.Shaded,CadoryxRadialAction.Wireframe,CadoryxRadialAction.HiddenLine,CadoryxRadialAction.XRay})
        {
            Assert.NotEqual(PackIconKind.CircleOutline,icons[action]);
            Assert.Single(icons.Values,kind=>kind==icons[action]);
        }
    });
}
