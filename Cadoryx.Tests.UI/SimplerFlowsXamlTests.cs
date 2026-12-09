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
    // 2026-12-09: a modeled thread only for a tapped hole, the fastener's seat only under a head, the slot's length and angle only for a slot,
    // and the thread on a cylinder's size only once a face is picked.
    [InlineData("HoleEditorWindow.xaml","ThreadRepresentationPicker","CanModelThread")][InlineData("HoleEditorWindow.xaml","SeatPicker","CanChooseSeat")]
    [InlineData("HoleEditorWindow.xaml","SeatSizePicker","CanChooseSeatSize")][InlineData("HoleEditorWindow.xaml","SlotInput","CanMakeSlot")]
    [InlineData("HoleEditorWindow.xaml","SlotLengthInput","ShowsSlot")][InlineData("HoleEditorWindow.xaml","SlotAngleInput","ShowsSlot")]
    [InlineData("ThreadFeatureEditorWindow.xaml","SizePicker","HasSizes")][InlineData("ThreadFeatureEditorWindow.xaml","RepresentationPicker","CanModel")]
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

    /// <summary>
    /// 2026-12-06 (user: "文件命令在功能区和“文件”菜单各有一套"): New, Open, Save, Save as and Export were on the ribbon's Home tab
    /// and in the File menu of the title bar, under names that differed ("Open / import" and "Open File", "Export" and "Supported
    /// export formats"). They are in the File menu only, each once; what is the document's (its resources) is on the ribbon only.
    /// </summary>
    [Fact]
    public void TheFileCommandsAreInTheFileMenuOnly()
    {
        var ribbon=View("MainRibbonView.xaml");
        string[] file=["NewCommand","OpenFileCommand","SaveCommand","SaveAsCommand","ExportCommand","DeliveryCommand"];
        Assert.DoesNotContain(ribbon.Descendants(),e=>file.Contains(((string?)e.Attribute("Command")??"").Replace("{Binding ","").TrimEnd('}')));
        // The Home tab has no group called "File" any more.
        Assert.DoesNotContain(ribbon.Descendants(Presentation+"HeaderedContentControl"),g=>(string?)g.Attribute("Header")=="{I18N {x:Static r:LangKeys.File}}");
        var menu=XDocument.Load(Source("Cadoryx.wpf/MainWindow.xaml")).Descendants(Presentation+"MenuItem").Single(m=>(string?)m.Attribute("Header")=="{I18N {x:Static r:LangKeys.File}}");
        var rows=menu.Elements(Presentation+"MenuItem").Where(m=>m.Attribute("Command") is not null)
            .ToDictionary(m=>((string)m.Attribute("Command")!).Replace("{Binding ","").TrimEnd('}'),m=>((string)m.Attribute("Header")!).Replace("{I18N {x:Static r:LangKeys.","").TrimEnd('}'));
        Assert.Equal(new[]{"New","OpenImport","Save","SaveAs","Export","EngineeringDelivery"},file.Select(command=>rows[command]));
        // The document's resources and the drawing sheets are with the document's commands on the ribbon, once.
        Assert.DoesNotContain("ManageResourcesCommand",rows.Keys);
        Assert.Single(ribbon.Descendants(),e=>(string?)e.Attribute("Command")=="{Binding ManageResourcesCommand}");
        var sheets=Assert.Single(ribbon.Descendants(),e=>(string?)e.Attribute("Command")=="{Binding OpenTechnicalDrawingCommand}");
        Assert.Equal("HomeTab",(string?)sheets.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
    }

    /// <summary>
    /// 2026-12-06 (user: "装配配合要六次按钮加两次点选"): the relations section starts with one "Mate" button (two clicks in the view
    /// follow; AssemblyMateTests has the flow). Solving is one button and done at once; the preview, confirm and cancel of the
    /// solve are in the XAML for the diagnostics runners and not shown; the step-by-step picks are closed until asked for.
    /// </summary>
    [Fact]
    public void TheAssemblyRelationsStartWithOneMateButtonAndSolveWithOne()
    {
        var view=View("AssemblyConstraintsView.xaml");
        var mate=Named(view,"MateButton");
        Assert.Equal("{Binding StartMateCommand}",(string?)mate.Attribute("Command"));Assert.Equal("{Binding MateLabel}",(string?)mate.Attribute("Content"));
        Assert.Equal("{Binding MateHint}",(string?)mate.Attribute("ToolTip"));
        // The first control of the section, and the filled one.
        Assert.Same(mate,Named(view,"RelationsExpander").Descendants(Presentation+"Button").First());
        Assert.Contains("MaterialDesignRaisedButton",(string?)mate.Attribute("Style"));
        Assert.Equal("{Binding SolveAllCommand}",(string?)Named(view,"SolveButton").Attribute("Command"));
        foreach(var name in new[]{"PreviewSolveButton","ConfirmSolveButton","CancelSolveButton"})Assert.Equal("Collapsed",(string?)Named(view,name).Attribute("Visibility"));
        var steps=Named(view,"StepByStepExpander");
        Assert.Equal("False",(string?)steps.Attribute("IsExpanded"));Assert.Equal("{Binding MoreRelationsLabel}",(string?)steps.Attribute("Header"));
        Assert.Contains(steps.Descendants(),e=>(string?)e.Attribute(Xaml+"Name")=="PickReferenceDatumButton");
        var zh=Texts("Strings.zh-CN.resx");
        Assert.Equal("配合：点两个面",zh["AssemblyMate"]);Assert.Contains("Ctrl+Z",zh["AssemblyMateHint"]);Assert.Contains("Esc",zh["AssemblyMateHint"]);
        // 2026-12-06 (review of the day's changes): the mate is on the Assembly tab too, not only in the Properties panel's closed section.
        var ribbon=View("MainRibbonView.xaml");
        var onRibbon=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>(string?)b.Attribute("Command")=="{Binding ActiveDocument.AssemblyConstraints.StartMateCommand}");
        Assert.Equal("AssemblyTab",(string?)onRibbon.Ancestors(Presentation+"TabItem").Single().Attribute(Xaml+"Name"));
        Assert.Contains("RibbonLargeButton",(string?)onRibbon.Attribute("Style"));Assert.Equal("配合",zh["RibbonMate"]);
    }

    /// <summary>
    /// 2026-12-06 (user: "跑的期间再看看操作繁杂可以简化的"): the section values of the Review panel apply as they change, in the
    /// section mode or not, so its "Apply section" is not shown; the fill switch is on the ribbon and in the options, not a third
    /// time in the panel; the options window applies each change at once and has one Close where it had OK, Close and Apply.
    /// </summary>
    [Fact]
    public void TheSectionValuesApplyAsTheyChangeAndTheOptionsHaveOneClose()
    {
        var review=View("DocumentReviewView.xaml");
        Assert.Equal("Collapsed",(string?)Named(review,"ApplySectionButton").Attribute("Visibility"));
        Assert.DoesNotContain(review.Descendants(Presentation+"CheckBox"),c=>(string?)c.Attribute("IsChecked")=="{Binding SectionFillEnabled}");
        var options=View("SectionSettingsWindow.xaml");
        var buttons=options.Descendants(Presentation+"Button").ToList();
        var close=Assert.Single(buttons);Assert.Equal("CloseButton",(string?)close.Attribute(Xaml+"Name"));
        Assert.Equal("True",(string?)close.Attribute("IsCancel"));Assert.Equal("True",(string?)close.Attribute("IsDefault"));
        var code=File.ReadAllText(Source("Cadoryx.ViewModels/DocumentReviewSectionPlanes.cs"))+File.ReadAllText(Source("Cadoryx.ViewModels/DocumentReviewOperations.cs"));
        Assert.DoesNotContain("if(IsViewportSection&&!synchronizingSectionPlanes)ApplySection();}",code);
    }

    /// <summary>The texts nothing names any more after the day's changes are gone from the three language files.</summary>
    [Fact]
    public void TheTextsOfTheRemovedControlsAreGone()
    {
        foreach(var file in new[]{"Strings.resx","Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var texts=Texts(file);
            foreach(var key in new[]{"ConfirmExitMessage","ConfirmExitTitle","LocateSearchResult","ApplyPlacement","RibbonFilletChamfer","RibbonFilletChamferTip","AxonometricMore","AxonometricMoreHint"})
                Assert.False(texts.ContainsKey(key),key+" in "+file);
            // What the search box and the datums' hints say matches what they do now.
            Assert.Contains("Enter",texts["DatumApplyFirstFormat"]);Assert.Contains("Enter",texts["ParameterApplyFirstFormat"]);
        }
        Assert.DoesNotContain("Enter",Texts("Strings.zh-CN.resx")["ModelSearchHint"]);
    }

    /// <summary>
    /// 2026-12-06 (user, on "两个圆角/倒角编辑窗口要不要合并": "也优化"): the ribbon had three entries for rounding and cutting edges,
    /// and one had to know whether the body was a box, a later result or a "contour" to pick the right one. A fillet and a chamfer
    /// are one button each, both the window in which an edge is clicked; the window that takes a box's edges by name is opened
    /// only for a feature made with it.
    /// </summary>
    [Fact]
    public void AFilletAndAChamferAreOneRibbonButtonEach()
    {
        var ribbon=View("MainRibbonView.xaml");
        Assert.DoesNotContain(ribbon.Descendants(),e=>(string?)e.Attribute("Command")=="{Binding LocalFeatureCommand}");
        foreach(var (command,name,tip) in new[]{("ContourFilletCommand","ContourFillet","ContourFilletTip"),("ContourChamferCommand","ContourChamfer","ContourChamferTip")})
        {
            var button=Assert.Single(ribbon.Descendants(Presentation+"Button"),b=>(string?)b.Attribute("Command")=="{Binding "+command+"}");
            Assert.Contains("RibbonLargeButton",(string?)button.Attribute("Style"));
            Assert.Equal("{I18N {x:Static r:LangKeys."+tip+"}}",(string?)button.Attribute("ToolTip"));
            Assert.Contains(button.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("Text")=="{I18N {x:Static r:LangKeys."+name+"}}");
        }
        // Named plainly: "Fillet" and "Chamfer", not "Contour fillet" and "Contour chamfer".
        var zh=Texts("Strings.zh-CN.resx");var en=Texts("Strings.resx");
        Assert.Equal(("圆角","倒角"),(zh["ContourFillet"],zh["ContourChamfer"]));Assert.Equal(("Fillet","Chamfer"),(en["ContourFillet"],en["ContourChamfer"]));
        // A feature made with the other window is still edited in it.
        var main=File.ReadAllText(Source("Cadoryx.ViewModels/MainWindowViewModel.cs"));
        Assert.Contains("new LocalFeatureViewModel(doc.Session,kernel,id)",main);
    }

    /// <summary>
    /// 2026-12-06: the parameter and the datum editors hand the row being typed over before they preview by themselves or by
    /// Enter (ApplyBeforePreviewWindowTests and ExtendedDatumEditorTests have the behaviour). Before, the preview answered "the
    /// edited row is not applied yet: click Apply first". The parameters' "Apply this row" is not shown any more; the datums'
    /// three Apply buttons stay, as binding a sketch or a work plane to a plane needs the plane applied without a preview.
    /// </summary>
    [Theory][InlineData("ParameterEditorWindow.xaml")][InlineData("DatumEditorWindow.xaml")]
    public void TheEditorsWithAnApplyButtonHandTheirFormOverBeforeThePreview(string file)
    {
        var view=View(file);var controls=XNamespace.Get("clr-namespace:Cadoryx.wpf.Controls");
        var mark=Named(view,"ApplyPendingMarker");
        Assert.Equal("True",(string?)mark.Attribute(controls+"DialogKeys.BeforePreview"));Assert.Equal("Collapsed",(string?)mark.Attribute("Visibility"));
        Assert.Equal("{Binding ApplyPendingCommand}",(string?)mark.Attribute("Command"));
        // With the buttons of the keys, so that it is found where they are found.
        Assert.Same(Named(view,"PreviewButton").Parent,mark.Parent);
        if(file.StartsWith("Parameter",StringComparison.Ordinal))Assert.Equal("Collapsed",(string?)Named(view,"ApplyParameterButton").Attribute("Visibility"));
        foreach(var (language,stale) in new[]{("Strings.resx","before preview"),("Strings.zh-CN.resx","预览前"),("Strings.ja-JP.resx","プレビュー前")})
        {
            var texts=Texts(language);
            Assert.DoesNotContain(stale,texts["ParameterSyntaxHint"],StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain(stale,texts["DatumToolsHint"],StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 2026-12-06: a sweep is a section and a path, a loft its stations and their outlines. What comes after them (some forty
    /// controls in the sweep) stood open under them; it is in a section that is closed for a new sweep or loft and open for one
    /// that is edited.
    /// </summary>
    [Fact]
    public void TheSweepsAndTheLoftsFurtherOptionsAreASectionThatStartsClosed()
    {
        var view=View("GuidedEditorWindow.xaml");
        bool In(string expander,string name)=>Named(view,name).Ancestors(Presentation+"Expander").Any(e=>(string?)e.Attribute(Xaml+"Name")==expander);
        foreach(var name in new[]{"CornerPicker","OrientationPicker","EndScaleInput","TwistInput","GuidePicker","SupportKindPicker","SupportFrameEditor","SupportFacePicker","SweepStationsList"})
            Assert.True(In("SweepAdvanced",name),name+" is not among the sweep's further options");
        foreach(var name in new[]{"RuledCheckBox","SpacingPicker","StartPointCheck","EndPointEditor","ContinuityPicker","EndTangentEditor","LoftGuidesList"})
            Assert.True(In("LoftAdvanced",name),name+" is not among the loft's further options");
        // What a sweep and a loft are made of stays in the open.
        foreach(var name in new[]{"NameInput","SectionPicker","PathSketchPicker","PathEdgesList","StationsList","ChannelsList","AssignProfileButton"})
            Assert.Empty(Named(view,name).Ancestors(Presentation+"Expander"));
        Assert.Contains("LangKeys.GuidedSweepAdvanced",(string?)Named(view,"SweepAdvanced").Attribute("Header"));
        Assert.Contains("LangKeys.GuidedLoftAdvanced",(string?)Named(view,"LoftAdvanced").Attribute("Header"));
        // Closed in the XAML (an Expander's default); the window opens them for a feature that is edited.
        Assert.Null(Named(view,"SweepAdvanced").Attribute("IsExpanded"));Assert.Null(Named(view,"LoftAdvanced").Attribute("IsExpanded"));
        Assert.Contains("SweepAdvanced.IsExpanded=LoftAdvanced.IsExpanded=!editor.IsNew;",File.ReadAllText(Source("Cadoryx.wpf/Views/GuidedEditorWindow.xaml.cs")));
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
