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
        // Every action has an icon of its own, and none the empty slot's circle (the front view had it until 2026-12-05: its icon's
        // name was not one of the set).
        var icons=Enum.GetValues<CadoryxRadialAction>().Where(a=>a!=CadoryxRadialAction.None).ToDictionary(a=>a,CadoryxRadialActionIcon.KindFor);
        Assert.All(icons,icon=>Assert.True(icon.Value!=PackIconKind.CircleOutline,icon.Key+" has no icon."));
        Assert.Equal(icons.Count,icons.Values.Distinct().Count());
        Assert.Equal(PackIconKind.CircleOutline,CadoryxRadialActionIcon.KindFor(CadoryxRadialAction.None));

        // The brushes and styles of the theme that the XAML names exist (2026-12-05: the settings' error texts named
        // "MaterialDesign.Brush.Error", which the theme does not have, and were drawn in the plain text color).
        string views=Path.Combine(Path.GetDirectoryName(SourceFile())!,"..","Cadoryx.wpf");
        var named=Directory.GetFiles(views,"*.xaml",SearchOption.AllDirectories).Where(f=>!f.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)&&!f.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar))
            .SelectMany(file=>System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file),@"\{(?:DynamicResource|StaticResource) (MaterialDesign[\w.]*)\}").Select(m=>(Key:m.Groups[1].Value,File:Path.GetFileName(file))))
            .GroupBy(n=>n.Key).ToList();
        Assert.True(named.Count>10,"Only "+named.Count+" theme resources are named.");
        var missing=named.Where(n=>window.TryFindResource(n.Key) is null).Select(n=>n.Key+" ("+string.Join(", ",n.Select(x=>x.File).Distinct())+")").ToList();
        Assert.True(missing.Count==0,"Not in the theme: "+string.Join("; ",missing));
    });
}
