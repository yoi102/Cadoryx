using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, from the user's look at the panels ("这建模参数的、平时不应该显示东西吧…也应该显示在属性的那个View吧"; "布尔运算的、应该
/// 选中多个后右键菜单点击按钮吧"; "应该弄个可以开关选中后显示移动用的Gizmo吧，按钮可以放在MainStatusBarView那里吧"; "悬停高亮也可以放在
/// MainStatusBarView吧、而不是右键菜单"): where the XAML puts these things.
/// </summary>
public sealed class PanelXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly XNamespace Design="http://schemas.microsoft.com/expression/blend/2008";
    private static readonly XNamespace Toolboxes="clr-namespace:Cadoryx.wpf.Views.Toolboxes";
    private static string Path(string relative,[CallerFilePath] string source="")=>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(source)!,"..","Cadoryx.wpf",relative);
    private static XDocument Xaml(string relative)=>XDocument.Load(Path(relative));
    private static string? Id(XElement element)=>(string?)element.Attribute(XName.Get("AutomationProperties.AutomationId"));
    private static string? Name(XElement element)=>(string?)element.Attribute(X+"Name");

    [Fact]
    public void TheModelingValuesAreTheTopOfThePropertiesPanelAndHaveNoPanelOfTheirOwn()
    {
        // No dock template, no view model and no registration of a modeling panel are left.
        Assert.DoesNotContain("ModelingToolboxViewModel",File.ReadAllText(Path("MainWindow.xaml")));
        Assert.DoesNotContain("ModelingToolboxViewModel",File.ReadAllText(Path("App.xaml.cs")));
        Assert.False(File.Exists(Path(System.IO.Path.Combine("..","Cadoryx.ViewModels","Toolboxes","ModelingToolboxViewModel.cs"))));

        var properties=Xaml(System.IO.Path.Combine("Views","Toolboxes","PropertiesToolboxView.xaml"));
        var panel=Assert.Single(properties.Root!.Descendants(Presentation+"ScrollViewer")).Elements(Presentation+"StackPanel").Single();
        // Three things take the panel in turn, in this order from the top, each shown by one switch of the view model.
        var parts=panel.Elements().ToList();
        Assert.Equal(new[]{"ModelingParameters","BooleanPending","SelectionProperties"},parts.Select(Name));
        Assert.Equal(Toolboxes+"ModelingToolboxView",parts[0].Name);
        Assert.Equal(new[]{"IsModeling","IsBooleanPending","ShowsSelection"},
            parts.Select(p=>((string)p.Attribute("Visibility")!).Split(',')[0]["{Binding ".Length..]));
        Assert.All(parts,p=>Assert.Contains("NotCollapsedInstance",(string)p.Attribute("Visibility")!));
        // Everything the selection shows is inside its part: nothing of it is left when nothing is selected.
        Assert.Equal(2,parts[2].Descendants().Count(e=>e.Name.LocalName is "InstancePlacementView" or "AssemblyConstraintsView"));
        Assert.DoesNotContain("NoSelectionHint",File.ReadAllText(Path(System.IO.Path.Combine("Views","Toolboxes","PropertiesToolboxView.xaml"))));
        // The pending union, difference or intersection: what it is, and the two buttons.
        Assert.Equal("{Binding BooleanPendingText}",(string?)parts[1].Elements(Presentation+"TextBlock").Single().Attribute("Text"));
        var buttons=parts[1].Descendants(Presentation+"Button").ToList();
        Assert.Equal(new[]{"{Binding Document.ConfirmCommand}","{Binding Document.CancelCommand}"},buttons.Select(b=>(string?)b.Attribute("Command")));

        var modeling=Xaml(System.IO.Path.Combine("Views","Toolboxes","ModelingToolboxView.xaml"));
        Assert.Contains("PropertiesToolboxViewModel",(string)modeling.Root!.Attribute(Design+"DataContext")!);
        // It scrolls with the panel it is part of, and begins with the name of the tool or of the feature being edited.
        Assert.Empty(modeling.Root.Elements(Presentation+"ScrollViewer"));
        var form=Assert.Single(modeling.Root.Elements(Presentation+"StackPanel"));
        var title=form.Elements().First(e=>e.Name.LocalName!="StackPanel.Style");
        Assert.Equal("ModelingTitleText",Name(title));Assert.Equal("{Binding Document.ModelingTitle}",(string?)title.Attribute("Text"));
        // The tool is chosen on the ribbon; union, difference and intersection are on the ribbon and in the view's menu.
        Assert.DoesNotContain(modeling.Descendants(),e=>Name(e) is "ModelingToolInput" or "ModelingDrawButton");
        string text=File.ReadAllText(Path(System.IO.Path.Combine("Views","Toolboxes","ModelingToolboxView.xaml")));
        Assert.DoesNotContain("BooleanPreviewCommand",text);Assert.DoesNotContain("LangKeys.BooleanOperations",text);
        Assert.Equal(new[]{"ModelingPreviewButton","ModelingConfirmButton","ModelingCancelButton"},
            modeling.Descendants(Presentation+"Button").Select(Name).Where(n=>n is not null&&n.StartsWith("Modeling",StringComparison.Ordinal)));
    }

    [Fact]
    public void TheViewsMenuHasTheBooleanOperationsAndTheStatusBarHasTheHoverHighlightAndTheMoveGizmo()
    {
        var pane=Xaml(System.IO.Path.Combine("Views","ViewportPane.xaml"));
        var menu=Assert.Single(pane.Descendants(Presentation+"ContextMenu"));
        // The menu's context is set in code to the document's review; the designer and the binding check are told so.
        Assert.Contains("DocumentReviewViewModel",(string)menu.Attribute(Design+"DataContext")!);
        Assert.DoesNotContain(menu.Descendants(Presentation+"MenuItem"),m=>Id(m)=="ViewportHighlightWhileHover"||((string?)m.Attribute("IsChecked"))?.Contains("HighlightWhileHover")==true);
        var boolean=Assert.Single(menu.Elements(Presentation+"MenuItem"),m=>Id(m)=="ViewportBoolean");
        Assert.Equal("Boolean",(string?)boolean.Attribute("Tag"));
        var operations=boolean.Elements(Presentation+"MenuItem").ToList();
        Assert.Equal(new[]{"Boolean:Fuse","Boolean:Cut","Boolean:Common"},operations.Select(m=>(string?)m.Attribute("Tag")));
        Assert.Equal(new[]{"ViewportBooleanUnion","ViewportBooleanDifference","ViewportBooleanIntersection"},operations.Select(Id));
        Assert.All(operations,m=>{Assert.Equal("OnBooleanClicked",(string?)m.Attribute("Click"));Assert.NotNull(m.Attribute("ToolTip"));});
        // It stands with the other things done to bodies, before "Move or copy body".
        Assert.Equal("BodyEdit:Move",(string?)boolean.ElementsAfterSelf(Presentation+"MenuItem").First().Attribute("Tag"));

        var bar=Xaml(System.IO.Path.Combine("Views","MainStatusBarView.xaml"));
        var toggles=Assert.Single(bar.Descendants(Presentation+"StackPanel"),p=>Name(p)=="PointerToggles").Elements(Presentation+"ToggleButton").ToList();
        Assert.Equal(new[]{"HoverHighlightInput","MoveGizmoInput"},toggles.Select(Name));
        Assert.Equal(new[]{"StatusHoverHighlight","StatusMoveGizmo"},toggles.Select(Id));
        // The view model has the state: the button shows it and asks for the change.
        Assert.Equal(new[]{"{Binding HoverHighlight, Mode=OneWay}","{Binding ShowMoveGizmo, Mode=OneWay}"},toggles.Select(t=>(string?)t.Attribute("IsChecked")));
        Assert.Equal(new[]{"{Binding ToggleHoverHighlightCommand}","{Binding ToggleMoveGizmoCommand}"},toggles.Select(t=>(string?)t.Attribute("Command")));
        Assert.Equal(new[]{"{I18N {x:Static r:LangKeys.HighlightWhileHover}}","{I18N {x:Static r:LangKeys.MoveGizmoToggle}}"},toggles.Select(t=>(string?)t.Attribute("ToolTip")));
        // With the other things that belong to the open document: after the selection level, before the unit.
        var document=Assert.Single(bar.Descendants(Presentation+"StackPanel"),p=>Name(p)=="DocumentStatus");
        var order=document.Elements().Select(Name).Where(n=>n is not null).ToList();
        Assert.True(order.IndexOf("SelectionLevelInputs")<order.IndexOf("PointerToggles")&&order.IndexOf("PointerToggles")<order.IndexOf("DisplayUnitText"),string.Join(", ",order));
    }
}
