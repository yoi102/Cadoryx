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
    private static readonly XNamespace Views="clr-namespace:Cadoryx.wpf.Views";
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
        // Two things take the panel in turn, in this order from the top, each shown by one switch of the view model. Between them since
        // 2026-12-09: the selected mate's options and what Insert component inserts, each shown by its own view model while it applies. Since 2026-12-09 too:
        // the references and values of Plane, Axis and Point (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), while the tool runs. Since 2026-12-10: the fixed face and values of Convert to Sheet Metal,
        // those of Sketched bend and the edges and values of Edge flange (step 4), while they run.
        var all=panel.Elements().ToList();
        Assert.Equal(new[]{"ModelingParameters","MateOptions","ComponentInsertion","DatumTool","SheetMetalConversionTool","SketchedBendTool","EdgeFlangeTool","SelectionProperties"},all.Select(Name));
        Assert.Equal(Views+"AssemblyMateOptionsView",all[1].Name);Assert.Equal(Views+"ComponentInsertionView",all[2].Name);Assert.Equal(Views+"DatumToolView",all[3].Name);Assert.Equal(Views+"SheetMetalConversionToolView",all[4].Name);
        Assert.Equal(Views+"SketchedBendToolView",all[5].Name);Assert.Equal(Views+"EdgeFlangeToolView",all[6].Name);
        Assert.Equal(new[]{"{Binding MateOptions}","{Binding ComponentInsertion}","{Binding DatumTool}","{Binding SheetMetalConversionTool}","{Binding SketchedBend}","{Binding EdgeFlangeTool}"},all.Skip(1).Take(6).Select(p=>(string?)p.Attribute("DataContext")));
        var parts=new List<XElement>{all[0],all[7]};
        Assert.Equal(Toolboxes+"ModelingToolboxView",parts[0].Name);
        Assert.Equal(new[]{"IsModeling","ShowsSelection"},
            parts.Select(p=>((string)p.Attribute("Visibility")!).Split(',')[0]["{Binding ".Length..]));
        Assert.All(parts,p=>Assert.Contains("NotCollapsedInstance",(string)p.Attribute("Visibility")!));
        // Everything the selection shows is inside its part: nothing of it is left when nothing is selected.
        Assert.Equal(2,parts[1].Descendants().Count(e=>e.Name.LocalName is "InstancePlacementView" or "AssemblyConstraintsView"));
        string panelText=File.ReadAllText(Path(System.IO.Path.Combine("Views","Toolboxes","PropertiesToolboxView.xaml")));
        Assert.DoesNotContain("NoSelectionHint",panelText);
        // 2026-12-05 (user: "布尔运算的、也不需要这个确认吧"): a union, difference or intersection is done at once. The panel has no
        // part where its preview waits, and nothing in it confirms or cancels.
        Assert.DoesNotContain(properties.Descendants(),e=>Name(e) is "BooleanPending" or "BooleanPendingTitle" or "BooleanConfirmButton" or "BooleanCancelButton");
        Assert.DoesNotContain("ConfirmCommand",panelText);Assert.DoesNotContain("CancelCommand",panelText);Assert.DoesNotContain("BooleanPending",panelText.Replace("intersection waited here","",StringComparison.Ordinal));
        Assert.DoesNotContain("Boolean,",File.ReadAllText(Path(System.IO.Path.Combine("..","Cadoryx.ViewModels","CadModelingMode.cs"))));
        Assert.Contains("doc.CombineBodiesCommand.ExecuteAsync(operation)",File.ReadAllText(Path(System.IO.Path.Combine("..","Cadoryx.ViewModels","MainWindowViewModel.cs"))));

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
        // 2026-12-05 (user, of the three buttons and the line under them: "不要这些吧、都没用的"): no Calculate preview, Confirm and
        // Cancel buttons and no status line. Nothing in the form runs these commands; its code previews a changed value by itself
        // and gives Enter and Esc their meaning.
        Assert.DoesNotContain(modeling.Descendants(),e=>Name(e) is "ModelingPreviewButton" or "ModelingConfirmButton" or "ModelingCancelButton" or "ModelingStatusText");
        Assert.DoesNotContain("Document.PreviewCommand",text);Assert.DoesNotContain("Document.ConfirmCommand",text);Assert.DoesNotContain("Document.CancelCommand",text);
        Assert.DoesNotContain("Document.ToolStatus",text);Assert.DoesNotContain("LangKeys.CalculatePreview",text);
        string code=File.ReadAllText(Path(System.IO.Path.Combine("Views","Toolboxes","ModelingToolboxView.xaml.cs")));
        Assert.Contains("document.PreviewChangedValuesAsync()",code);Assert.Contains("document.ApplyToolCommand.Execute(null)",code);Assert.Contains("document.CancelCommand.Execute(null)",code);
        // P12 (2026-12-09): each box of a driving value tells its slot a formula typed in it, which keeps the value linked to the parameters
        // it names (Cadoryx.Tests.Avalonia AParameterTypedInTheToolFormStaysLinkedToIt types one).
        foreach(var (box,slot) in new[]{("ModelingSizeXInput","SizeXLink"),("ModelingSizeYInput","SizeYLink"),("ModelingSizeZInput","SizeZLink"),
            ("ModelingSizeWInput","SizeWLink"),("ExtrusionBackwardInput","ExtrusionBackwardLink"),("RevolveAngleInput","AngleLink")})
            Assert.Equal("{Binding Document."+slot+"}",(string?)modeling.Descendants().Single(e=>Name(e)==box).Attribute(XName.Get("NumberBoxExpressions.Link","clr-namespace:Cadoryx.wpf.Controls")));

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
        // It stands with the other things done to bodies, before the submenu of the body tools (2026-12-06: six rows of the menu before).
        var tools=boolean.ElementsAfterSelf(Presentation+"MenuItem").First();
        Assert.Equal("BodyEdit",(string?)tools.Attribute("Tag"));Assert.Equal("ViewportBodyEdit",Id(tools));
        Assert.Equal(new[]{"BodyEdit:Move","BodyEdit:Scale","BodyEdit:Split","BodyEdit:Thicken","BodyEdit:CurvePattern","BodyEdit:Rib"},tools.Elements(Presentation+"MenuItem").Select(m=>(string?)m.Attribute("Tag")));
        Assert.DoesNotContain(menu.Elements(Presentation+"MenuItem"),m=>((string?)m.Attribute("Tag")??"").StartsWith("BodyEdit:",StringComparison.Ordinal));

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
