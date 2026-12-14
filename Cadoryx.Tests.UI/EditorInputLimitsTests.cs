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

    /// <summary>The ranges of CamSetups.cs (CamOperation, CamSetup, CamStock): the box stops where the model would refuse.</summary>
    [Theory]
    [InlineData("RampAngleInput",0.1,45)][InlineData("ChordToleranceInput",0.0005,1)][InlineData("RetractHeightInput",0.1,10000)][InlineData("SafeHeightInput",0.1,10000)]
    [InlineData("StepOverInput",0.001,1000)][InlineData("StepDownInput",0,1000)][InlineData("StockSideInput",0,100)][InlineData("StockFloorInput",0,100)]
    [InlineData("MarginXInput",0,10000)][InlineData("MarginBottomInput",0,10000)][InlineData("TopOffsetInput",-100000,100000)][InlineData("BottomOffsetInput",-100000,100000)]
    [InlineData("RapidRateInput",0.001,1000000)][InlineData("OriginZInput",-1000000,1000000)][InlineData("ProgramNumberInput",1,9999)]
    public void MachiningBoxesStopAtTheLimitsOfTheModel(string name,double minimum,double maximum)
    {
        var box=Named(View("CamEditorWindow"),name);
        Assert.Equal(minimum,Number(box,"Minimum"));Assert.Equal(maximum,Number(box,"Maximum"));
    }

    /// <summary>A contour has no step over and a drill pecks; the ramp angle is only shown for a ramped entry; the note on what is checked is there once.</summary>
    [Fact]
    public void MachiningShowsOnlyTheValuesTheOperationUses()
    {
        // An input with its own caption is shown and hidden with it: the condition is then on the panel around both.
        var root=View("CamEditorWindow");string? Shown(string name)=>(string?)Named(root,name).Attribute("Visibility")??(string?)Named(root,name).Parent?.Attribute("Visibility");
        Assert.Contains("SelectedOperation.IsPocket",Shown("StepsLabel"));Assert.Contains("SelectedOperation.IsPocket",Shown("StepOverInput"));
        Assert.Contains("SelectedOperation.IsContour",Shown("StepDownLabel"));Assert.Contains("SelectedOperation.IsDrilling",Shown("PeckDepthLabel"));
        Assert.Contains("SelectedOperation.UsesRamp",Shown("RampAngleInput"));Assert.Contains("SelectedOperation.UsesRamp",Shown("EntryRampLabel"));
        Assert.Single(root.Descendants(),e=>((string?)e.Attribute("Text"))?.Contains("LangKeys.CamNotVerified",StringComparison.Ordinal)==true);
    }

    /// <summary>At the least window width the three columns of the machining window each keep a least width that fits in it.</summary>
    [Fact]
    public void TheMachiningColumnsFitTheLeastWindowWidth()
    {
        var root=View("CamEditorWindow");XNamespace p="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var columns=root.Element(p+"Grid")!.Element(p+"Grid.ColumnDefinitions")!.Elements().ToArray();
        Assert.All(columns.Where(c=>((string?)c.Attribute("Width"))?.EndsWith('*')??true),c=>Assert.NotNull(c.Attribute("MinWidth")));
        double fixedWidth=columns.Sum(c=>(string?)c.Attribute("Width") is {} w&&!w.EndsWith('*')?double.Parse(w,CultureInfo.InvariantCulture):Number(c,"MinWidth"));
        // The window margin of the grid and the window border.
        Assert.True(fixedWidth+2*12+16<=Number(root,"MinWidth"),$"{fixedWidth} does not fit");
    }

    [Theory]
    [InlineData("SheetContentWidth","DrawingFieldWidth")][InlineData("SheetContentHeight","DrawingFieldHeight")][InlineData("FrameZoneColumns","DrawingZoneColumns")]
    [InlineData("FrameZoneRows","DrawingZoneRows")][InlineData("AnnotationX","DrawingFieldX")][InlineData("AnnotationY","DrawingFieldY")][InlineData("PartsTableX","DrawingFieldX")]
    [InlineData("PartsTableY","DrawingFieldY")][InlineData("DetailRadius","DrawingDetailRadius")][InlineData("ToleranceUpper","DrawingToleranceUpper")]
    [InlineData("ToleranceLower","DrawingToleranceLower")][InlineData("ViewScale","DrawingScaleHint")]
    public void DrawingNumberBoxesSayWhatTheyHold(string name,string key)
    {
        var box=Named(View("TechnicalDrawingWindow"),name);
        Assert.Contains("LangKeys."+key+"}",(string?)box.Attribute("ToolTip"));
        Assert.Contains("LangKeys.",(string?)box.Attribute(XNamespace.None+"AutomationProperties.Name"));
    }

    [Fact]
    public void LoadValuesHaveUnitsAndTheGridSkipsCellsTheLoadIgnores()
    {
        var grid=Named(View("StaticStudyWindow"),"LoadGrid");
        Assert.Equal("OnLoadCellEdit",(string?)grid.Attribute("BeginningEdit"));
        var headers=grid.Descendants().Select(e=>(string?)e.Attribute("Header")).OfType<string>().ToArray();
        foreach(var key in new[]{"StaticStudyLoadX","StaticStudyLoadY","StaticStudyLoadZ","StaticStudyLoadPressure"})Assert.Contains(headers,h=>h.Contains("LangKeys."+key+"}",StringComparison.Ordinal));
        Assert.DoesNotContain("X",headers);Assert.DoesNotContain("MPa",headers);
    }

    [Fact]
    public void TheVaultShowsSizesWithUnitsAndSortsThemByLength()
    {
        var column=Assert.Single(View("PdmVaultWindow").Descendants(),e=>((string?)e.Attribute("Header"))?.Contains("LangKeys.VaultSize}",StringComparison.Ordinal)==true);
        Assert.Equal("{Binding Size,Mode=OneWay}",(string?)column.Attribute("Binding"));Assert.Equal("Length",(string?)column.Attribute("SortMemberPath"));
    }

    private static XElement Strings(string file,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.Lang","Strings",file)).Root!;
    private static string Source(string relative,[CallerFilePath] string source="")=>File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!,"..",relative));

    /// <summary>
    /// Every message the model gives the window is translated: the keys that the layers without texts of their own carry are in all three
    /// languages, and the Chinese and Japanese texts are not the English one.
    /// </summary>
    [Fact]
    public void MessagesOfTheModelAreTranslated()
    {
        var keys=new[]{"Cadoryx.Db/Cam/CamSetups.cs","Cadoryx.Db/Analysis/StaticStudies.cs","Cadoryx.Kernel.Abstractions/Analysis/AnalysisMesh.cs","Cadoryx.Pdm/VaultSnapshot.cs"}
            .SelectMany(f=>System.Text.RegularExpressions.Regex.Matches(Source(f),@"(?:CadMessage\.Failure|new)\(""(\w+)"",""").Select(m=>m.Groups[1].Value)).Distinct().ToArray();
        Assert.True(keys.Length>40,keys.Length.ToString(CultureInfo.InvariantCulture));
        Dictionary<string,string> Values(string file)=>Strings(file).Elements("data").ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
        var english=Values("Strings.resx");
        foreach(var file in new[]{"Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var translated=Values(file);
            Assert.All(keys,k=>{Assert.True(english.ContainsKey(k),k);Assert.True(translated.TryGetValue(k,out var v)&&v.Length>0&&v!=english[k],file+" "+k);});
        }
    }

    /// <summary>The headers of the tool table give their units; the flute length is not called "Flutes".</summary>
    [Fact]
    public void ToolHeadersGiveTheirUnits()
    {
        var english=Strings("Strings.resx").Elements("data").ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
        Assert.Equal("Flute length (mm)",english["CamFluteLength"]);
        foreach(var (key,unit) in new[]{("CamDiameter","mm"),("CamTipAngle","°"),("CamSpindle","rpm"),("CamFeed","mm/min"),("CamPlungeFeed","mm/min")})Assert.Contains("("+unit+")",english[key]);
    }
}
