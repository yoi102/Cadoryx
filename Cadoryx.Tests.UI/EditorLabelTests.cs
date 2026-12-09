using System.Runtime.CompilerServices;
using System.Windows;
using System.Xml.Linq;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The modeling editors as the user reads them: every input has a label in the interface language, units where a value has one,
/// no developer names as tooltips, inputs a mode ignores are disabled, and the windows fit a 1080-line screen at 125 %.
/// </summary>
public sealed class EditorLabelTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static XElement Load(string view,[CallerFilePath] string source="")=>
        XDocument.Load(Path.Combine(Path.GetDirectoryName(source)!,"..","Cadoryx.wpf","Views",view+".xaml")).Root!;
    private static XElement Named(XElement root,string name)=>root.Descendants().Single(e=>e.Attribute(Xaml+"Name")?.Value==name);
    /// <summary>The text of the label shown with an input: the TextBlock just before it or before the panel that holds it.</summary>
    private static string? LabelOf(XElement input)
    {
        for(var at=input;at is not null&&at.Name.LocalName is not ("UniformGrid" or "ScrollViewer");at=at.Parent)
            if(at.ElementsBeforeSelf().LastOrDefault() is {} before)
                return (before.Name==Presentation+"TextBlock"?before:before.Descendants(Presentation+"TextBlock").FirstOrDefault())?.Attribute("Text")?.Value;
        return null;
    }

    public static TheoryData<string> Editors=>new()
    {
        "FaceFeatureEditorWindow","ExtrusionEditorWindow","DatumEditorWindow","GuidedEditorWindow","RepetitionEditorWindow","AssemblyRepetitionEditorWindow",
        "MechanismEditorWindow","SurfaceEditorWindow","SheetMetalEditorWindow","WeldmentEditorWindow","HoleEditorWindow","ThreadFeatureEditorWindow","ParameterEditorWindow","LocalFeatureWindow",
    };

    [Theory][MemberData(nameof(Editors))]
    public void NoDeveloperNamesAreShownAsTooltipsOrHeaders(string view)
    {
        var root=Load(view);
        Assert.DoesNotContain(root.Descendants().SelectMany(e=>e.Attributes("ToolTip")),a=>!a.Value.StartsWith('{'));
        Assert.DoesNotContain(root.Descendants().SelectMany(e=>e.Attributes("Header")),a=>!a.Value.StartsWith('{'));
    }

    [Fact]
    public void FaceMoveAndDraftCoordinatesAreLabelled()
    {
        var root=Load("FaceFeatureEditorWindow");
        foreach(var axis in "XYZ")
        {
            Assert.Equal($"{axis} (mm)",LabelOf(Named(root,$"Move{axis}Input")));Assert.Equal($"{axis} (mm)",LabelOf(Named(root,$"Turn{axis}Input")));
            Assert.Equal($"D{axis}",LabelOf(Named(root,$"Axis{axis}Input")));Assert.Equal($"{axis}",LabelOf(Named(root,$"Pull{axis}Input")));
            Assert.Equal($"{axis} (mm)",LabelOf(Named(root,$"Neutral{axis}Input")));Assert.Equal($"R{axis} (°)",LabelOf(Named(root,$"NeutralR{char.ToLowerInvariant(axis)}Input")));
        }
    }

    [Fact]
    public void ExtrusionInputsHaveTheirOwnLabels()
    {
        var root=Load("ExtrusionEditorWindow");
        Assert.Contains("ExtrusionFeatureLabel",LabelOf(Named(root,"FeaturePicker")));Assert.Contains("LangKeys.Name}",LabelOf(Named(root,"NameInput")));
        Assert.Contains("LangKeys.Part}",LabelOf(Named(root,"PartPicker")));Assert.Contains("ExtrusionTargetBody",LabelOf(Named(root,"TargetPicker")));
        Assert.DoesNotContain("HoleSource",root.ToString());
    }

    [Fact]
    public void DatumChoicesAreLabelledAndTheMidplaneValueIsDisabled()
    {
        var root=Load("DatumEditorWindow");
        Assert.Contains("DatumKind",LabelOf(Named(root,"KindPicker")));Assert.Contains("DatumWorkPlaneOccurrence",LabelOf(Named(root,"OccurrencePicker")));
        Assert.Contains("DatumNormalAxisLabel",LabelOf(Named(root,"NormalAxisPicker")));Assert.Contains("DatumNormalPointLabel",LabelOf(Named(root,"NormalPointPicker")));
        Assert.Equal("{Binding CanSetValue}",Named(root,"ValueInput").Attribute("IsEnabled")?.Value);
        Assert.True(double.Parse(root.Attribute("MinHeight")!.Value)<=600);
    }

    [Fact]
    public void LoftPointsHaveNoAnglesAndTangentsHaveNoUnit()
    {
        var root=Load("GuidedEditorWindow");
        string Template(string name)=>Named(root,name).Attribute("ContentTemplate")!.Value;
        Assert.Contains("PointTemplate",Template("StartPointEditor"));Assert.Contains("PointTemplate",Template("EndPointEditor"));
        Assert.Contains("VectorTemplate",Template("StartTangentEditor"));Assert.Contains("VectorTemplate",Template("EndTangentEditor"));
        XElement Keyed(string key)=>root.Descendants(Presentation+"DataTemplate").Single(t=>t.Attribute(Xaml+"Key")?.Value==key);
        Assert.DoesNotContain("Rx",Keyed("PointTemplate").ToString());Assert.DoesNotContain("mm",Keyed("VectorTemplate").ToString());Assert.DoesNotContain("Rx",Keyed("VectorTemplate").ToString());
        Assert.Contains("GuidedSectionPlacement",LabelOf(Named(root,"SectionFrameEditor")));Assert.Contains("GuidedPathPlacement",LabelOf(Named(root,"PathFrameEditor")));
        Assert.Contains("GuidedSupportPlacement",LabelOf(Named(root,"SupportFrameEditor")));
    }

    [Fact]
    public void TheGridDirectionIsOnlyEnabledWhenItIsUsedAndTheCountStartsAtTwo()
    {
        var root=Load("RepetitionEditorWindow");
        Assert.Equal("{Binding CanSetSecondDirection}",Named(root,"SecondCountInput").Attribute("IsEnabled")?.Value);
        Assert.Equal("{Binding CanSetSecondDirection}",Named(root,"SecondStepInput").Attribute("IsEnabled")?.Value);
        Assert.Equal("{Binding CountMinimum}",Named(root,"CountInput").Attribute("Minimum")?.Value);
    }

    [Fact]
    public void MechanismLimitsAndStudyRangeShowTheirUnit()
    {
        var root=Load("MechanismEditorWindow");var coordinates=Named(root,"CoordinateGrid");
        Assert.Contains(coordinates.Descendants(),e=>e.Attribute("Binding")?.Value.StartsWith("{Binding Unit",StringComparison.Ordinal)==true);
        Assert.Contains("StudyUnit",Named(root,"StudyFromUnit").Attribute("Text")!.Value);
    }

    [Fact]
    public void TheSurfaceToolLabelFollowsTheOperation()=>Assert.Equal("{Binding ToolLabel}",Named(Load("SurfaceEditorWindow"),"SurfaceToolLabel").Attribute("Text")?.Value);

    [Fact]
    public void EditorWindowsAreReducedToTheWorkArea()
    {
        // 1920×1080 at 125 %: 1536×864 device-independent pixels, minus a 40-pixel taskbar.
        var area=new Rect(0,0,1536,824);
        var mechanism=WindowFit.Fit(900,420,100,area,manual:true);
        Assert.True(mechanism.Height<=area.Height-WindowFit.Margin);Assert.True(mechanism.Top+mechanism.Height<=area.Bottom);Assert.True(mechanism.Top>=area.Top);
        var datum=WindowFit.Fit(900,720,double.NaN,new Rect(0,0,1280,680),manual:false);
        Assert.True(datum.MinHeight<=datum.Height);Assert.True(datum.Height<=680-WindowFit.Margin);
        Assert.Equal((600.0,400.0,50.0),WindowFit.Fit(600,400,50,area,manual:true));
    }
}
