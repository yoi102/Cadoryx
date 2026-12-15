using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The machining and sketch editors in the interface language (2026-12-14): "Pick in 3D", "Backplot", "Post-processor" and "Model underlay" were
/// English in both interfaces whatever the language. Only axis names stay as they are; the control and the program number of a setup are
/// chosen in both interfaces under the same names.
/// </summary>
public sealed partial class CamSketchTextXamlTests
{
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static XDocument View(bool avalonia,string name)=>
        XDocument.Load(Source(avalonia?Path.Combine("Cadoryx.Avalonia","Views",name+".axaml"):Path.Combine("Cadoryx.wpf","Views",name+".xaml")));
    private static XElement Named(XDocument view,string name)=>Assert.Single(view.Descendants(),e=>((string?)e.Attribute(X+"Name")??(string?)e.Attribute("Name"))==name);
    private static readonly string[] TextAttributes=["Content","Text","Header","ToolTip","ToolTip.Tip","Title","Watermark","PlaceholderText","AutomationProperties.Name"];
    [GeneratedRegex("^R?[XYZ]$")] private static partial Regex AxisName();

    public static TheoryData<bool,string> Views=>new(){{false,"CamEditorWindow"},{true,"CamEditorWindow"},{false,"SketchEditorWindow"},{true,"SketchEditorWindow"}};

    [Theory][MemberData(nameof(Views))]
    public void NoTextIsWrittenInTheView(bool avalonia,string name)
    {
        var literal=View(avalonia,name).Descendants().SelectMany(e=>e.Attributes()).Where(a=>TextAttributes.Contains(a.Name.LocalName)&&a.Name.Namespace==XNamespace.None)
            .Where(a=>!a.Value.StartsWith('{')&&!AxisName().IsMatch(a.Value)).Select(a=>$"{a.Name}=\"{a.Value}\"").ToArray();
        Assert.Empty(literal);
    }

    [Theory][InlineData(false)][InlineData(true)]
    public void TheControlAndTheProgramNumberBelongToTheSetup(bool avalonia)
    {
        var view=View(avalonia,"CamEditorWindow");
        var picker=Named(view,"PostProcessorPicker");
        // An Avalonia list keeps "nothing chosen" from the view model (ListValueConverter, 2026-12-16).
        Assert.Equal(avalonia?"{Binding SelectedSetup.PostProcessor, Converter={x:Static cv:ListValueConverter.Chosen}}":"{Binding SelectedSetup.PostProcessor}",(string?)picker.Attribute("SelectedValue"));
        Assert.Contains("LangKeys.CamPostProcessor}",(string?)picker.Attribute("AutomationProperties.Name"));
        var number=Named(view,"ProgramNumberInput");
        Assert.StartsWith("{Binding SelectedSetup.ProgramNumber",(string?)number.Attribute("Value"));
        Assert.Equal("1",(string?)number.Attribute("Minimum"));Assert.Equal("9999",(string?)number.Attribute("Maximum"));
        // Only FANUC and Haas write a program number: the box is shown for them alone.
        var shown=(string?)number.Parent!.Attribute(avalonia?"IsVisible":"Visibility");
        Assert.Contains("SelectedSetup.UsesProgramNumber",shown);
        Assert.Contains("LangKeys.CamPickIn3D}",(string?)Named(view,"PickGeometry3DButton").Attribute("Content"));
        Assert.Contains("LangKeys.CamPickIn3D}",(string?)Named(view,"PickHole3DButton").Attribute("Content"));
    }

    [Theory][InlineData(false)][InlineData(true)]
    public void TheModelUnderlaySwitchIsNamedInTheInterfaceLanguage(bool avalonia)
    {
        var underlay=Named(View(avalonia,"SketchEditorWindow"),"ShowUnderlayInput");
        Assert.Contains("LangKeys.SketchModelUnderlay}",(string?)underlay.Attribute("Content"));
        Assert.Contains("LangKeys.SketchModelUnderlayHint}",(string?)underlay.Attribute(avalonia?"ToolTip.Tip":"ToolTip"));
        Assert.Equal("{Binding ShowUnderlay}",(string?)underlay.Attribute("IsChecked"));
    }
}
