using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Tests.Ava.Panels;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;
using Ui=Cadoryx.Tests.Ava.Dialogs.Ui;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-16: Avalonia, as WPF, takes an underscore in a menu item's header for the mark of an access key and leaves it out, so a file named
/// "part_1" was "part1" among the recent files, and so were the feature branches and the bodies of "Select other" (which needs the real 3D view).
/// WPF: Cadoryx.Tests.Window/NameTextWindowTests.cs.
/// </summary>
public sealed class NameTextTests
{
    /// <summary>The texts a row shows; one that looks for an access key in what it shows would not show it whole.</summary>
    private static string Shown(MenuItem item)
    {
        var texts=item.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible&&!string.IsNullOrEmpty(t.Text)).ToArray();
        Assert.DoesNotContain(texts,t=>t is AccessText);
        return string.Concat(texts.Select(t=>t.Text));
    }
    private static string? Said(Control control)=>ControlAutomationPeer.CreatePeerForElement(control).GetName();

    [AvaloniaFact]
    public async Task TheRecentFilesShowTheUnderscoresOfTheirNames()
    {
        await using var session=await PanelSession.OpenAsync(withDocument:false);
        string path=Path.Combine(Path.GetTempPath(),"cadoryx-"+Guid.NewGuid().ToString("N"),"支架_1 v_2.cadoryx");session.Main.Recent.Add(path);
        var file=session.Window.FileMenu;file.Open();Ui.Settle(session.Window);
        try
        {
            var recent=file.Items.OfType<MenuItem>().Single(m=>m.Name=="RecentFilesMenu");recent.Open();Ui.Settle(session.Window);
            var entry=Assert.IsType<MenuItem>(recent.ContainerFromIndex(0));
            Assert.Equal("支架_1 v_2.cadoryx",Shown(entry));Assert.Equal("支架_1 v_2.cadoryx",Said(entry));Assert.Equal(path,ToolTip.GetTip(entry));
            Assert.Same(session.Main.OpenRecentCommand,entry.Command);Assert.Equal(new RecentFile(path),entry.CommandParameter);
        }
        finally{file.Close();Ui.Settle(session.Window);}
    }

    [AvaloniaFact]
    public async Task TheBranchesInAFeaturesMenuShowTheUnderscoresOfTheirNames()
    {
        await using var session=await PanelSession.OpenAsync();
        await session.AddBoxAsync("Block");await session.AddBoxAsync("Small",80,5);
        var document=session.Document.Session;var small=document.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe {X:5}).Id;
        await document.ExecuteAsync(BodyEditCommands.Scale(session.Body("Block").Id,2,new()));
        var branch=FeatureBranch.From(document.Snapshot,document.Snapshot.Features.Values.Single(f=>f.Recipe is ScaleRecipe).Id,"变体_1");
        await document.ExecuteAsync(new SetFeatureBranchCommand(branch.Id,branch));
        static IEnumerable<ModelTreeItemViewModel> All(IEnumerable<ModelTreeItemViewModel> rows){foreach(var row in rows){yield return row;foreach(var child in All(row.Children))yield return child;}}
        foreach(var row in All(session.Main.ModelTree.Items).ToList())row.IsExpanded=true;
        await PanelSession.Settle();
        var panel=session.View<ModelTreeToolboxView>().GetVisualDescendants().OfType<Panel>().First(p=>p.Name=="Row"&&p.DataContext is ModelTreeItemViewModel {Feature:{} id}&&id==small);
        await session.ClickAsync(PanelSession.Named<TextBlock>(panel,"RowName"),button:MouseButton.Right);
        var menu=panel.ContextMenu!;await PanelSession.Until(()=>menu.IsOpen,"the feature's menu to open");
        var replay=menu.Items.OfType<MenuItem>().Single(m=>m.Header as string==Strings.ResourceManager.GetString("ReplayBranchHere",Strings.Culture));
        replay.Open();Ui.Settle(session.Window);
        var offered=Assert.Single(replay.Items.OfType<MenuItem>());
        Assert.Equal("变体_1",Shown(offered));Assert.Equal("变体_1",Said(offered));
        menu.Close();
    }
}
