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
        // F3 and Ctrl+Shift+P open the search; they are in the table of the shortcuts only, the search being the window's own command.
        var search=Cadoryx.ViewModels.Services.Platform.Settings.WindowShortcuts.All.Where(s=>s.Command=="SearchCommands").Select(s=>s.DefaultKeys);
        Assert.Equal(new[]{"F3","Ctrl+Shift+P"},search);
        // The status bar has a name: the search lists its commands too.
        Assert.Equal("MainStatusBar",Name(Assert.Single(window.Descendants(),e=>e.Name.LocalName=="MainStatusBarView")));
    }

    [Fact]
    public void TheRibbonAndTheStatusBarHaveTheTwoScreenModesAndTheRibbonTheSearch()
    {
        var ribbon=Xaml(System.IO.Path.Combine("Views","MainRibbonView.xaml"));
        var column=Assert.Single(ribbon.Descendants(Presentation+"StackPanel"),p=>Name(p)=="ScreenColumn").Elements().ToList();
        // 2026-12-06 (user: "“视图”选项卡里和别处重复的按钮"): the two screen modes left the ribbon; they are on the status bar
        // (below) and on their keys. The search stays.
        Assert.Equal(new[]{"SearchCommandsButton"},column.Select(Id));
        Assert.Equal(new[]{"F3"},column.Select(Gesture));
        Assert.DoesNotContain(ribbon.Descendants(),e=>(string?)e.Attribute("Command") is "{Binding ToggleViewMaximizedCommand}" or "{Binding ToggleFullScreenCommand}");
        Assert.Equal("OnSearchCommandsClicked",(string?)column[0].Attribute("Click"));
        // It has a short name for the search and for screen readers, and a tooltip that says what it does and its key.
        Assert.Equal(new[]{"SearchCommandsButton"},column.Select(c=>((string)c.Attribute(XName.Get("AutomationProperties.Name"))!).Split('.')[^1].TrimEnd('}')));
        Assert.Equal(new[]{"SearchCommandsHint"},column.Select(c=>((string)c.Attribute("ToolTip")!).Split('.')[^1].TrimEnd('}')));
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
        // After the message with the key hints and the document's part.
        Assert.Equal("2",(string?)panel.Attribute("Grid.Column"));
        Assert.Equal(3,bar.Descendants(Presentation+"ColumnDefinition").Count());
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

    /// <summary>2026-12-05 (Blender's lasso and circle select): two switches beside Select all and Invert, each down while its outline is armed.</summary>
    [Fact]
    public void TheHomeTabHasTheLassoAndTheCircleSelection()
    {
        var ribbon=Xaml(System.IO.Path.Combine("Views","MainRibbonView.xaml"));
        var column=Assert.Single(ribbon.Descendants(Presentation+"StackPanel"),p=>Name(p)=="SelectShapeColumn").Elements(Presentation+"CheckBox").ToList();
        Assert.Equal(new[]{"LassoSelectToggle","CircleSelectToggle"},column.Select(Id));
        Assert.All(column,c=>Assert.Equal("{Binding SelectWithShapeCommand}",(string?)c.Attribute("Command")));
        Assert.Equal(new[]{"Lasso","Circle"},column.Select(c=>(string?)c.Attribute("CommandParameter")));
        Assert.Equal(new[]{"L","C"},column.Select(Gesture));
        // The switch shows the document's state and does not set it: the command does.
        Assert.All(column,c=>
        {
            string check=(string)c.Attribute("IsChecked")!;
            Assert.StartsWith("{Binding ActiveDocument.SelectionShape,Mode=OneWay,",check);Assert.Contains("ConverterParameter="+(string)c.Attribute("CommandParameter")!,check);Assert.Contains("FallbackValue=False",check);
        });
        Assert.Equal(new[]{"LassoSelect","CircleSelect"},column.Select(c=>((string)c.Attribute(XName.Get("AutomationProperties.Name"))!).Split('.')[^1].TrimEnd('}')));
        Assert.Equal(new[]{"LassoSelectHint","CircleSelectHint"},column.Select(c=>((string)c.Attribute("ToolTip")!).Split('.')[^1].TrimEnd('}')));
        // In the group of the selection commands, on the first tab.
        Assert.Equal("HomeTab",Name(column[0].Ancestors(Presentation+"TabItem").Single()));
        Assert.Contains(column[0].Ancestors(Presentation+"HeaderedContentControl").First().Descendants(),e=>Id(e)=="InvertSelection");
        // The 3D view passes C and L on through the shared NativeViewportWindow, and the pane runs the same command.
        string host=File.ReadAllText(Path(System.IO.Path.Combine("Controls","OcctViewportHost.cs")));Assert.Contains("NativeViewportWindow.IsViewKey",host);
        string nativeHost=File.ReadAllText(Path(System.IO.Path.Combine("..","Cadoryx.Rendering.Occt","NativeViewportWindow.cs")));Assert.Contains("or 0x43 or 0x4C",nativeHost);
        string pane=File.ReadAllText(Path(System.IO.Path.Combine("Views","ViewportPane.xaml.cs")));
        Assert.Contains("case 0x43:return Run(main.SelectWithShapeCommand,\"Circle\");",pane);Assert.Contains("case 0x4C:return Run(main.SelectWithShapeCommand,\"Lasso\");",pane);
    }

    [Theory]
    [InlineData("LassoSelectHint","（L）")][InlineData("CircleSelectHint","（C）")]
    public void TheSelectionHintsNameTheirKeys(string key,string keys)
    {
        var data=XDocument.Load(Path(System.IO.Path.Combine("..","Cadoryx.Lang","Strings","Strings.zh-CN.resx"))).Root!.Elements("data").Single(d=>(string?)d.Attribute("name")==key);
        Assert.Contains(keys,(string)data.Element("value")!);
    }

    /// <summary>2026-12-05 (Blender's walk navigation): a switch on the view tab, down while the walk lasts; Shift+F in the 3D view.</summary>
    [Fact]
    public void TheViewTabHasTheWalk()
    {
        var ribbon=Xaml(System.IO.Path.Combine("Views","MainRibbonView.xaml"));
        var walk=Assert.Single(ribbon.Descendants(Presentation+"CheckBox"),c=>Id(c)=="WalkViewToggle");
        Assert.Equal("WalkViewToggle",Id(walk));Assert.Equal("{Binding WalkViewCommand}",(string?)walk.Attribute("Command"));Assert.Equal("Shift+F",Gesture(walk));
        Assert.Equal("{Binding ActiveDocument.IsWalking,Mode=OneWay,FallbackValue=False}",(string?)walk.Attribute("IsChecked"));
        Assert.EndsWith("LangKeys.WalkView}}",(string)walk.Attribute(XName.Get("AutomationProperties.Name"))!);Assert.EndsWith("LangKeys.WalkViewHint}}",(string)walk.Attribute("ToolTip")!);
        Assert.Equal("ViewTab",Name(walk.Ancestors(Presentation+"TabItem").Single()));
        // Beside the zoom and the projection, which are about how the view is looked at too.
        Assert.Contains(walk.Ancestors(Presentation+"HeaderedContentControl").First().Descendants(),e=>Id(e)=="PerspectiveToggle");
        string host=File.ReadAllText(Path(System.IO.Path.Combine("Controls","OcctViewportHost.cs")));Assert.Contains("NativeViewportWindow.IsWalkKey",host);
        string nativeHost=File.ReadAllText(Path(System.IO.Path.Combine("..","Cadoryx.Rendering.Occt","NativeViewportWindow.cs")));Assert.Contains("IsWalkKey(int key, int modifiers) => modifiers == 1 && key == 0x46",nativeHost);
        string pane=File.ReadAllText(Path(System.IO.Path.Combine("Views","ViewportPane.xaml.cs")));Assert.Contains("case 0x46:return Run(main.WalkViewCommand);",pane);
        foreach(var file in new[]{"Strings.resx","Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var texts=XDocument.Load(Path(System.IO.Path.Combine("..","Cadoryx.Lang","Strings",file))).Root!.Elements("data").ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
            // The tooltip and the status bar name the keys of the walk.
            foreach(var keys in new[]{"W A S D","Shift+F","Enter","Esc"})Assert.Contains(keys,texts["WalkViewHint"]);
            foreach(var keys in new[]{"W A S D","Q/E","Enter","Esc"})Assert.Contains(keys,texts["WalkViewStatus"]);
        }
    }
}
