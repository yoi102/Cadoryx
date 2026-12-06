using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Static checks of the main window shell (2026-11-27): every text in all three languages, no control that can never be used, no heading said
/// twice, and the panels, dialogs and settings showing what the user needs (units, scrolling, the default button).
/// </summary>
public sealed class ShellXamlTests
{
    private static readonly XNamespace Presentation="http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static XDocument View(string relative)=>XDocument.Load(Source(Path.Combine("Cadoryx.wpf","Views",relative)));
    private static HashSet<string> Keys(string file)=>XDocument.Load(Source("Cadoryx.Lang/Strings/"+file)).Descendants("data")
        .Where(d=>!string.IsNullOrWhiteSpace((string?)d.Element("value"))).Select(d=>(string)d.Attribute("name")!).ToHashSet();

    [Fact]
    public void EveryTextIsInAllThreeLanguages()
    {
        var english=Keys("Strings.resx");
        Assert.Equal(english.Order(),Keys("Strings.zh-CN.resx").Order());
        Assert.Equal(english.Order(),Keys("Strings.ja-JP.resx").Order());
        // Every key the shell views name exists, and every key the code-made texts use (a typo there only shows the key name).
        var used=new[]{"MainRibbonView.xaml","MainStatusBarView.xaml","ViewportPane.xaml","Dialogs/ExportOptionsDialog.xaml","Settings/ApplicationSettingsView.xaml",
            "Toolboxes/MessagesToolboxView.xaml","Toolboxes/ModelingToolboxView.xaml","Toolboxes/CommandLineToolboxView.xaml","Toolboxes/AiAssistantToolboxView.xaml"}
            .SelectMany(v=>Regex.Matches(File.ReadAllText(Source(Path.Combine("Cadoryx.wpf","Views",v))),@"LangKeys\.(\w+)").Select(m=>m.Groups[1].Value))
            .Concat(["MessageLevelInformation","MessageLevelWarning","MessageLevelError","AiRoleUser","AiRoleAssistant","AiRoleSystem","AiRoleTool","AiRoleError",
                "TerminalKindInfo","TerminalKindAction","TerminalKindError","TerminalKindWarning","TerminalKindInput","TerminalKindOutput"]).Distinct();
        Assert.Empty(used.Except(english));
    }

    /// <summary>
    /// A main-window command with a CanExecute condition is asked again whenever the state changes; otherwise its button keeps the answer it had at
    /// start, before there was a document (2026-12-01: "Sketch on face" stayed disabled for good).
    /// </summary>
    [Fact]
    public void EveryGuardedMainWindowCommandIsRefreshed()
    {
        var folder=Source("Cadoryx.ViewModels");
        var code=string.Concat(Directory.GetFiles(folder,"MainWindowViewModel*.cs").Select(File.ReadAllText));
        var guarded=Regex.Matches(code,@"\[RelayCommand\(CanExecute=nameof\(\w+\)\)\]\s*(?:public|private|internal)\s+(?:async\s+Task|void)\s+(\w+?)(?:Async)?\(")
            .Select(m=>m.Groups[1].Value+"Command").ToHashSet();
        Assert.True(guarded.Count>=30,$"{guarded.Count} guarded commands found");
        var refreshed=Regex.Matches(code,@"(\w+Command)\.NotifyCanExecuteChanged\(\)").Select(m=>m.Groups[1].Value).ToHashSet();
        Assert.Empty(guarded.Except(refreshed).Order());
    }

    /// <summary>The ribbon's button styles (all based on its implicit one) disable a button without a Command; such a button must say itself when it is enabled.</summary>
    [Fact]
    public void ARibbonButtonWithoutACommandIsNotDisabledForGood()
    {
        var ribbon=View("MainRibbonView.xaml");
        var plain=ribbon.Descendants(Presentation+"Button").Where(b=>b.Attribute("Command") is null).ToList();
        Assert.Contains(plain,b=>(string?)b.Attribute(XName.Get("AutomationProperties.AutomationId"))=="ViewMeasureButton");
        Assert.All(plain,b=>Assert.NotNull(b.Attribute("IsEnabled")));
    }

    /// <summary>The viewer cannot switch the frame-rate counter or anti-aliasing, so the settings do not show a checkbox that does nothing.</summary>
    [Fact]
    public void TheSettingsOfferOnlyWhatTheViewerCarriesOut()
    {
        var text=File.ReadAllText(Source("Cadoryx.wpf/Views/Settings/ApplicationSettingsView.xaml"));
        Assert.DoesNotContain("{Binding ShowFramesPerSecond}",text);Assert.DoesNotContain("{Binding IsAntialiasingEnabled}",text);
        // 2026-12-04: a plain click always selects one thing; the default selection mode is no longer a setting.
        Assert.DoesNotContain("SelectionMode",text);
        foreach(var used in new[]{"SelectedProjection","ShowAxes","EnablePreselection","InvertOrbitVerticalAxis","InvertZoom","OrbitSensitivity","SelectedNavigationStyle"})
            Assert.Contains("{Binding "+used+"}",text);
    }

