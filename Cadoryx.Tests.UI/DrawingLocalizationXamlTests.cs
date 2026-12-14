using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-14: the drawing window, the export dialog and the delivery window name their controls in the interface language in both
/// interfaces ("Fit", "Defer 3D updates", the PMI choice and the drawing files were English in the Chinese and Japanese interfaces).
/// </summary>
public sealed class DrawingLocalizationXamlTests
{
    private static readonly XNamespace Xaml="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Repository([CallerFilePath] string source="")=>Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!,".."));

    public static TheoryData<string,string,string,string,string> Controls=>new()
    {
        {"Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml","x:Name","FitSheetButton","Content","Fit"},
        {"Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml","x:Name","DeferUpdatesCheck","Content","DrawingDeferUpdates"},
        {"Cadoryx.wpf/Views/TechnicalDrawingWindow.xaml","x:Name","DeferUpdatesCheck","ToolTip","DrawingDeferUpdatesHint"},
        {"Cadoryx.Avalonia/Views/TechnicalDrawingWindow.axaml","Name","FitSheetButton","Content","Fit"},
        {"Cadoryx.Avalonia/Views/TechnicalDrawingWindow.axaml","Name","DeferUpdatesCheck","Content","DrawingDeferUpdates"},
        {"Cadoryx.Avalonia/Views/TechnicalDrawingWindow.axaml","Name","DeferUpdatesCheck","ToolTip.Tip","DrawingDeferUpdatesHint"},
        {"Cadoryx.wpf/Views/Dialogs/ExportOptionsDialog.xaml","x:Name","PmiCheck","Content","ExportIncludePmi"},
        {"Cadoryx.Avalonia/Views/Dialogs/ExportOptionsDialog.axaml","Name","PmiCheck","Content","ExportIncludePmi"},
        {"Cadoryx.wpf/Views/DeliveryWindow.xaml","IsChecked","{Binding IncludeDrawingPdf}","Content","DeliveryDrawingPdf"},
        {"Cadoryx.wpf/Views/DeliveryWindow.xaml","IsChecked","{Binding IncludeDrawingDxf}","Content","DeliveryDrawingDxf"},
        {"Cadoryx.Avalonia/Views/DeliveryWindow.axaml","Name","DrawingPdfCheck","Content","DeliveryDrawingPdf"},
        {"Cadoryx.Avalonia/Views/DeliveryWindow.axaml","Name","DrawingDxfCheck","Content","DeliveryDrawingDxf"},
    };

    [Theory]
    [MemberData(nameof(Controls))]
    public void TheControlIsNamedInTheInterfaceLanguage(string file,string by,string value,string attribute,string key)
    {
        var element=XDocument.Load(Path.Combine(Repository(),file)).Descendants()
            .Single(e=>(string?)e.Attribute(by=="x:Name"?Xaml+"Name":XName.Get(by))==value);
        string markup=file.EndsWith(".axaml",StringComparison.Ordinal)?"l:Tr":"I18N";
        Assert.Equal("{"+markup+" {x:Static r:LangKeys."+key+"}}",(string?)element.Attribute(XName.Get(attribute)));
    }

    [Fact]
    public void TheNewTextsAreWrittenInEveryLanguage()
    {
        string[] keys=["DrawingFitSheet","DrawingZoomActualSize","DrawingDeferUpdates","DrawingDeferUpdatesHint","DrawingTemplateFileType",
            "ExportIncludePmi","DeliveryDrawingPdf","DeliveryDrawingDxf","DeliveryDrawingsLeftOut"];
        foreach(var key in keys)
        {
            var english=Strings.ResourceManager.GetString(key,CultureInfo.GetCultureInfo("en-US"));
            Assert.False(string.IsNullOrWhiteSpace(english),key);
            foreach(var culture in new[]{"zh-CN","ja-JP"})
            {
                var text=Strings.ResourceManager.GetString(key,CultureInfo.GetCultureInfo(culture));
                Assert.False(string.IsNullOrWhiteSpace(text),key+" "+culture);
                Assert.NotEqual(english,text);
            }
        }
    }

    [Fact]
    public void TheDrawingWindowCodeWritesNoEnglishMenuRowsOrFileTypes()
    {
        // "Fit sheet" and "Zoom 100%" were menu rows written in English in the code of both drawing windows, as was the template file type.
        var files=new[]{"Cadoryx.wpf/Views","Cadoryx.Avalonia/Views"}
            .SelectMany(d=>Directory.GetFiles(Path.Combine(Repository(),d),"TechnicalDrawing*.cs")).ToArray();
        Assert.NotEmpty(files);
        var literal=new Regex("Header\\s*=\\s*\\$?\"|\"Cadoryx template\\|");
        var found=files.Where(f=>literal.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToArray();
        Assert.True(found.Length==0,"English written in: "+string.Join(", ",found));
    }
}
