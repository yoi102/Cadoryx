using System.Windows;
using System.Windows.Controls;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04 (user: "软件打开时候应该是开始导航的…而不是直接一个空的3d的document"; as FreeCAD's start page and Blender's splash
/// screen): the program opens on its start page, which stands in place of the documents while none is open.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheProgramOpensOnItsStartPageAndGoesToADocumentFromIt()=>InMainWindow(settings=>
    {settings.General.CultureLcid=2052;settings.General.ShowStartPage=true;},async (window,main,provider)=>
    {
        static string? Id(DependencyObject element)=>System.Windows.Automation.AutomationProperties.GetAutomationId(element);
        // No document and no 3D view: the start page, where the documents and their panels are otherwise.
        Assert.Empty(main.Documents);Assert.Null(main.ActiveDocument);Assert.Empty(Tree(window).OfType<OcctViewportHost>());
        var page=Tree(window).OfType<StartPageView>().Single();
        Assert.True(page.IsVisible);
        var dock=(FrameworkElement)window.FindName("dockManager");var at=Bounds(page,window);var over=Bounds(dock,window);
        Assert.True(Math.Abs(at.Left-over.Left)<1&&Math.Abs(at.Top-over.Top)<1&&Math.Abs(at.Width-over.Width)<1&&Math.Abs(at.Height-over.Height)<1,
            $"The start page is at {at}, the documents' place at {over}.");
        Assert.True(at.Height>300&&at.Width>600);
        List<string> Texts()=>Tree(page).OfType<TextBlock>().Where(t=>t.IsVisible).Select(t=>t.Text).Where(t=>t.Length>0).ToList();
        var texts=Texts();
        foreach(var expected in new[]{"Cadoryx","开始","新建文档","Ctrl+N","打开文件…","Ctrl+O","最近的文件","还没有打开或保存过文件。",
            string.Format(Strings.StartPageNavigationFormat,Strings.NavigationStyleCadoryx),"中键","平移","右键","旋转","滚轮","缩放"})
            Assert.Contains(expected,texts);
        // Nothing is cut off at this size, and the status bar says nothing about a view that is not there.
        Assert.All(Tree(page).OfType<Button>().Where(b=>b.IsVisible),b=>Assert.True(b.ActualWidth>20&&b.ActualHeight>20));
        // The two actions show their texts whole: the hint wraps inside its button.
        foreach(var action in Tree(page).OfType<Button>().Where(b=>Id(b) is "StartPageNew" or "StartPageOpen"))
            Assert.All(Tree(action).OfType<TextBlock>(),text=>Assert.True(Bounds(text,action).Right<=action.ActualWidth+0.5&&Bounds(text,action).Bottom<=action.ActualHeight+0.5,
                $"\"{text.Text}\" reaches {Bounds(text,action).Right:0}, {Bounds(text,action).Bottom:0} in a button of {action.ActualWidth:0}×{action.ActualHeight:0}."));
        Assert.Empty(main.InputHints);

        // G6 (2026-12-09): the unit New gives a document is chosen beside it, and a saved document can be the start of a new one.
        var unit=Tree(page).OfType<ComboBox>().Single(c=>Id(c)=="StartPageNewUnit");
        Assert.True(unit.IsVisible&&unit.ActualWidth>40);Assert.Equal("mm",((Cadoryx.ViewModels.Settings.DocumentUnitOption)unit.SelectedItem).Label);
        unit.SelectedItem=main.NewDocumentUnitOptions.Single(o=>o.Unit==Cadoryx.Db.LengthUnit.Inch);
        Assert.Equal((int)Cadoryx.Db.LengthUnit.Inch,main.ApplicationSettings.General.NewDocumentUnit);
        var fromTemplate=Tree(page).OfType<Button>().Single(b=>Id(b)=="StartPageNewFromTemplate");
        Assert.Same(main.NewFromTemplateCommand,fromTemplate.Command);Assert.True(fromTemplate.IsVisible&&fromTemplate.IsEnabled);
        Assert.Contains(Strings.NewFromTemplate,Texts());

        // "New document" opens one: the page goes and the 3D view comes.
        var create=Tree(page).OfType<Button>().Single(b=>Id(b)=="StartPageNew");var open=Tree(page).OfType<Button>().Single(b=>Id(b)=="StartPageOpen");
        Assert.Same(main.NewCommand,create.Command);Assert.Same(main.OpenFileCommand,open.Command);Assert.True(create.IsEnabled&&open.IsEnabled);
        create.Command.Execute(create.CommandParameter);
        await Until(()=>main.ActiveDocument is not null,()=>"New document did not open one.");var host=await Ready(window);await HiddenDesktop.Settle(200);
        Assert.False(page.IsVisible);Assert.True(host.IsVisible);Assert.Single(main.Documents);
        Assert.Equal(Cadoryx.Db.LengthUnit.Inch,main.ActiveDocument!.Session.Snapshot.Settings.DisplayUnit);

        // Saved, it is a recent file. With every document closed the page is back and lists it by name and folder.
        var storage=(Cadoryx.Kernel.Abstractions.IDocumentStorage)provider.GetService(typeof(Cadoryx.Kernel.Abstractions.IDocumentStorage))!;
        var folder=Path.Combine(Path.GetTempPath(),"cadoryx-start-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            var path=Path.Combine(folder,"bracket.cadoryx");
            await main.ActiveDocument!.Session.SaveAsync(storage,path);main.Recent.Add(path);
            Assert.True(await main.CloseAllAsync());await HiddenDesktop.Settle(300);
            Assert.Empty(main.Documents);Assert.True(page.IsVisible);Assert.DoesNotContain(Tree(window).OfType<OcctViewportHost>(),h=>h.IsVisible);
            texts=Texts();Assert.Contains("bracket.cadoryx",texts);Assert.Contains(folder,texts);Assert.DoesNotContain("还没有打开或保存过文件。",texts);
            var recent=Tree(page).OfType<Button>().Single(b=>b.CommandParameter is RecentFile);
            Assert.Same(main.OpenRecentCommand,recent.Command);Assert.Equal(path,recent.ToolTip);Assert.True(recent.IsEnabled);
            // A click on it opens the file.
            recent.Command.Execute(recent.CommandParameter);
            await Until(()=>main.ActiveDocument is not null,()=>"The recent file did not open: "+main.StatusText);await HiddenDesktop.Settle(300);
            Assert.False(page.IsVisible);Assert.Equal(path,main.ActiveDocument!.Session.FilePath);

            // A recent file that is gone is taken off the list, and the status bar says so; the page stays.
            Assert.True(await main.CloseAllAsync());await HiddenDesktop.Settle(300);
            File.Delete(path);
            recent=Tree(page).OfType<Button>().Single(b=>b.CommandParameter is RecentFile);recent.Command.Execute(recent.CommandParameter);await HiddenDesktop.Settle(200);
            Assert.Empty(main.Recent.Items);Assert.True(page.IsVisible);Assert.Contains("还没有打开或保存过文件。",Texts());
            Assert.Equal(string.Format(Strings.RecentFileMissingFormat,path),main.StatusText);
        }
        finally{try{Directory.Delete(folder,true);}catch(IOException){}}

        // The switch on the page is the setting, saved at once; the settings window has the same switch.
        var show=Tree(page).OfType<CheckBox>().Single(c=>Id(c)=="StartPageShowAtStart");
        Assert.True(show.IsChecked);Assert.Equal("启动时显示开始页",show.Content);
        show.IsChecked=false;await HiddenDesktop.Settle(80);
        var store=(IApplicationSettingsStore)provider.GetService(typeof(IApplicationSettingsStore))!;
        Assert.False(main.ShowStartPage);Assert.False(store.Load().General.ShowStartPage);
        // The page is still there: with no document open there is nothing else to show.
        Assert.True(page.IsVisible);
        show.IsChecked=true;await HiddenDesktop.Settle(80);Assert.True(store.Load().General.ShowStartPage);
    });
}