    [Fact]
    public void TheDockedPanelsDoNotRepeatTheirDockHeader()
    {
        Assert.DoesNotContain("LangKeys.ModelingParameters",File.ReadAllText(Source("Cadoryx.wpf/Views/Toolboxes/ModelingToolboxView.xaml")));
        Assert.DoesNotContain("LangKeys.Messages}",File.ReadAllText(Source("Cadoryx.wpf/Views/Toolboxes/MessagesToolboxView.xaml")));
    }

    [Fact]
    public void TheMessagesScrollWrapAndShowTheLevelInTheInterfaceLanguage()
    {
        var view=View("Toolboxes/MessagesToolboxView.xaml");
        var list=Assert.Single(view.Descendants(Presentation+"ItemsControl"));
        Assert.Equal(Presentation+"ScrollViewer",list.Parent!.Name);
        var texts=list.Descendants(Presentation+"TextBlock").ToList();
        Assert.Contains(texts,t=>(string?)t.Attribute("Text")=="{Binding Text}"&&(string?)t.Attribute("TextWrapping")=="Wrap");
        Assert.Contains(texts,t=>((string?)t.Attribute("Text")??"").Contains("MessageLevelConverter",StringComparison.Ordinal));
    }

    [Fact]
    public void TheCommandAndAssistantPanelsShowLocalizedNamesAndExplainTheRemoveButton()
    {
        var command=View("Toolboxes/CommandLineToolboxView.xaml").Descendants(Presentation+"TextBlock").Select(t=>(string?)t.Attribute("Text")).ToList();
        Assert.Contains("{Binding KindLabel}",command);Assert.DoesNotContain("{Binding Kind}",command);
        var assistant=View("Toolboxes/AiAssistantToolboxView.xaml");
        Assert.DoesNotContain(assistant.Descendants(Presentation+"TextBlock"),t=>(string?)t.Attribute("Text")=="{Binding Role}");
        var remove=Assert.Single(assistant.Descendants(Presentation+"Button"),b=>(string?)b.Attribute("Content")=="×");
        Assert.Contains("LangKeys.AiRemoveAttachment",(string?)remove.Attribute("ToolTip"));
    }

    [Fact]
    public void OnlyTheConeTopRadiusMayBeZero()
    {
        var size=Assert.Single(View("Toolboxes/ModelingToolboxView.xaml").Descendants(),e=>(string?)e.Attribute(Xaml+"Name")=="ModelingSizeYInput");
        Assert.Equal("{Binding Document.SizeYMinimum}",(string?)size.Attribute("Minimum"));
    }

    [Fact]
    public void TheSelectionLevelIsOnTheStatusBarAndNotASecondTimeInTheViewportMenu()
    {
        var inputs=Assert.Single(View("MainStatusBarView.xaml").Descendants(),e=>(string?)e.Attribute(Xaml+"Name")=="SelectionLevelInputs");
        Assert.Contains("ActiveDocument.CanChangeSelectionLevel",(string?)inputs.Attribute("IsEnabled"));
        // 2026-12-06: the 3D view's menu had the same three choices under "Selection level"; the status bar's are enough.
        Assert.DoesNotContain(View("ViewportPane.xaml").Descendants(Presentation+"MenuItem"),m=>((string?)m.Attribute("Tag")??"").StartsWith("Selection",StringComparison.Ordinal)&&(string?)m.Attribute("IsCheckable")=="True");
    }

    [Fact]
    public void TheViewportMenuHasNoEnglishPlaceholders()
    {
        var headers=View("ViewportPane.xaml").Descendants(Presentation+"MenuItem").Select(m=>(string?)m.Attribute("Header")).ToList();
        Assert.All(headers,h=>Assert.StartsWith("{I18N",h));
    }

    [Fact]
    public void TheExportDialogExportsOnEnterAndStartsFromRoundNumbers()
    {
        var dialog=View("Dialogs/ExportOptionsDialog.xaml");
        var export=Assert.Single(dialog.Descendants(Presentation+"Button"),b=>((string?)b.Attribute("Content")??"").Contains("LangKeys.Export}",StringComparison.Ordinal));
        Assert.Equal("True",(string?)export.Attribute("IsDefault"));
        var angle=Assert.Single(dialog.Descendants(),e=>(string?)e.Attribute(Xaml+"Name")=="AngleInput");
        Assert.Equal("30",(string?)angle.Attribute("Value"));
        // The labels say their units.
        var values=XDocument.Load(Source("Cadoryx.Lang/Strings/Strings.zh-CN.resx")).Descendants("data").ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
        Assert.Contains("mm",values["LinearDeviation"]);Assert.Contains("°",values["AngularDeviation"]);
        foreach(var key in new[]{"PrimitiveWidth","PrimitiveDepth","PrimitiveHeight","PrimitiveRadius","PrimitiveBottomRadius","PrimitiveTopRadius","PrimitiveMajorRadius","PrimitiveTubeRadius","PrimitiveTopWidth","PositionXYZ"})
            Assert.Contains("mm",values[key]);
    }
}
