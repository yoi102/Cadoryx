using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Rendering;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (Avalonia: SheetMetalConversionPanelTests) in the real main window: the advanced
/// tab's Convert to Sheet Metal starts the tool, the top face and the four top edges of a block clicked in the view are drawn over the model
/// (the fixed face, the bends and the four upright rips), a second click takes an edge back, Enter converts the block; opened from the tree
/// the conversion shows its values without a name and Esc ends it unchanged.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task ConvertToSheetMetalTakesAFaceAndEdgesClickedInTheViewAndDrawsWhatTheyMake()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Axonometric");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var bounds=document.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds;var (min,max)=(bounds.Min,bounds.Max);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AdvancedTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var tool=document.SheetMetalConversionTool;
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="SheetMetalConvert"));
        await Until(()=>document.IsSheetMetalConversionActive&&document.IsModelPickPending&&document.ModelPickTakesEdges,()=>document.ToolStatus);
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,main.StatusText);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var form=Tree(properties).OfType<SheetMetalConversionToolView>().Single();
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);

        // The top face as the fixed face, then the middles of its four edges as bends.
        int before=viewport.DatumGlyphCount;double cx=(min.X+max.X)/2,cy=(min.Y+max.Y)/2,top=max.Z;
        await ClickAt(host,new(cx+3,cy+2,top));
        await Until(()=>tool.HasFixedFace,()=>tool.Status+" / "+document.ToolStatus);
        Vector3d[] middles=[new(cx,min.Y,top),new(max.X,cy,top),new(cx,max.Y,top),new(min.X,cy,top)];
        for(int i=0;i<middles.Length;i++)
        {
            await ClickAt(host,middles[i]);int count=i+1;
            await Until(()=>tool.Bends.Count==count&&document.IsModelPickPending,()=>count+" bends: "+tool.Bends.Count+" / "+tool.Status+" / "+document.ToolStatus);
        }
        // A second click on an edge takes it back, a third gives it again.
        await ClickAt(host,middles[0]);
        await Until(()=>tool.Bends.Count==3&&document.IsModelPickPending,()=>tool.Status);
        await ClickAt(host,middles[0]);
        await Until(()=>tool.Bends.Count==4&&document.IsModelPickPending,()=>tool.Status);
        await tool.Previewing;await HiddenDesktop.Settle(80);
        Assert.Equal("",tool.Status);
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Fixed));
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Preview));
        Assert.Equal(4,tool.PreviewGlyphs.Count(g=>g.State==DatumGlyphState.Marked));
        Assert.Equal(before+12,viewport.DatumGlyphCount);

        // Enter, with the keyboard in the name box, converts the block.
        var name=(TextBox)form.FindName("NameInput");name.Focus();RaiseKey(name,Key.Enter,preview:true);
        await Until(()=>!document.IsSheetMetalConversionActive,()=>tool.Status);await tool.Running;await HiddenDesktop.Settle(80);
        var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalConversionRecipe);
        Assert.Equal(4,((SheetMetalConversionRecipe)feature.Recipe).Bends.Length);Assert.False(feature.IsStale);
        Assert.Equal(feature.Id,Assert.Single(document.Session.Snapshot.Bodies.Values).Producer);
        Assert.False(document.IsModelPickPending);Assert.False(form.IsVisible);Assert.Equal(before,viewport.DatumGlyphCount);
        Assert.Equal(string.Format(Strings.SheetMetalConversionDoneFormat,feature.Name),main.StatusText);

        // Opened from the tree: its values without a name, its picks drawn; Esc ends it as it was.
        document.EditFeature(feature.Id);
        await Until(()=>document.IsSheetMetalConversionActive&&tool.IsEditing);await tool.Running;await tool.Previewing;await HiddenDesktop.Settle(80);
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)form.FindName("NameField")).IsVisible);
        Assert.Equal(before+12,viewport.DatumGlyphCount);
        var thickness=(FrameworkElement)form.FindName("ThicknessInput");thickness.Focus();tool.Thickness=3;
        RaiseKey(thickness,Key.Escape,preview:true);
        await Until(()=>!document.IsSheetMetalConversionActive);await HiddenDesktop.Settle(80);
        Assert.Equal(2,((SheetMetalConversionRecipe)document.Session.Snapshot.Features[feature.Id].Recipe).Thickness);
        Assert.False(form.IsVisible);Assert.Equal(before,viewport.DatumGlyphCount);
    });
}
