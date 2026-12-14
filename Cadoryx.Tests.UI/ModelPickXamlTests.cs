using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The editors that took typed positions and directions offer a pick in the main view (2026-12-01), and the main view hands a pick to
/// the editor waiting for it before any other waiting pick; Esc there ends it.
/// </summary>
public sealed class ModelPickXamlTests
{
    private static readonly XNamespace X="http://schemas.microsoft.com/winfx/2006/xaml";
    private static string Source(string relative,[CallerFilePath] string source="")=>File.ReadAllText(Path.Combine(Path.GetDirectoryName(source)!,"..",relative));

    [Theory]
    [InlineData("HoleEditorWindow","PickPositionButton","PickPositionCommand",null)]
    [InlineData("HoleEditorWindow","AddHolePositionButton","AddPositionCommand",null)]
    [InlineData("StandardPartWindow","PickPositionButton","PickPositionCommand",null)]
    [InlineData("ThreadFeatureEditorWindow","PickFaceButton","PickFaceCommand",null)]
    [InlineData("RepetitionEditorWindow","PickEdgeButton","PickReferenceCommand","Edge")]
    [InlineData("RepetitionEditorWindow","PickFaceButton","PickReferenceCommand","Face")]
    [InlineData("AssemblyRepetitionEditorWindow","PickEdgeButton","PickReferenceCommand","Edge")]
    [InlineData("AssemblyRepetitionEditorWindow","PickFaceButton","PickReferenceCommand","Face")]
    public void TheEditorOffersThePickInTheMainView(string view,string button,string command,string? parameter)
    {
        var root=XDocument.Parse(Source(Path.Combine("Cadoryx.wpf","Views",view+".xaml"))).Root!;
        var element=Assert.Single(root.Descendants(),e=>(string?)e.Attribute(X+"Name")==button);
        Assert.Equal("{Binding "+command+"}",(string?)element.Attribute("Command"));
        Assert.Equal(parameter,(string?)element.Attribute("CommandParameter"));
        Assert.Contains("LangKeys.",(string?)element.Attribute("Content"));
    }

    /// <summary>The pick sits right under the hint on the frame, which stays (a stray placeholder once stood in its place).</summary>
    [Theory][InlineData("HoleEditorWindow","HoleFrameHint")][InlineData("RepetitionEditorWindow","RepetitionFrameHint")][InlineData("AssemblyRepetitionEditorWindow","AssemblyPatternFrameHint")]
    public void ThePickSitsUnderTheFrameHint(string view,string hint)
    {
        var root=XDocument.Parse(Source(Path.Combine("Cadoryx.wpf","Views",view+".xaml"))).Root!;
        var button=root.Descendants().First(e=>((string?)e.Attribute(X+"Name"))?.StartsWith("Pick",StringComparison.Ordinal)==true);
        var row=button.Parent!.Attribute("Orientation")?.Value=="Horizontal"?button.Parent:button;
        Assert.Contains("LangKeys."+hint+"}",(string?)((XElement)row.PreviousNode!).Attribute("Text"));
        Assert.DoesNotContain(root.Descendants(),e=>(string?)e.Attribute("Text")=="HINT");
    }

    [Fact]
    public void TheMainViewHandsItsPickToTheWaitingEditorFirstAndEscEndsIt()
    {
        var pane=Source(Path.Combine("Cadoryx.wpf","Views","ViewportPane.xaml.cs"));
        Assert.Contains("vm.ModelPickRequested+=OnDatumPickRequested;",pane);Assert.Contains("vm.ModelPickRequested-=OnDatumPickRequested",pane);
        int picked=pane.IndexOf("private async void OnAssemblyDatumSelected",StringComparison.Ordinal);
        Assert.True(picked>0);
        Assert.True(pane.IndexOf("vm.IsModelPickPending",picked,StringComparison.Ordinal) is int model and >0&&model<pane.IndexOf("vm.IsSketchFacePickPending",picked,StringComparison.Ordinal));
        int rejected=pane.IndexOf("private void OnAssemblyDatumPickRejected",StringComparison.Ordinal);
        Assert.True(pane.IndexOf("IsModelPickPending",rejected,StringComparison.Ordinal) is int kept and >0&&kept<pane.IndexOf("IsSketchFacePickPending",rejected,StringComparison.Ordinal));
        Assert.Contains("document?.CancelModelPick();",pane);
    }
}
