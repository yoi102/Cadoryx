using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// "Repeat features" in the pattern editor (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09): both interfaces have the same
/// inputs under the same names, each shown only while the chosen layout uses it, and the picks of the view are labelled buttons.
/// </summary>
public sealed class FeaturePatternXamlTests
{
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static XDocument Wpf=>XDocument.Load(Source(Path.Combine("Cadoryx.wpf","Views","RepetitionEditorWindow.xaml")));
    private static XDocument Avalonia=>XDocument.Load(Source(Path.Combine("Cadoryx.Avalonia","Views","RepetitionEditorWindow.axaml")));
    private static XElement Named(XDocument view,string name)=>Assert.Single(view.Descendants(),e=>((string?)e.Attribute(X+"Name")??(string?)e.Attribute("Name"))==name);

    public static TheoryData<string,string> Inputs=>new()
    {
        {"RepeatFeaturesInput","RepeatFeatures"},{"SeedList","ShowsSeeds"},{"PatternKindPicker","RepeatFeatures"},{"KindPicker","ShowsBodyKinds"},
        {"CountInput","ShowsLayoutFrame"},{"SecondSymmetricInput","ShowsSecondDirectionExtras"},{"SecondSeedOnlyInput","ShowsSecondDirectionExtras"},
        {"SecondDirectionPickButton","ShowsSecondDirectionExtras"},{"PickEdgeButton","ShowsLayoutFrame"},{"PatternSketchPicker","IsSketchPattern"},
        {"SketchSitesPicker","IsSketchPattern"},{"TableFramePicker","IsTablePattern"},{"TableRowList","IsTablePattern"},{"AddRowButton","IsTablePattern"},
        {"PasteRowsButton","IsTablePattern"},{"FillRegionPicker","IsFillPattern"},{"FillFacePickButton","IsFillPattern"},{"FillGridPicker","IsFillPattern"},
        {"FillSpacingInput","IsFillPattern"},{"FillMarginInput","IsFillPattern"},{"FillAngleInput","IsFillPattern"},{"FillShapePicker","IsFillPattern"},
        {"FillSizeInput","ShowsFillSize"},{"FillSidesInput","ShowsFillSides"},{"ReferencePicker","ShowsReference"},{"ReferencePointPickButton","ShowsReference"},
        {"CopyList","RepeatFeatures"},{"CopyPickButton","RepeatFeatures"},
    };

    [Theory][MemberData(nameof(Inputs))]
    public void BothInterfacesShowTheInputOnlyWhileItIsUsed(string name,string flag)
    {
        // The RepeatFeatures check box itself is always shown; it is enabled for a new pattern.
        if(name=="RepeatFeaturesInput")
        {
            Assert.Equal("{Binding CanSetRepeatFeatures}",(string?)Named(Wpf,name).Attribute("IsEnabled"));
            Assert.Equal("{Binding CanSetRepeatFeatures}",(string?)Named(Avalonia,name).Attribute("IsEnabled"));
            return;
        }
        Assert.Contains(Named(Wpf,name).AncestorsAndSelf(),e=>((string?)e.Attribute("Visibility")??"").StartsWith("{Binding "+flag+",",StringComparison.Ordinal));
        Assert.Contains(Named(Avalonia,name).AncestorsAndSelf(),e=>(string?)e.Attribute("IsVisible")=="{Binding "+flag+"}");
    }

    [Theory]
    [InlineData("SecondDirectionPickButton","PickSecondDirectionCommand","FeaturePatternPickSecondHint")]
    [InlineData("FillFacePickButton","PickFillFaceCommand","FeaturePatternPickFaceHint")]
    [InlineData("ReferencePointPickButton","PickReferencePointCommand","FeaturePatternPickVertexHint")]
    [InlineData("CopyPickButton","PickCopiesCommand","FeaturePatternPickSkipHint")]
    [InlineData("PasteRowsButton","PasteRowsCommand","FeaturePatternPasteHint")]
    public void ThePicksAreLabelledButtonsWithTheirHint(string name,string command,string hint)
    {
        foreach(var (view,tip) in new[]{(Wpf,"ToolTip"),(Avalonia,"ToolTip.Tip")})
        {
            var button=Named(view,name);
            Assert.Equal("{Binding "+command+"}",(string?)button.Attribute("Command"));
            Assert.Contains("LangKeys.",(string?)button.Attribute("Content"));
            Assert.Contains("LangKeys."+hint+"}",(string?)button.Attribute(tip));
        }
    }

    [Fact]
    public void TheListsTemplatesNameTheirRowTypes()
    {
        foreach(var type in new[]{"FeaturePatternSeedChoice","FeaturePatternRowChoice","FeaturePatternCopyChoice"})
        {
            Assert.Contains(Wpf.Descendants(),e=>e.Name.LocalName=="DataTemplate"&&(string?)e.Attribute("DataType")=="{x:Type vm:"+type+"}");
            Assert.Contains(Avalonia.Descendants(),e=>e.Name.LocalName=="DataTemplate"&&(string?)e.Attribute(X+"DataType")=="vm:"+type);
        }
    }
}
