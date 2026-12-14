using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Audit of 2026-12-14: the STL import dialog of both interfaces was all English. Every text it shows now comes from the three
/// languages' resources, and the units keep the scale they stand for.
/// </summary>
public sealed partial class ImportOptionsXamlTests
{
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    private static Dictionary<string,string> Texts(string file)=>XDocument.Load(Source("Cadoryx.Lang/Strings/"+file)).Descendants("data")
        .ToDictionary(d=>(string)d.Attribute("name")!,d=>(string)d.Element("value")!);
    [GeneratedRegex(@"LangKeys\.(\w+)")] private static partial Regex LangKey();

    [Theory]
    [InlineData("Cadoryx.wpf/Views/Dialogs/ImportOptionsDialog.xaml","I18N")]
    [InlineData("Cadoryx.Avalonia/Views/Dialogs/ImportOptionsDialog.axaml","l:Tr")]
    public void TheStlDialogShowsNoFixedEnglish(string file,string markup)
    {
        var view=XDocument.Load(Source(file));
        var shown=view.Descendants().SelectMany(e=>e.Attributes()).Where(a=>a.Name.LocalName is "Text" or "Content" or "ToolTip" or "Tip").ToList();
        Assert.NotEmpty(shown);
        Assert.All(shown,a=>Assert.StartsWith("{"+markup+" {x:Static r:LangKeys.",a.Value));
        var keys=shown.Select(a=>LangKey().Match(a.Value).Groups[1].Value).ToHashSet();
        Assert.Superset(new HashSet<string>{"ImportOptionsStlNote","ImportOptionsSourceUnits","ImportUnitMillimeters","ImportUnitCentimeters","ImportUnitMeters","ImportUnitInches","ImportConvertYUpToZUp"},keys);
        foreach(var language in new[]{"Strings.resx","Strings.zh-CN.resx","Strings.ja-JP.resx"})
        {
            var texts=Texts(language);
            Assert.All(keys,key=>Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(key)),$"{key} has no text in {language}"));
        }
        // The units in the order of their scale (the dialog reads the Tag): mm, cm, m, in.
        Assert.Equal(new[]{"1","10","1000","25.4"},view.Descendants().Where(e=>e.Name.LocalName=="ComboBoxItem").Select(e=>(string?)e.Attribute("Tag")));
    }

    [Theory]
    [InlineData("Strings.resx")][InlineData("Strings.zh-CN.resx")][InlineData("Strings.ja-JP.resx")]
    public void TheUnitsAndTheAxisNameTheirSymbols(string file)
    {
        var texts=Texts(file);
        Assert.Contains("(mm",texts["ImportUnitMillimeters"].Replace("（","("));
        Assert.Contains("(cm",texts["ImportUnitCentimeters"].Replace("（","("));
        Assert.Contains("(m",texts["ImportUnitMeters"].Replace("（","("));
        Assert.Contains("(in",texts["ImportUnitInches"].Replace("（","("));
        Assert.Contains("+90°",texts["ImportConvertYUpToZUp"]);
    }

    /// <summary>The AI panel's two buttons had their tooltips only in English (the keys were missing from all three files).</summary>
    [Theory]
    [InlineData("Strings.resx")][InlineData("Strings.zh-CN.resx")][InlineData("Strings.ja-JP.resx")]
    public void TheAiPanelsTextsExistInEveryLanguage(string file)
    {
        var texts=Texts(file);
        foreach(var key in new[]{"AiCaptureViewport","AiUndoLastTurn","AiUndoTurnDoneFormat","AiUndoTurnPartialFormat","AiUndoTurnBlocked","AiUndoTurnGone",
                    "AiViewportCaptureSizeOutOfRange","AiAnalyzeAttachments","AiAttachmentFilesSupported","AiAttachmentFilesImages","AiAttachmentFilesText"})
            Assert.False(string.IsNullOrWhiteSpace(texts.GetValueOrDefault(key)),$"{key} has no text in {file}");
        Assert.Contains("{0}",texts["AiUndoTurnDoneFormat"]);Assert.Contains("{0}",texts["AiUndoTurnPartialFormat"]);
        // The file pickers of both interfaces name the kinds of file from these texts.
        foreach(var codeBehind in new[]{"Cadoryx.wpf/Views/Toolboxes/AiAssistantToolboxView.xaml.cs","Cadoryx.Avalonia/Views/Toolboxes/AiAssistantToolboxView.axaml.cs"})
        {
            var code=File.ReadAllText(Source(codeBehind));
            Assert.DoesNotContain("\"Supported files",code);Assert.DoesNotContain("\"Images",code);
            Assert.Contains("AiAttachmentFilesSupported",code);Assert.Contains("AiAttachmentFilesImages",code);Assert.Contains("AiAttachmentFilesText",code);
        }
    }
}
