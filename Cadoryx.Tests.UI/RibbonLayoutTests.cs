using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Static layout checks of the ribbon XAML. A ribbon group's content row is 62 px high, which fits two 20 px
/// icon buttons, so a group must lay its buttons out in at most two rows or later buttons are clipped away.
/// </summary>
public sealed class RibbonLayoutTests
{
    private const int MaxRows=2;
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static XDocument Ribbon([CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views","MainRibbonView.xaml"));

    private static IEnumerable<(string Header,XElement Panel)> Groups()=>
        Ribbon().Descendants(Presentation+"HeaderedContentControl")
            .Where(g=>((string?)g.Attribute("Style")??"").Contains("RibbonGroup",StringComparison.Ordinal))
            .Select(g=>((string?)g.Attribute("Header")??"?",g.Elements().First(e=>!e.Name.LocalName.Contains('.'))));

    [Fact]
    public void EveryRibbonGroupShowsAllOfItsButtons()
    {
        var clipped=new List<string>();
        foreach(var (header,panel) in Groups())
        {
            int buttons=panel.Elements().Count(e=>e.Name.LocalName is "Button" or "ToggleButton");
            int capacity=panel.Name.LocalName switch
            {
                "StackPanel" when (string?)panel.Attribute("Orientation")=="Horizontal"=>int.MaxValue,
                "StackPanel"=>MaxRows,
                "UniformGrid"=>Rows(panel)*((int?)panel.Attribute("Columns") is {} c?c:int.MaxValue/MaxRows),
                "WrapPanel"=>int.MaxValue,
                _=>int.MaxValue
            };
            if(panel.Name.LocalName=="UniformGrid"&&Rows(panel)>MaxRows||buttons>capacity)clipped.Add($"{header}: {buttons} buttons in {panel.Name.LocalName}");
        }
        Assert.Empty(clipped);
    }

    private static int Rows(XElement grid)=>(int?)grid.Attribute("Rows") is {} rows?rows:MaxRows;

    [Theory]
    [InlineData("SurfaceSew")][InlineData("SurfaceTrim")][InlineData("SurfaceExtend")][InlineData("SurfaceFill")][InlineData("SurfaceRepair")]
    [InlineData("SheetMetal")][InlineData("SheetMetalUnfold")][InlineData("WeldmentMember")][InlineData("FilletWeld")][InlineData("Configurations")][InlineData("StaticStudy")][InlineData("Sketch3D")][InlineData("Pipe")][InlineData("OffsetFaces")][InlineData("Mechanism")][InlineData("Cam")][InlineData("StandardParts")][InlineData("Loft")][InlineData("Sweep")]
    public void ExtendedModelingButtonsAreInTheRibbon(string automationId)
    {
        var button=Ribbon().Descendants(Presentation+"Button").SingleOrDefault(b=>
            (string?)b.Attribute(XName.Get("AutomationProperties.AutomationId"))==automationId);
        Assert.NotNull(button);
        Assert.False(string.IsNullOrEmpty((string?)button.Attribute("Command")));
    }
}
