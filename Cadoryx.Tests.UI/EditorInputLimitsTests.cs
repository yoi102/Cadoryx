using System.Globalization;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Number boxes of the editor windows say what they hold and refuse what the model refuses: a box without a label is a guess for the user,
/// and a value the box lets through only to be refused on saving is found late.
/// </summary>
public sealed class EditorInputLimitsTests
{
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static XElement View(string name,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",name+".xaml")).Root!;
    private static XElement Named(XElement root,string name)=>Assert.Single(root.Descendants(),e=>(string?)e.Attribute(X+"Name")==name);
    private static double Number(XElement element,string attribute)=>
        double.Parse((string?)element.Attribute(attribute)??throw new Xunit.Sdk.XunitException(element.Attribute(X+"Name")?.Value+" has no "+attribute),CultureInfo.InvariantCulture);

    [Theory][InlineData("FilletRadiusInput")][InlineData("ChamferDistanceAInput")][InlineData("ChamferDistanceBInput")][InlineData("GridStepInput")]
    public void SketchCornerSizesAndTheGridArePositive(string name)=>Assert.True(Number(Named(View("SketchEditorWindow"),name),"Minimum")>0);

    [Fact]
    public void TheSketchGridStepIsLabelled()
    {
        var grid=Named(View("SketchEditorWindow"),"GridStepInput");
        Assert.Contains("SketchGridStep",(string?)((XElement)grid.PreviousNode!).Attribute("Text"));
        Assert.Contains("LangKeys.",(string?)grid.Attribute("ToolTip"));
    }

    /// <summary>An offset has a side: its distance stays free of a minimum.</summary>
    [Fact]
    public void TheOffsetDistanceMayBeNegative()=>Assert.Null(Named(View("SketchEditorWindow"),"OffsetDistanceInput").Attribute("Minimum"));
}
