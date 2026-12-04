using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, the hand of FreeCAD and Blender (second batch): the navigation style is offered in the settings, the status bar has
/// a place for the mouse and key hints, and the viewport's menu names the keys that hide and show and offers "Select other".
/// </summary>
public sealed class ViewerReferenceXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static XDocument Xaml(string relative,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative));
    private static string? Id(XElement element)=>(string?)element.Attribute(XName.Get("AutomationProperties.AutomationId"));

    [Fact]
    public void TheInteractionSettingsOfferTheNavigationStyleAndSayWhatItsButtonsDo()
    {
        var page=Xaml(Path.Combine("Views","Settings","ApplicationSettingsView.xaml"));
        var combo=Assert.Single(page.Descendants(Presentation+"ComboBox"),c=>Id(c)=="NavigationStyleCombo");
        Assert.Equal("{Binding NavigationStyleOptions}",(string?)combo.Attribute("ItemsSource"));
        Assert.Equal("{Binding SelectedNavigationStyle}",(string?)combo.Attribute("SelectedItem"));
        Assert.Equal("DisplayName",(string?)combo.Attribute("DisplayMemberPath"));
        // The sentence of the chosen style, and the one that holds in every style.
        Assert.Single(page.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("Text")=="{Binding SelectedNavigationStyle.Hint}");
        Assert.Single(page.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("Text")=="{I18N {x:Static r:LangKeys.NavigationCommonHint}}");
    }

    [Fact]
    public void TheStatusBarShowsTheHintsBetweenTheMessageAndTheDocument()
    {
        var bar=Xaml(Path.Combine("Views","MainStatusBarView.xaml"));
        var hints=Assert.Single(bar.Descendants(Presentation+"ItemsControl"),i=>Id(i)=="InputHints");
        Assert.Equal("{Binding InputHints}",(string?)hints.Attribute("ItemsSource"));
        Assert.Equal("1",(string?)hints.Attribute(XName.Get("Grid.Column")));
        // One row: what does not fit is cut off whole, not squeezed, and the hints never take the keyboard.
        Assert.Equal("True",(string?)hints.Attribute("ClipToBounds"));Assert.Equal("False",(string?)hints.Attribute("Focusable"));
        Assert.Single(hints.Descendants(Presentation+"WrapPanel"));
        var texts=hints.Descendants(Presentation+"TextBlock").Select(t=>(string?)t.Attribute("Text")).ToList();
        Assert.Equal(new[]{"{Binding Keys}","{Binding Action}"},texts);
        var document=Assert.Single(bar.Descendants(Presentation+"StackPanel"),p=>(string?)p.Attribute(XName.Get("Name","http://schemas.microsoft.com/winfx/2006/xaml"))=="DocumentStatus");
        Assert.Equal("2",(string?)document.Attribute(XName.Get("Grid.Column")));
    }

    [Theory][InlineData("IsolateCommand","Shift+H")][InlineData("HideCommand","H")][InlineData("ShowAllCommand","Alt+H")]
    public void TheViewportMenuNamesTheKeysThatHideAndShow(string command,string gesture)
    {
        var menu=Xaml(Path.Combine("Views","ViewportPane.xaml"));
        var item=Assert.Single(menu.Descendants(Presentation+"MenuItem"),m=>(string?)m.Attribute("Command")=="{Binding "+command+"}");
        Assert.Equal(gesture,(string?)item.Attribute("InputGestureText"));
    }

    [Fact]
    public void TheViewportMenuOffersSelectOther()
    {
        var menu=Xaml(Path.Combine("Views","ViewportPane.xaml"));
        var item=Assert.Single(menu.Descendants(Presentation+"MenuItem"),m=>(string?)m.Attribute("Tag")=="SelectOther");
        Assert.Equal("{I18N {x:Static r:LangKeys.SelectOther}}",(string?)item.Attribute("Header"));
        Assert.Equal("ViewportSelectOther",Id(item));
    }

    /// <summary>Fourth batch: the move and the turn steered from the keyboard are in the menu too, with their keys, after the gizmo's modes.</summary>
    [Theory][InlineData("KeyedMove","KeyedMoveMenu","G","ViewportKeyedMove")][InlineData("KeyedTurn","KeyedTurnMenu","R","ViewportKeyedTurn")]
    public void TheViewportMenuOffersTheKeyedMoveAndTurnWithTheirKeys(string tag,string text,string gesture,string id)
    {
        var menu=Xaml(Path.Combine("Views","ViewportPane.xaml"));
        var items=menu.Descendants(Presentation+"MenuItem").ToList();
        var item=Assert.Single(items,m=>(string?)m.Attribute("Tag")==tag);
        Assert.Equal("{I18N {x:Static r:LangKeys."+text+"}}",(string?)item.Attribute("Header"));
        Assert.Equal(gesture,(string?)item.Attribute("InputGestureText"));Assert.Equal(id,Id(item));
        Assert.Equal("OnKeyedMenuClicked",(string?)item.Attribute("Click"));
        Assert.True(items.IndexOf(item)>items.FindIndex(m=>(string?)m.Attribute("Tag")=="GizmoScale"));
    }
}
