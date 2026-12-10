using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using MahApps.Metro.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, as Cadoryx.Tests.Avalonia's SheetMetalFormPanelTests) in the real main window:
/// the Form button of the sheet-metal group starts the forming tool, its values are in the Properties panel's tool form (by the tool
/// chosen), the face and the places are clicked in the 3D view, Enter in the view keeps the form, the tree opens it again and Esc closes it.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static SheetMetalRecipe FormPlate=>new([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.44,[],RigidTransform3d.Identity);

    [ViewportFact]
    public Task TheFormToolTakesItsFaceAndPlacesFromTheViewAndEnterKeepsIt()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(FormPlate,"Plate"));await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var modeling=(ModelingToolboxView)properties.FindName("ModelingParameters");
        T Named<T>(string name) where T:FrameworkElement=>Assert.IsType<T>(modeling.FindName(name),false);

        // The button of the sheet-metal group starts the tool; the form shows its values in place of a new body's position and target.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AdvancedTab.IsSelected=true;await HiddenDesktop.Settle(80);
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="SheetMetalForm"));
        await Until(()=>document.IsSheetMetalFormTool&&document.IsModelPickPending,()=>document.ToolStatus);await HiddenDesktop.Settle(200);
        Assert.True(Named<FrameworkElement>("SheetMetalFormSection").IsVisible);
        Assert.False(Named<FrameworkElement>("ModelingPositionRow").IsVisible);Assert.False(Named<FrameworkElement>("CreationTargetExpander").IsVisible);
        var tool=Named<ComboBox>("SheetMetalFormToolInput");Assert.Equal("Dimple",tool.SelectedValue);Assert.Equal(4,tool.Items.Count);
        Assert.True(Named<FrameworkElement>("SheetMetalFormDraftInput").IsVisible);Assert.False(Named<FrameworkElement>("SheetMetalFormLengthInput").IsVisible);
        tool.SelectedValue="Louver";await HiddenDesktop.Settle(200);
        Assert.Equal("Louver",document.SheetMetalFormTool);
        Assert.True(Named<FrameworkElement>("SheetMetalFormLengthInput").IsVisible);Assert.False(Named<FrameworkElement>("SheetMetalFormDiameterInput").IsVisible);
        tool.SelectedValue="Dimple";await HiddenDesktop.Settle(200);

        // The face and two places clicked on the plate's top in the view.
        double top=document.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds.Max.Z;
        await ClickAt(host,new(30,30,top));
        await Until(()=>document.SheetMetalFormPoints.Count==1&&document.IsModelPickPending&&!document.IsWorking,()=>document.ToolStatus);
        await HiddenDesktop.Settle(200);
        Assert.True(document.HasSheetMetalFormFace);Assert.Contains("Plate",Named<TextBlock>("SheetMetalFormPlacementText").Text);
        // The view shows the preview by now: the second click lands on its formed body, which the document does not have yet.
        Assert.True(document.HasPreview,document.ToolStatus);
        await ClickAt(host,new(70,30,top));
        await Until(()=>document.SheetMetalFormPoints.Count==2&&document.IsModelPickPending&&!document.IsWorking,
            ()=>document.SheetMetalFormPoints.Count+" places; "+document.ToolStatus);
        Named<NumericUpDown>("SheetMetalFormHeightInput").Value=5;await HiddenDesktop.Settle();Assert.Equal(5,document.SheetMetalFormHeight);

        // Enter in the view keeps it.
        pane.Shortcut(new(0x0D,0));
        await Until(()=>document.Session.Snapshot.Features.Values.Any(f=>f.Recipe is SheetMetalFormRecipe),()=>"Enter did not keep the form: "+document.ToolStatus);
        await HiddenDesktop.Settle(200);
        var feature=document.Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalFormRecipe);var recipe=(SheetMetalFormRecipe)feature.Recipe;
        Assert.Equal((SheetMetalFormTool.Dimple,2,5.0),(recipe.Tool,recipe.Points.Length,recipe.Height));
        Assert.Equal(CadModelingMode.None,document.ModelingMode);Assert.False(Named<FrameworkElement>("SheetMetalFormSection").IsVisible);

        // Opened from the tree, the form shows its values again; Esc in the view closes it as it was.
        var kept=document.Session.Snapshot;
        document.EditFeature(feature.Id);await HiddenDesktop.Settle(300);
        Assert.True(Named<FrameworkElement>("SheetMetalFormSection").IsVisible);Assert.Equal(5,Named<NumericUpDown>("SheetMetalFormHeightInput").Value);
        Assert.Equal(2,document.SheetMetalFormPoints.Count);
        pane.Shortcut(new(0x1B,0));await HiddenDesktop.Settle(300);
        Assert.Null(document.EditingFeature);Assert.Same(kept,document.Session.Snapshot);
    });
}
