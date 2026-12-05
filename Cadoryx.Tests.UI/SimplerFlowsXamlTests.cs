using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06, after the user asked to look for cumbersome flows and crowded forms ("看看还有没流程很繁琐 UI很复杂的功能、要去优化"):
/// what a choice does not use is not shown instead of standing greyed out, texts no longer tell of a preview that is confirmed,
/// and the status bar keeps its room for the key hints.
/// </summary>
public sealed class SimplerFlowsXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static XDocument View(string relative)=>XDocument.Load(Source(Path.Combine("Cadoryx.wpf","Views",relative)));
    private static XElement Named(XDocument view,string name)=>Assert.Single(view.Descendants(),e=>(string?)e.Attribute(Xaml+"Name")==name);
    private static Dictionary<string,string> Texts(string file)=>XDocument.Load(Source("Cadoryx.Lang/Strings/"+file)).Descendants("data")
        .ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
    /// <summary>The element itself or the nearest one around it that is shown or hidden by <paramref name="flag"/>.</summary>
    private static bool ShownOnlyWhile(XElement element,string flag)=>element.AncestorsAndSelf().Any(e=>
        ((string?)e.Attribute("Visibility")??"").StartsWith("{Binding "+flag+",",StringComparison.Ordinal)||
        ((string?)e.Attribute("Visibility")??"").StartsWith("{Binding Document."+flag+",",StringComparison.Ordinal));
    private static bool GreyedBy(XDocument view,string flag)=>view.Descendants().Any(e=>
        (string?)e.Attribute("IsEnabled") is {} bound&&(bound=="{Binding "+flag+"}"||bound=="{Binding Document."+flag+"}"));

    [Theory]
    // The hole: the standard's size and fit, the thread's fields, the depths and the head's values.
    [InlineData("HoleEditorWindow.xaml","NominalPicker","UseStandard")][InlineData("HoleEditorWindow.xaml","FitPicker","UseStandard")]
    [InlineData("HoleEditorWindow.xaml","ThreadRepresentationPicker","UseThread")][InlineData("HoleEditorWindow.xaml","ThreadNominalPicker","UseThread")]
    [InlineData("HoleEditorWindow.xaml","ThreadHandPicker","UseThread")][InlineData("HoleEditorWindow.xaml","ThreadDepthInput","CanSetThreadDepth")]
    [InlineData("HoleEditorWindow.xaml","DepthInput","IsBlind")][InlineData("HoleEditorWindow.xaml","HeadDiameterInput","HasHead")]
    [InlineData("HoleEditorWindow.xaml","HeadDepthInput","IsCounterbore")][InlineData("HoleEditorWindow.xaml","HeadAngleInput","IsCountersink")]
    [InlineData("HoleEditorWindow.xaml","OriginXInput","CanSetFrame")]
    // The extrusion: the distances, the end of the other side, the start frame.
    [InlineData("ExtrusionEditorWindow.xaml","DistanceInput","CanSetDistance")][InlineData("ExtrusionEditorWindow.xaml","BackwardInput","CanSetBackward")]
    [InlineData("ExtrusionEditorWindow.xaml","BackwardTerminationPicker","IsTwoSided")][InlineData("ExtrusionEditorWindow.xaml","StartZInput","CanSetStart")]
    [InlineData("ExtrusionEditorWindow.xaml","LimitZInput","CanSetLimit")]
    // The pattern: a mirror has no count, spacing or second direction; an array has no "include the original".
    [InlineData("RepetitionEditorWindow.xaml","CountInput","IsArray")][InlineData("RepetitionEditorWindow.xaml","StepInput","CanSetStep")]
    [InlineData("RepetitionEditorWindow.xaml","IncludeSourceInput","IsMirror")][InlineData("RepetitionEditorWindow.xaml","StylePolicyPicker","CanSetStylePolicy")]
    [InlineData("RepetitionEditorWindow.xaml","OriginXInput","CanSetFrame")]
    // The tool's values in the Properties panel: the sketch's outline and its regions only for a shape that follows a sketch.
    [InlineData("Toolboxes/ModelingToolboxView.xaml","SketchProfileInput","UseLinkedSketch")]
    [InlineData("Toolboxes/ModelingToolboxView.xaml","ProfileRegionsExpander","CanChooseSketchHoles")]
    [InlineData("Toolboxes/ModelingToolboxView.xaml","DetachRevolveAxisButton","CanDetachRevolveAxis")]
    public void WhatAChoiceDoesNotUseIsHiddenNotGreyed(string file,string name,string flag)
    {
        var view=View(file);
        Assert.True(ShownOnlyWhile(Named(view,name),flag),$"{name} is not hidden by {flag}");
        // The same flag no longer only disables something else in the window (the thread's two groups shared one, for example).
        if(flag is not ("IsMirror" or "UseLinkedSketch"))Assert.False(GreyedBy(view,flag),$"{flag} still greys something out in {file}");
    }

    [Fact]
    public void ThePatternsSecondDirectionShowsForALinearPatternOnly()
    {
        var grid=Named(View("RepetitionEditorWindow.xaml"),"SecondDirectionFields");
        var trigger=Assert.Single(grid.Descendants(Presentation+"DataTrigger"));
        Assert.Equal("{Binding Kind}",(string?)trigger.Attribute("Binding"));Assert.Equal("Linear",(string?)trigger.Attribute("Value"));
        Assert.Contains(grid.Descendants(Presentation+"Setter"),s=>(string?)s.Attribute("Property")=="Visibility"&&(string?)s.Attribute("Value")=="Collapsed"&&s.Parent!.Name.LocalName=="Style");
        // An existing grid still shows its second direction, greyed: it cannot be changed, but it is what the pattern is.
        Assert.Equal("{Binding CanSetSecondDirection}",(string?)Named(View("RepetitionEditorWindow.xaml"),"SecondCountInput").Attribute("IsEnabled"));
    }

    [Fact]
    public void TheWindowsThatHideFieldsHaveTheConverterTheyName()
    {
        foreach(var file in new[]{"HoleEditorWindow.xaml","ExtrusionEditorWindow.xaml","RepetitionEditorWindow.xaml"})
        {
            var view=View(file);
            Assert.Contains(view.Descendants(Presentation+"BooleanToVisibilityConverter"),c=>(string?)c.Attribute(Xaml+"Key")=="VisibleIf");
            Assert.Contains(view.Descendants().Attributes("Visibility"),a=>a.Value.Contains("{StaticResource VisibleIf}",StringComparison.Ordinal));
        }
    }

    [Fact]
    public void TheStatusBarKeepsTheDocumentsCountsInATooltip()
    {
        var bar=View("MainStatusBarView.xaml");
        var counts=Named(bar,"ScaleSummaryText");
        // Not a field of the bar any more: under the tooltip of the unit.
        Assert.Contains(counts.Ancestors(),a=>a.Name==Presentation+"TextBlock.ToolTip");
        Assert.Equal("DisplayUnitText",(string?)counts.Ancestors(Presentation+"TextBlock").Last().Attribute(Xaml+"Name"));
    }

    [Fact]
    public void TheReviewPanelAddsSectionPlanesWithoutTheModeSwitchedOnFirst()
    {
        var review=View("DocumentReviewView.xaml");
        var add=review.Descendants(Presentation+"Button").Where(b=>((string?)b.Attribute("Command")??"").Contains("AddViewportSectionCommand",StringComparison.Ordinal)).ToArray();
        Assert.Equal(new[]{"X","Y","Z"},add.Select(b=>(string?)b.Attribute("CommandParameter")));
        Assert.All(add,b=>Assert.DoesNotContain(b.AncestorsAndSelf(),a=>a.Attribute("IsEnabled") is not null));
        // Removing a plane and the list of planes still need the mode: there is nothing to remove or list without it.
        var remove=Assert.Single(review.Descendants(Presentation+"Button"),b=>((string?)b.Attribute("Command")??"").Contains("RemoveViewportSectionCommand",StringComparison.Ordinal));
        Assert.Equal("{Binding IsViewportSection}",(string?)remove.Attribute("IsEnabled"));
    }

    [Fact]
    public void TheModelTreeSearchesWhileTypingAndHasNoButtonToShowAHit()
    {
        var tree=View("Toolboxes/ModelTreeToolboxView.xaml");
        Assert.Equal("OnSearchTextChanged",(string?)Named(tree,"SearchInput").Attribute("TextChanged"));
        Assert.DoesNotContain(tree.Descendants(),e=>(string?)e.Attribute(Xaml+"Name")=="LocateResultButton");
        Assert.DoesNotContain(tree.Descendants(Presentation+"Button"),b=>((string?)b.Attribute("Command")??"").Contains("LocateSearchResultCommand",StringComparison.Ordinal));
        // Enter and the magnifier still search at once.
        Assert.Contains(tree.Descendants(Presentation+"KeyBinding"),k=>(string?)k.Attribute("Key")=="Enter"&&(string?)k.Attribute("Command")=="{Binding SearchCommand}");
    }

    [Fact]
    public void TheInstancePlacementIsClosedUntilItIsAskedFor()=>
        Assert.Equal("False",(string?)Named(View("InstancePlacementView.xaml"),"PlacementExpander").Attribute("IsExpanded"));

    [Fact]
    public void TheRibbonsMeasureButtonIsCalledMeasure()
    {
        var ribbon=View("MainRibbonView.xaml");
        var measure=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>(string?)b.Attribute("AutomationProperties.AutomationId")=="ViewMeasureButton");
        Assert.Contains("LangKeys.RibbonMeasure}",(string?)measure.Attribute("AutomationProperties.Name"));
        Assert.Contains(measure.Descendants(Presentation+"TextBlock"),t=>((string?)t.Attribute("Text")??"").Contains("LangKeys.RibbonMeasure}",StringComparison.Ordinal));
        Assert.Equal("测量",Texts("Strings.zh-CN.resx")["RibbonMeasure"]);
    }

    [Theory]
    [InlineData("Strings.resx","previewed","Preview before","preview before","then confirm")]
    [InlineData("Strings.zh-CN.resx","先预览","预览后确认","后确认","按“确认”")]
    [InlineData("Strings.ja-JP.resx","プレビューされ","プレビュー後に確定","プレビューして確定","で確認します")]
    public void TextsNoLongerTellOfAPreviewThatIsConfirmed(string file,string first,string second,string third,string fourth)
    {
        var texts=Texts(file);string[] stale=[first,second,third,fourth];
        // A boolean is done at once (2026-12-05); the editors preview by themselves and Enter keeps (2026-12-05).
        foreach(var key in new[]{"BooleanUnionTip","BooleanDifferenceTip","BooleanIntersectionTip","BooleanInstruction","ExtrusionHint","HoleHint","RepetitionHint"})
            Assert.All(stale,word=>Assert.DoesNotContain(word,texts[key],StringComparison.Ordinal));
        foreach(var key in new[]{"BooleanUnionTip","BooleanDifferenceTip","BooleanIntersectionTip"})Assert.Contains("Ctrl+Z",texts[key]);
        // The section planes are added on the Inspect tab, where the hint is the button's tooltip, not on the View tab.
        Assert.DoesNotContain(file switch{"Strings.resx"=>"View ribbon","Strings.zh-CN.resx"=>"“视图”功能区",_=>"表示リボン"},texts["ViewportSectionHint"],StringComparison.Ordinal);
    }
}
