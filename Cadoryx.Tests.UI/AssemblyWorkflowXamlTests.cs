using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-09, the assembly part of the comparison with other CAD (A1–A3): Insert component and Mate side by side on the Assembly tab of both
/// interfaces; the selected mate's options and the insertion's choices in the Properties panel, without buttons to confirm or cancel;
/// the mates' rows of the model tree with their own icons in the Avalonia table of icons.
/// </summary>
public sealed class AssemblyWorkflowXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Avalonia="https://github.com/avaloniaui";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static XDocument Wpf(string relative)=>XDocument.Load(Source(Path.Combine("Cadoryx.wpf","Views",relative)));
    private static XDocument Ava(string relative)=>XDocument.Load(Source(Path.Combine("Cadoryx.Avalonia","Views",relative)));
    private static Dictionary<string,string> Texts(string file)=>XDocument.Load(Source("Cadoryx.Lang/Strings/"+file)).Descendants("data")
        .ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
    private static string? Id(XElement e)=>(string?)e.Attribute("AutomationProperties.AutomationId");

    [Fact]
    public void InsertComponentAndMateAreSideBySideOnTheAssemblyTabOfBothInterfaces()
    {
        var wpf=Wpf("MainRibbonView.xaml").Descendants(Presentation+"TabItem").Single(t=>(string?)t.Attribute(Xaml+"Name")=="AssemblyTab");
        var buttons=wpf.Descendants(Presentation+"Button").ToList();
        Assert.Equal(["InsertComponent","RibbonMate"],buttons.Take(2).Select(Id));
        Assert.Equal("{Binding ActiveDocument.ComponentInsertion.StartCommand}",(string?)buttons[0].Attribute("Command"));
        Assert.Contains("RibbonLargeButton",(string?)buttons[0].Attribute("Style"));
        Assert.Equal("{I18N {x:Static r:LangKeys.InsertComponentHint}}",(string?)buttons[0].Attribute("ToolTip"));
        var ava=Ava("MainRibbonView.axaml").Descendants(Avalonia+"TabItem").Single(t=>(string?)t.Attribute("Name")=="AssemblyTab");
        var avaButtons=ava.Descendants().Where(e=>e.Name.LocalName=="RibbonButton").ToList();
        Assert.Equal(["InsertComponent","RibbonMate"],avaButtons.Take(2).Select(Id));
        Assert.Equal("{Binding ActiveDocument.ComponentInsertion.StartCommand}",(string?)avaButtons[0].Attribute("Command"));
        Assert.Equal("PackageVariantPlus",(string?)avaButtons[0].Attribute("Icon"));Assert.Equal("True",(string?)avaButtons[0].Attribute("IsLarge"));
        foreach(var language in new[]{"Strings.resx","Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var texts=Texts(language);
            Assert.Contains("Esc",texts["InsertComponentHint"]);Assert.Contains("Esc",texts["InsertComponentPick"]);Assert.Contains("{0}",texts["InsertComponentPlacedFormat"]);
            // 2026-12-14: the prompt names the keys that turn the component 90° (X, Y, Z; Shift the other way).
            foreach(var part in new[]{"X","Y","Z","90°","Shift"})Assert.Contains(part,texts["InsertComponentPick"]);
        }
        Assert.Equal("插入零部件",Texts("Strings.zh-CN.resx")["InsertComponent"]);
    }

    /// <summary>The mate's options: the flip, a distance or an angle, each shown only for the mates it applies to; no button applies or cancels.</summary>
    [Theory]
    [InlineData("wpf")][InlineData("avalonia")]
    public void TheMateOptionsHaveNoButtonToConfirmAndShowOnlyWhatApplies(string ui)
    {
        var view=ui=="wpf"?Wpf("AssemblyMateOptionsView.xaml"):Ava("AssemblyMateOptionsView.axaml");
        XElement Named(string name)=>Assert.Single(view.Descendants(),e=>((string?)e.Attribute(Xaml+"Name")??(string?)e.Attribute("Name"))==name);
        var buttons=view.Descendants().Where(e=>e.Name.LocalName=="Button").ToList();
        Assert.Equal("FlipButton",(string?)Assert.Single(buttons).Attribute(ui=="wpf"?Xaml+"Name":"Name"));
        Assert.Equal("{Binding FlipCommand}",(string?)buttons[0].Attribute("Command"));Assert.Equal("MateFlip",Id(buttons[0]));
        string Shown(XElement e)=>ui=="wpf"?((string?)e.Attribute("Visibility")??"").Split(',')[0]:(string?)e.Attribute("IsVisible")??"";
        Assert.StartsWith("{Binding CanFlip",Shown(Named("FlipButton").Parent!));
        Assert.StartsWith("{Binding ShowsDistance",Shown(Named("DistanceField")));Assert.StartsWith("{Binding ShowsAngle",Shown(Named("AngleField")));
        Assert.Equal("MateDistance",Id(Named("DistanceInput")));Assert.Equal("MateAngle",Id(Named("AngleInput")));
        var text=File.ReadAllText(Source(Path.Combine(ui=="wpf"?"Cadoryx.wpf":"Cadoryx.Avalonia","Views",ui=="wpf"?"AssemblyMateOptionsView.xaml":"AssemblyMateOptionsView.axaml")));
        foreach(var word in new[]{"Confirm","Cancel","Preview","IsEnabled"})Assert.DoesNotContain(word,text);
        // No spin buttons: a number is typed (as in the instance's placement).
        Assert.Contains(ui=="wpf"?"\"HideUpDownButtons\" Value=\"True\"":"\"ShowButtonSpinner\" Value=\"False\"",text);
        var insertion=File.ReadAllText(Source(Path.Combine(ui=="wpf"?"Cadoryx.wpf":"Cadoryx.Avalonia","Views",ui=="wpf"?"ComponentInsertionView.xaml":"ComponentInsertionView.axaml")));
        foreach(var word in new[]{"Confirm","Cancel","Preview","OK"})Assert.DoesNotContain(word,insertion);
        Assert.Contains("FromFileCommand",insertion);Assert.Contains("ComponentChoices",insertion);
    }

    [Fact]
    public void TheMatesRowsHaveTheirIconsInTheAvaloniaTableAndAWarningColour()
    {
        var converters=File.ReadAllText(Source(Path.Combine("Cadoryx.Avalonia","Views","Panels","PanelConverters.cs")));
        Assert.Contains("\"Magnet\"=>MaterialIconKind.Magnet",converters);Assert.Contains("\"AlertCircleOutline\"=>MaterialIconKind.AlertCircleOutline",converters);
        var tree=File.ReadAllText(Source(Path.Combine("Cadoryx.Avalonia","Views","Toolboxes","ModelTreeToolboxView.axaml")));
        Assert.Contains("Classes.failing=\"{Binding IsMateFailing}\"",tree);Assert.Contains("TextBlock.failing",tree);
        var wpfTree=File.ReadAllText(Source(Path.Combine("Cadoryx.wpf","Views","Toolboxes","ModelTreeToolboxView.xaml")));
        Assert.Contains("Binding=\"{Binding IsMateFailing}\"",wpfTree);
        // The menus of both trees offer the mate's flip and its suppression.
        foreach(var code in new[]{Path.Combine("Cadoryx.wpf","Views","Toolboxes","ModelTreeToolboxView.xaml.cs"),Path.Combine("Cadoryx.Avalonia","Views","Toolboxes","ModelTreeToolboxView.axaml.cs")})
        {
            var source=File.ReadAllText(Source(code));
            Assert.Contains("CreateMateMenu(vm,item)",source);Assert.Contains("Strings.AssemblyMateFlip",source);Assert.Contains("Strings.AssemblySuppressMate",source);
        }
    }

    /// <summary>
    /// 2026-12-09 (A4): the main view of both interfaces gives a part held by mates the drag within them, says why one they hold still has
    /// no gizmo, and keeps a drag with the one step of the session. The Avalonia view, which the headless tests do not draw, is checked by
    /// its code; the WPF one is dragged in the window tests.
    /// </summary>
    [Fact]
    public void BothMainViewsDragAPartHeldByMatesWithinThem()
    {
        foreach(var code in new[]{Path.Combine("Cadoryx.wpf","Views","ViewportPane.xaml.cs"),Path.Combine("Cadoryx.Avalonia","Views","ViewportPane.axaml.cs")})
        {
            var source=File.ReadAllText(Source(code));
            Assert.Contains("AssemblyDragSession.Start(snapshot,selected,DragLength(vm,selected),out var why) is {} drag",source);
            Assert.Contains("gizmoWhy=why??",source);
            Assert.Contains("occurrenceDrag is {} held?new(held.Moved,held.Allows,held.Begin,held.Drag):null",source);
            Assert.Contains("held.Commit() is {} keep",source);
        }
    }

    /// <summary>
    /// 2026-12-09, follow-up of A1: the main view of both interfaces shows the component Insert component would place under the pointer,
    /// at the point a click there would place it, and takes it away with the command.
    /// </summary>
    [Fact]
    public void BothMainViewsShowTheComponentUnderThePointer()
    {
        foreach(var code in new[]{Path.Combine("Cadoryx.wpf","Views","ViewportPane.xaml.cs"),Path.Combine("Cadoryx.Avalonia","Views","ViewportPane.axaml.cs")})
        {
            var source=File.ReadAllText(Source(code));
            Assert.Contains("viewport.ComponentPreviewPointer+=OnComponentPreviewPointer;",source);Assert.Contains("viewport.ComponentPreviewPointer-=OnComponentPreviewPointer",source);
            Assert.Contains("vm.ComponentInsertion.PropertyChanged+=OnComponentInsertionProperty;",source);Assert.Contains("vm.ComponentInsertion.PropertyChanged-=OnComponentInsertionProperty",source);
            Assert.Contains("vm.ComponentInsertion.Hover(point);",source);
            Assert.Contains("viewport.SetComponentPreview(vm.ComponentInsertion.PreviewItems);viewport.MoveComponentPreview(vm.ComponentInsertion.PreviewPlacement);",source);
            // The hover takes its point as the click does: the face's point under the pointer, or the work plane's.
            Assert.Contains("viewport.BodyPointAt(at.X,at.Y)?.World",source);Assert.Contains("viewport.TryWorkplanePoint(at.X,at.Y,vm.GridSpacingMm,vm.SnapToGrid,vm.WorkPlaneSettings,out var onPlane)",source);
        }
    }
}
