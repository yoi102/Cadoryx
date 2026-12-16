using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (Avalonia: SketchedBendToolPanelTests) in the real main window: the sheet-metal
/// group's Sketched bend button starts the tool, its values take the Properties panel, a click on the plate's top face finds the sketch drawn
/// there and the side that stays, Enter bends; the model tree's Edit opens the tool again with the feature's values, and Esc ends it unchanged.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheSketchedBendToolTakesTheFaceClickedInTheViewAndBendsOnEnter()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.4,[],RigidTransform3d.Identity),"Plate"));
        var plate=document.Session.Snapshot.Bodies.Values.Single();
        var draft=new SketchDraft(CadSketch.Create(plate.PartId,"Bend lines",RigidTransform3d.Translate(0,0,2)));draft.AddLine(new(40,0),new(40,60));
        await document.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        document.SelectedSketchId=null;
        await Until(()=>viewport.VisibleBodyCount==1);
        main.SetViewCommand.Execute("Axonometric");await Until(()=>!pane.IsCameraAnimationActive);viewport.FitAll();await HiddenDesktop.Settle(100);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.AdvancedTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var tool=document.SketchedBend;
        await Press(Tree(ribbon).OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)=="SketchedBend"));
        await Until(()=>document.IsSketchedBendActive&&document.IsModelPickPending,()=>document.ToolStatus);
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,main.StatusText);
        var properties=Tree(window).OfType<PropertiesToolboxView>().Single(v=>v.IsVisible);
        var form=Tree(properties).OfType<SketchedBendToolView>().Single();
        Assert.True(form.IsVisible);Assert.False(((FrameworkElement)properties.FindName("SelectionProperties")).IsVisible);

        // A click on the top face, left of the line: the sketch drawn there is taken and that side stays.
        await ClickAt(host,new(15,30,2));
        await Until(()=>tool.FixedPoint is not null,()=>tool.Status+" / "+document.ToolStatus);
        Assert.Equal(draft.Value.Id,tool.Sketch);Assert.True(tool.FixedPoint!.Value.X<40);Assert.Equal(plate.Id,tool.Body);
        Assert.True(((FrameworkElement)form.FindName("BodyField")).IsVisible);
        Assert.Equal(4,((ComboBox)form.FindName("PositionInput")).Items.Count);
        // Enter, with the keyboard in the name box, bends and ends the tool.
        var name=(TextBox)form.FindName("NameInput");name.Focus();RaiseKey(name,Key.Enter,preview:true);
        await Until(()=>!document.IsSketchedBendActive,()=>tool.Status);await tool.Running;await HiddenDesktop.Settle(80);
        var feature=Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalSketchedBendRecipe);
        Assert.False(document.IsModelPickPending);Assert.False(form.IsVisible);
        Assert.Equal(string.Format(Strings.SketchedBendMadeFormat,feature.Name),main.StatusText);
        Assert.Equal(40+1.5862833,document.Session.Snapshot.Bodies[feature.OutputBodyId].Geometry.Bounds.Max.X,4);

        // The model tree's Edit opens the tool with the feature's values; Esc ends it without a change.
        document.EditFeature(feature.Id);await HiddenDesktop.Settle(80);
        Assert.True(document.IsSketchedBendActive);Assert.True(form.IsVisible);Assert.False(((FrameworkElement)form.FindName("NameField")).IsVisible);
        Assert.Equal(90,tool.Angle);
        var flip=(CheckBox)form.FindName("FlipInput");flip.Focus();RaiseKey(flip,Key.Escape,preview:true);
        await Until(()=>!document.IsSketchedBendActive);await tool.Running;
        Assert.Same(feature,document.Session.Snapshot.Features[feature.Id]);Assert.False(form.IsVisible);Assert.Equal(Strings.Ready,main.StatusText);
    });
}
