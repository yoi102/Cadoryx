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
        // 2026-12-16: the message and the hints share the free width; the panel hears of every other message.
        var shared=hints.Parent!;Assert.Equal("MessageAndHintsPanel",shared.Name.LocalName);Assert.Equal("{Binding StatusText}",(string?)shared.Attribute("Message"));
        Assert.Equal(2,shared.Elements().Count());Assert.Same(hints,shared.Elements().Last());
        var message=Assert.Single(shared.Elements().First().Descendants(Presentation+"TextBlock"));
        Assert.Equal("{Binding StatusText}",(string?)message.Attribute("Text"));Assert.Equal("{Binding StatusText}",(string?)message.Attribute("ToolTip"));
        Assert.Equal("CharacterEllipsis",(string?)message.Attribute("TextTrimming"));
        // One row: what does not fit is cut off whole, not squeezed, and the hints never take the keyboard.
        Assert.Equal("True",(string?)hints.Attribute("ClipToBounds"));Assert.Equal("False",(string?)hints.Attribute("Focusable"));
        Assert.Single(hints.Descendants(),e=>e.Name.LocalName=="HintRow");
        var texts=hints.Descendants(Presentation+"TextBlock").Select(t=>(string?)t.Attribute("Text")).ToList();
        Assert.Equal(new[]{"{Binding Keys}","{Binding Action}"},texts);
        var document=Assert.Single(bar.Descendants(Presentation+"StackPanel"),p=>(string?)p.Attribute(XName.Get("Name","http://schemas.microsoft.com/winfx/2006/xaml"))=="DocumentStatus");
        Assert.Equal("1",(string?)document.Attribute(XName.Get("Grid.Column")));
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

    /// <summary>Fifth batch: the display group opens the menu of the visual effects, two switches and the four lights.</summary>
    [Fact]
    public void TheDisplayGroupOffersShadowsTheGroundAndTheLights()
    {
        var ribbon=Xaml(Path.Combine("Views","MainRibbonView.xaml"));
        var button=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>Id(b)=="VisualEffectsMenuButton");
        // It opens its menu and runs no command of its own; it sits in the display group, after the X-ray display.
        Assert.Null(button.Attribute("Command"));Assert.Equal("OnMeasureMenuClicked",(string?)button.Attribute("Click"));
        Assert.Equal("{I18N {x:Static r:LangKeys.VisualEffectsHint}}",(string?)button.Attribute("ToolTip"));
        Assert.Contains(button.ElementsBeforeSelf(Presentation+"CheckBox"),c=>Id(c)=="DisplayXRay");
        var all=button.Descendants(Presentation+"MenuItem").ToList();var items=all.Take(6).ToList();
        // After the lights: the bounding box of the selection, a switch like the first two.
        Assert.Equal(7,all.Count);Assert.Equal("VisualEffectsSelectionBounds",Id(all[6]));Assert.Equal("{Binding ToggleSelectionBoundsCommand}",(string?)all[6].Attribute("Command"));
        Assert.Equal("{Binding ShowSelectionBounds,Mode=OneWay}",(string?)all[6].Attribute("IsChecked"));
        Assert.Equal(new[]{"{Binding ToggleShadowsCommand}","{Binding ToggleGroundCommand}","{Binding SetLightingCommand}","{Binding SetLightingCommand}",
            "{Binding SetLightingCommand}","{Binding SetLightingCommand}"},items.Select(i=>(string?)i.Attribute("Command")));
        Assert.Equal(new[]{"ShowShadows","ShowGround","LightingHeadlight","LightingSunLeft","LightingSunRight","LightingSunTop"},
            items.Select(i=>((string?)i.Attribute("Header"))!.Replace("{I18N {x:Static r:LangKeys.","").TrimEnd('}')));
        Assert.Equal(new[]{"Headlight","SunLeft","SunRight","SunTop"},items.Skip(2).Select(i=>(string?)i.Attribute("CommandParameter")));
        // Every entry shows its state and only reads it: the commands change the settings.
        Assert.All(items,i=>{Assert.Equal("True",(string?)i.Attribute("IsCheckable"));Assert.Contains("Mode=OneWay",(string?)i.Attribute("IsChecked"));});
        Assert.Equal("{Binding ShowShadows,Mode=OneWay}",(string?)items[0].Attribute("IsChecked"));Assert.Equal("{Binding ShowGround,Mode=OneWay}",(string?)items[1].Attribute("IsChecked"));
        Assert.All(items.Skip(2),i=>Assert.EndsWith("ConverterParameter="+(string?)i.Attribute("CommandParameter")+"}",(string?)i.Attribute("IsChecked")));
    }

    /// <summary>
    /// The second look at FreeCAD and Blender: the "more views" menu also shows the opposite side, turns the picture by a quarter and
    /// remembers a view, each with the key the viewport answers; "Invert" stands beside "Select all" with the window's Ctrl+I.
    /// </summary>
    [Fact]
    public void TheMoreViewsMenuAndTheInvertButtonNameTheirKeys()
    {
        var ribbon=Xaml(Path.Combine("Views","MainRibbonView.xaml"));
        var more=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>Id(b)=="AxonometricMenuButton");
        var items=more.Descendants(Presentation+"MenuItem").ToList();
        // 2026-12-06: the six sides stand before the four corners and FreeCAD's two views.
        Assert.Equal(new[]{"SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","SetViewCommand","AlignViewCommand","OppositeViewCommand","RollViewCommand","RollViewCommand","StoreViewCommand","RecallViewCommand","ToggleTurntableCommand"},
            items.Select(i=>((string?)i.Attribute("Command"))!.Replace("{Binding ","").TrimEnd('}')));
        Assert.Equal(new[]{null,"Num 9","Shift+←","Shift+→","Shift+End","End"},items.Skip(12).Take(6).Select(i=>(string?)i.Attribute("InputGestureText")));
        Assert.Equal(new[]{"Dimetric","Trimetric"},items.Skip(10).Take(2).Select(i=>(string?)i.Attribute("CommandParameter")));
        Assert.Equal("{Binding ActiveDocument.IsTurntable,Mode=OneWay,FallbackValue=False}",(string?)items[^1].Attribute("IsChecked"));
        Assert.Equal(new[]{"Left","Right"},items.Where(i=>(string?)i.Attribute("Command")=="{Binding RollViewCommand}").Select(i=>(string?)i.Attribute("CommandParameter")));
        Assert.Equal(new[]{"Dimetric","Trimetric","AlignView","ViewOpposite","ViewRollLeft","ViewRollRight","WorkingViewStore","WorkingViewRecall","Turntable"},
            items.Skip(10).Select(i=>((string?)i.Attribute("Header"))!.Replace("{I18N {x:Static r:LangKeys.","").TrimEnd('}')));

        // Facing a plane is in the viewport's own menu too, by the review's picking command.
        var face=Assert.Single(Xaml(Path.Combine("Views","ViewportPane.xaml")).Descendants(Presentation+"MenuItem"),m=>Id(m)=="ViewportAlignView");
        Assert.Equal("{Binding StartViewportMeasurementCommand}",(string?)face.Attribute("Command"));Assert.Equal("AlignView",(string?)face.Attribute("CommandParameter"));
        Assert.Equal("{I18N {x:Static r:LangKeys.AlignView}}",(string?)face.Attribute("Header"));

        var invert=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>Id(b)=="InvertSelection");
        Assert.Equal("{Binding InvertSelectionCommand}",(string?)invert.Attribute("Command"));
        Assert.Equal("Ctrl+I",(string?)invert.Attributes().Single(a=>a.Name.LocalName=="ShortcutHint.Gesture"));
        Assert.Contains(invert.ElementsBeforeSelf(Presentation+"Button"),b=>Id(b)=="SelectAllBodies");
        var window=Xaml("MainWindow.xaml");
        var binding=Assert.Single(window.Descendants(Presentation+"KeyBinding"),k=>(string?)k.Attribute("Command")=="{Binding InvertSelectionCommand}");
        Assert.Equal("I",(string?)binding.Attribute("Key"));Assert.Equal("Control",(string?)binding.Attribute("Modifiers"));
    }

    /// <summary>The rest of the second look: the viewport's menu duplicates the selection, with Blender's key.</summary>
    [Fact]
    public void TheViewportMenuDuplicatesTheSelection()
    {
        var menu=Xaml(Path.Combine("Views","ViewportPane.xaml"));
        var item=Assert.Single(menu.Descendants(Presentation+"MenuItem"),m=>Id(m)=="ViewportDuplicate");
        Assert.Equal("{I18N {x:Static r:LangKeys.DuplicateBodies}}",(string?)item.Attribute("Header"));
        Assert.Equal("Shift+D",(string?)item.Attribute("InputGestureText"));Assert.Equal("OnDuplicateClicked",(string?)item.Attribute("Click"));
        Assert.Equal("DuplicateBodies",(string?)item.Attribute("Tag"));
    }

    /// <summary>The selection before and after: in the viewport's menu, and Alt+Left and Alt+Right in the window.</summary>
    [Fact]
    public void TheSelectionBeforeAndAfterHaveTheirMenuEntriesAndKeys()
    {
        var menu=Xaml(Path.Combine("Views","ViewportPane.xaml")).Descendants(Presentation+"MenuItem").ToList();
        var back=Assert.Single(menu,m=>Id(m)=="ViewportSelectionBack");var forward=Assert.Single(menu,m=>Id(m)=="ViewportSelectionForward");
        Assert.Equal("Alt+←",(string?)back.Attribute("InputGestureText"));Assert.Equal("Alt+→",(string?)forward.Attribute("InputGestureText"));
        Assert.Equal("SelectionBack",(string?)back.Attribute("Tag"));Assert.Equal("SelectionForward",(string?)forward.Attribute("Tag"));
        Assert.All(new[]{back,forward},m=>Assert.Equal("OnSelectionHistoryClicked",(string?)m.Attribute("Click")));
        var bindings=Xaml("MainWindow.xaml").Descendants(Presentation+"KeyBinding").ToList();
        var left=Assert.Single(bindings,k=>(string?)k.Attribute("Command")=="{Binding SelectionBackCommand}");
        var right=Assert.Single(bindings,k=>(string?)k.Attribute("Command")=="{Binding SelectionForwardCommand}");
        Assert.Equal("Left",(string?)left.Attribute("Key"));Assert.Equal("Alt",(string?)left.Attribute("Modifiers"));
        Assert.Equal("Right",(string?)right.Attribute("Key"));Assert.Equal("Alt",(string?)right.Attribute("Modifiers"));
    }

    /// <summary>FreeCAD's "Hide all objects", "Toggle all objects" and "Toggle transparency" in the viewport's menu, by the review's commands.</summary>
    [Theory][InlineData("ViewportHideAll","HideAllCommand","ReviewHideAll")][InlineData("ViewportInvertVisibility","InvertVisibilityCommand","ReviewInvertVisibility")]
    [InlineData("ViewportSeeThrough","ToggleSeeThroughCommand","ReviewSeeThrough")][InlineData("ViewportClearSeeThrough","ClearSeeThroughCommand","ReviewClearSeeThrough")]
    public void TheViewportMenuHidesAllSwapsAndTogglesSeeThrough(string id,string command,string text)
    {
        var item=Assert.Single(Xaml(Path.Combine("Views","ViewportPane.xaml")).Descendants(Presentation+"MenuItem"),m=>Id(m)==id);
        Assert.Equal("{Binding "+command+"}",(string?)item.Attribute("Command"));
        Assert.Equal("{I18N {x:Static r:LangKeys."+text+"}}",(string?)item.Attribute("Header"));
    }
}
