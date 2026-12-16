using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (Avalonia: DatumToolPanelTests) in the real main window: the sketch tab's Axis
/// button starts the datum tool, an edge clicked in the view makes an axis along it, drawn orange before Enter and as a datum after it; the
/// Point tool takes a vertex clicked in the view; Esc ends it without a datum.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheDatumToolTakesEdgesAndVerticesClickedInTheViewAndDrawsItsDatums()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Axonometric");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var bounds=document.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds;var top=bounds.Max.Z;
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.SketchTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var tool=document.DatumTool;
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="DatumAxis"));
        await Until(()=>document.IsDatumToolActive&&document.IsModelPickPending,()=>document.ToolStatus);
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16: it stayed there after the tool had ended).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,main.StatusText);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var form=Tree(properties).OfType<DatumToolView>().Single();
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);

        // The middle of an edge of the block's top: an axis along it, drawn orange over the model before Enter.
        int before=viewport.DatumGlyphCount;
        await ClickAt(host,new((bounds.Min.X+bounds.Max.X)/2,bounds.Min.Y,top));
        await Until(()=>tool.References.Count==1,()=>tool.Status+" / "+document.ToolStatus);
        await tool.Previewing;await HiddenDesktop.Settle(80);
        Assert.Equal(DatumRefKind.ModelEdge,tool.References[0].Reference.Kind);
        Assert.Equal(DatumConstructionKind.AlongLine,tool.SelectedKind!.Kind);
        Assert.Equal(DatumGlyphState.Preview,Assert.Single(tool.PreviewGlyphs).State);
        Assert.Equal(before+1,viewport.DatumGlyphCount);
        // Enter, with the keyboard in the panel's kind list closed, makes it.
        var name=(TextBox)form.FindName("NameInput");name.Focus();RaiseKey(name,Key.Enter,preview:true);
        await Until(()=>!document.IsDatumToolActive,()=>tool.Status);await tool.Running;await HiddenDesktop.Settle(80);
        var axis=Assert.Single(document.Session.Snapshot.Datums.Axes.Values);
        Assert.Equal(DatumAxisKind.Construction,axis.Kind);Assert.False(document.IsModelPickPending);
        Assert.Equal(string.Format(Strings.DatumToolMadeFormat,axis.Name),main.StatusText);
        Assert.Equal(1,viewport.DatumGlyphCount);

        // The Point tool takes the block's top corner as a vertex; Esc ends it without a point.
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="DatumPoint"));
        await Until(()=>document.IsDatumToolActive&&document.IsModelPickPending&&document.ModelPickTakesVertices,()=>document.ToolStatus);
        await ClickAt(host,new(bounds.Max.X,bounds.Max.Y,top));
        await Until(()=>tool.References.Count==1,()=>tool.Status+" / "+document.ToolStatus);
        Assert.Equal(DatumRefKind.ModelVertex,tool.References[0].Reference.Kind);
        name.Focus();RaiseKey(name,Key.Escape,preview:true);
        await Until(()=>!document.IsDatumToolActive);await tool.Running;await HiddenDesktop.Settle(80);
        Assert.Empty(document.Session.Snapshot.Datums.Points);Assert.False(form.IsVisible);Assert.Equal(1,viewport.DatumGlyphCount);
        Assert.Equal(Strings.Ready,main.StatusText);
    });
}
