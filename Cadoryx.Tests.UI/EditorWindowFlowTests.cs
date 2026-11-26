using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Editor windows have one way of opening (2026-11-27): every host shows its window with EditorWindows.ShowAsync, modeless beside the viewport,
/// and the main view model opens every one of them through RunEditorAsync, which keeps the document from changing until the editor closes.
/// </summary>
public sealed class EditorWindowFlowTests
{
    private static string Source(string relative,[CallerFilePath] string source="")=>Path.Combine(Path.GetDirectoryName(source)!,"..",relative);
    /// <summary>The window pickers inside the sketch editor stay modal to it; the delivery and settings dialogs return an answer.</summary>
    private static readonly string[] Modal=["SketchNativeProjectionWindow","SketchRegionSourceSelectionWindow","DeliveryWindow"];

    [Fact]
    public void EveryEditorHostOpensItsWindowModelessThroughOnePath()
    {
        var hosts=Directory.GetFiles(Source("Cadoryx.wpf/Views"),"*.xaml.cs").Select(f=>(Name:Path.GetFileName(f),Text:File.ReadAllText(f)))
            .Where(f=>Regex.IsMatch(f.Text,@"class \w+Host\s*:\s*I\w+Host")).ToArray();
        Assert.True(hosts.Length>=20,$"{hosts.Length} hosts");
        foreach(var (name,text) in hosts.Where(h=>!Modal.Any(m=>h.Name.StartsWith(m,StringComparison.Ordinal))))
        {
            Assert.Contains("EditorWindows.ShowAsync(",text);
            Assert.DoesNotMatch(@"new \w+Window\([^)]*\)\{Owner=[^}]*\}\.ShowDialog\(",text);
            Assert.False(Regex.IsMatch(text,@"window\.ShowDialog\(\);return Task\.CompletedTask"),name);
        }
    }

    [Fact]
    public void TheMainViewModelOpensEveryEditorThroughRunEditorAsync()
    {
        var text=string.Concat(Directory.GetFiles(Source("Cadoryx.ViewModels"),"MainWindow*.cs").Select(File.ReadAllText));
        var shows=Regex.Matches(text,@"await (\w+)\(.{0,220}?\b(\w+)\.ShowAsync\(").Select(m=>(Runner:m.Groups[1].Value,Host:m.Groups[2].Value)).ToArray();
        Assert.True(shows.Length>=30,$"{shows.Length} editors found");
        // The settings and delivery dialogs are modal and answer before anything else happens.
        foreach(var (runner,host) in shows.Where(s=>s.Host is not ("documentSettingsHost" or "deliveryHost" or "recoveryDialog" or "resourcesDialog")))
            Assert.True(runner=="RunEditorAsync",$"{host} is opened through {runner}.");
    }
}
