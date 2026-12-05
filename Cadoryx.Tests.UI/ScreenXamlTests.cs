using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (FreeCAD's "Fullscreen view" F11 and "Fullscreen" Alt+F11, Blender's Ctrl+Space and F3): where the XAML puts the
/// two screen modes and the search of the commands, and which keys the window gives them.
/// </summary>
public sealed class ScreenXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Path(string relative,[CallerFilePath] string source="")=>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative);
    private static XDocument Xaml(string relative)=>XDocument.Load(Path(relative));
    private static string? Id(XElement element)=>(string?)element.Attribute(XName.Get("AutomationProperties.AutomationId"));
    private static string? Name(XElement element)=>(string?)element.Attribute(X+"Name");
    private static string? Gesture(XElement element)=>(string?)element.Attributes().SingleOrDefault(a=>a.Name.LocalName=="ShortcutHint.Gesture");

    [Fact]
    public void TheWindowHasTheKeysOfTheTwoScreenModes()
    {
        var window=Xaml("MainWindow.xaml");
        var keys=window.Descendants(Presentation+"KeyBinding").Select(k=>((string?)k.Attribute("Modifiers"),(string)k.Attribute("Key")!,(string)k.Attribute("Command")!)).ToList();
        Assert.Contains((null,"F11","{Binding ToggleViewMaximizedCommand}"),keys);
        Assert.Contains(("Control","Space","{Binding ToggleViewMaximizedCommand}"),keys);
        Assert.Contains(("Alt","F11","{Binding ToggleFullScreenCommand}"),keys);
        // No key is given twice.
        Assert.Equal(keys.Count,keys.Select(k=>(k.Item1,k.Item2)).Distinct().Count());
        // F3 and Ctrl+Shift+P open the search; they are added in code, the search being the window's own.
        string code=File.ReadAllText(Path("MainWindow.xaml.cs"));
        Assert.Contains("Key.F3,System.Windows.Input.ModifierKeys.None",code);Assert.Contains("Key.P,System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Shift",code);
        // The status bar has a name: the search lists its commands too.
        Assert.Equal("MainStatusBar",Name(Assert.Single(window.Descendants(),e=>e.Name.LocalName=="MainStatusBarView")));
    }

    [Fact]
    public void TheRibbonAndTheStatusBarHaveTheTwoScreenModesAndTheRibbonTheSearch()
    {
        var ribbon=Xaml(System.IO.Path.Combine("Views","MainRibbonView.xaml"));
        var column=Assert.Single(ribbon.Descendants(Presentation+"StackPanel"),p=>Name(p)=="ScreenColumn").Elements().ToList();
        Assert.Equal(new[]{"MaximizeViewToggle","FullScreenToggle","SearchCommandsButton"},column.Select(Id));
        Assert.Equal(new[]{"F11","Alt+F11","F3"},column.Select(Gesture));
        Assert.Equal(new[]{"{Binding ToggleViewMaximizedCommand}","{Binding ToggleFullScreenCommand}",null},column.Select(c=>(string?)c.Attribute("Command")));
        Assert.Equal(new[]{"{Binding IsViewMaximized,Mode=OneWay}","{Binding IsFullScreen,Mode=OneWay}",null},column.Select(c=>(string?)c.Attribute("IsChecked")));
        Assert.Equal("OnSearchCommandsClicked",(string?)column[2].Attribute("Click"));
        // Each has a short name for the search and for screen readers, and a tooltip that says what it does and its key.
        Assert.Equal(new[]{"MaximizeView","FullScreen","SearchCommandsButton"},column.Select(c=>((string)c.Attribute(XName.Get("AutomationProperties.Name"))!).Split('.')[^1].TrimEnd('}')));
        Assert.Equal(new[]{"MaximizeViewHint","FullScreenHint","SearchCommandsHint"},column.Select(c=>((string)c.Attribute("ToolTip")!).Split('.')[^1].TrimEnd('}')));
        // With the other things of the window's layout, on the view tab.
        var group=column[0].Ancestors(Presentation+"HeaderedContentControl").First();
        Assert.Contains("LangKeys.RibbonLayout",(string)group.Attribute("Header")!);
        Assert.Contains(group.Descendants(),e=>Id(e)=="ResetWindowLayoutButton");

        var bar=Xaml(System.IO.Path.Combine("Views","MainStatusBarView.xaml"));
        var panel=Assert.Single(bar.Descendants(Presentation+"StackPanel"),p=>Name(p)=="ScreenToggles");
        var toggles=panel.Elements(Presentation+"ToggleButton").ToList();
        Assert.Equal(new[]{"ViewMaximizedInput","FullScreenInput"},toggles.Select(Name));
        Assert.Equal(new[]{"StatusMaximizeView","StatusFullScreen"},toggles.Select(Id));
        Assert.Equal(new[]{"{Binding IsViewMaximized, Mode=OneWay}","{Binding IsFullScreen, Mode=OneWay}"},toggles.Select(t=>(string?)t.Attribute("IsChecked")));
        Assert.Equal(new[]{"{Binding ToggleViewMaximizedCommand}","{Binding ToggleFullScreenCommand}"},toggles.Select(t=>(string?)t.Attribute("Command")));
        // Not among the things of the open document: they are in reach on the start page and with no document too.
        Assert.DoesNotContain(panel.Ancestors(),a=>Name(a)=="DocumentStatus");
        Assert.Equal("3",(string?)panel.Attribute("Grid.Column"));
        Assert.Equal(4,bar.Descendants(Presentation+"ColumnDefinition").Count());
    }

    [Theory]
    [InlineData("MaximizeViewHint","F11")][InlineData("MaximizeViewHint","Ctrl+Space")][InlineData("FullScreenHint","Alt+F11")]
    [InlineData("SearchCommandsHint","F3")][InlineData("ViewMaximizedStatus","F11")][InlineData("FullScreenOnStatus","Alt+F11")]
    public void TheTextsNameTheKeysInEveryLanguage(string key,string keys)
    {
        foreach(var file in new[]{"Strings.resx","Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var data=XDocument.Load(Path(System.IO.Path.Combine("..","Cadoryx.Lang","Strings",file))).Root!.Elements("data").Single(d=>(string?)d.Attribute("name")==key);
            Assert.Contains(keys,(string)data.Element("value")!);
        }
    }
}
