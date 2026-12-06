using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04 (user: "软件打开时候应该是开始导航的…而不是直接一个空的3d的document"): the start page, where the main window puts it,
/// and its switch in the settings.
/// </summary>
public sealed class StartPageXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Views="clr-namespace:Cadoryx.wpf.Views";
    private static XDocument Xaml(string relative,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative));
    private static string? Id(XElement element)=>(string?)element.Attribute(XName.Get("AutomationProperties.AutomationId"));

    [Fact]
    public void TheMainWindowShowsTheStartPageInTheDocumentsPlaceWhileNoDocumentIsOpen()
    {
        var window=Xaml("MainWindow.xaml");
        var page=Assert.Single(window.Descendants(Views+"StartPageView"));
        // In the dock's row, after the dock, so that it is drawn over it; shown only by the view model's switch.
        Assert.Equal("1",(string?)page.Attribute("Grid.Row"));
        Assert.Contains(page.ElementsBeforeSelf(),e=>e.Name.LocalName=="ToggleDockingManager"&&(string?)e.Attribute("Grid.Row")=="1");
        Assert.Null(page.Attribute("Visibility"));
        var hidden=Assert.Single(page.Descendants(Presentation+"Setter"),s=>s.Parent!.Name.LocalName=="Style");
        Assert.Equal("Visibility",(string?)hidden.Attribute("Property"));Assert.Equal("Collapsed",(string?)hidden.Attribute("Value"));
        var trigger=Assert.Single(page.Descendants(Presentation+"DataTrigger"));
        Assert.Equal("{Binding IsStartPageVisible}",(string?)trigger.Attribute("Binding"));Assert.Equal("True",(string?)trigger.Attribute("Value"));
        Assert.Equal("Visible",(string?)Assert.Single(trigger.Elements(Presentation+"Setter")).Attribute("Value"));
    }

    [Fact]
    public void TheStartPageOffersANewDocumentAFileToOpenTheRecentFilesAndItsOwnSwitch()
    {
        var page=Xaml(Path.Combine("Views","StartPageView.xaml"));
        var buttons=page.Descendants(Presentation+"Button").ToList();
        Assert.Equal("{Binding NewCommand}",(string?)Assert.Single(buttons,b=>Id(b)=="StartPageNew").Attribute("Command"));
        Assert.Equal("{Binding OpenFileCommand}",(string?)Assert.Single(buttons,b=>Id(b)=="StartPageOpen").Attribute("Command"));
        Assert.Equal("{Binding OpenApplicationSettingsCommand}",(string?)Assert.Single(buttons,b=>Id(b)=="StartPageSettings").Attribute("Command"));
        Assert.Equal("Interaction",(string?)Assert.Single(buttons,b=>Id(b)=="StartPageSettings").Attribute("CommandParameter"));
        // The recent files: one button a file, which opens it; the path is its tooltip.
        var recent=Assert.Single(page.Descendants(Presentation+"ItemsControl"),i=>Id(i)=="StartPageRecent");
        Assert.Equal("{Binding Recent.Items}",(string?)recent.Attribute("ItemsSource"));
        var entry=Assert.Single(recent.Descendants(Presentation+"Button"));
        Assert.Contains("OpenRecentCommand",(string?)entry.Attribute("Command"));Assert.Equal("{Binding}",(string?)entry.Attribute("CommandParameter"));
        Assert.Equal("{Binding Path}",(string?)entry.Attribute("ToolTip"));
        Assert.Equal(new[]{"{Binding Name}","{Binding Folder}"},entry.Descendants(Presentation+"TextBlock").Select(t=>(string?)t.Attribute("Text")));
        // The words for an empty list show only while it is empty.
        var none=Assert.Single(page.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("Text")=="{I18N {x:Static r:LangKeys.StartPageNoRecent}}");
        Assert.Null(none.Attribute("Visibility"));
        Assert.Equal("{Binding Recent.Items.Count}",(string?)Assert.Single(none.Descendants(Presentation+"DataTrigger")).Attribute("Binding"));
        // The navigation of the chosen style, and the switch that is the setting.
        Assert.Equal("{Binding StartNavigationHints}",(string?)Assert.Single(page.Descendants(Presentation+"ItemsControl"),i=>Id(i)=="StartPageNavigation").Attribute("ItemsSource"));
        var show=Assert.Single(page.Descendants(Presentation+"CheckBox"));
        Assert.Equal("StartPageShowAtStart",Id(show));Assert.Equal("{Binding ShowStartPage}",(string?)show.Attribute("IsChecked"));
        // The hints of the two actions wrap inside their buttons.
        Assert.All(buttons.Where(b=>Id(b) is "StartPageNew" or "StartPageOpen"),b=>
        {
            Assert.Single(b.Elements(Presentation+"DockPanel"));
            Assert.Contains(b.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("TextWrapping")=="Wrap");
        });
    }

    [Fact]
    public void TheGeneralSettingsHaveTheSwitchOfTheStartPage()
    {
        var settings=Xaml(Path.Combine("Views","Settings","ApplicationSettingsView.xaml"));
        var show=Assert.Single(settings.Descendants(Presentation+"CheckBox"),c=>Id(c)=="ShowStartPage");
        Assert.Equal("{Binding ShowStartPage}",(string?)show.Attribute("IsChecked"));
        Assert.Equal("{I18N {x:Static r:LangKeys.ShowStartPage}}",(string?)show.Attribute("Content"));
        Assert.Equal("{I18N {x:Static r:LangKeys.ShowStartPageHint}}",(string?)show.Attribute("ToolTip"));
    }
}
