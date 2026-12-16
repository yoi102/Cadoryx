using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.Commands;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// Sketched bend (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5; WPF: SketchedBendToolWindowTests) in the real main window: the
/// sheet-metal group's button starts the tool, its values take the Properties panel, a face picked in the view finds the sketch drawn on it
/// and the side that stays, Enter bends; the model tree's Edit opens the tool again with the feature's values, and Esc ends it unchanged.
/// </summary>
public sealed class SketchedBendToolPanelTests
{
    [AvaloniaFact]
    public async Task TheSketchedBendToolTakesThePickedFaceShowsItsValuesInThePropertiesPanelAndBendsOnEnter()
    {
        await using var session=await PanelSession.OpenAsync();
        var document=session.Document;var tool=document.SketchedBend;
        await document.Session.ExecuteAsync(new AddBodyCommand(new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,.4,[],RigidTransform3d.Identity),"Plate"));
        var plate=session.Body("Plate");
        var draft=new SketchDraft(CadSketch.Create(plate.PartId,"Bend lines",RigidTransform3d.Translate(0,0,2)));draft.AddLine(new(40,0),new(40,60));
        await document.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        document.SelectedSketchId=null;
        await PanelSession.Settle();

        // The sheet-metal group's button starts the tool; the view waits for a face.
        var button=Shell.ShellUi.ById<Button>(session.Window,"SketchedBend");
        Assert.Same(tool.StartCommand,button.Command);
        button.Command!.Execute(null);
        await PanelSession.Until(()=>document.IsSketchedBendActive&&document.IsModelPickPending,"the tool to wait for a pick");
        // What it asks for is in the status bar, and only as long as it waits (2026-12-16).
        Assert.NotNull(document.ToolPrompt);Assert.Equal(document.ToolPrompt,session.Main.StatusText);
        await PanelSession.Settle();
        var view=session.View<PropertiesToolboxView>();
        var form=PanelSession.Named<SketchedBendToolView>(view,"SketchedBendTool");
        Assert.Same(tool,form.DataContext);
        Assert.True(PanelSession.Shown(form));Assert.False(PanelSession.Shown(PanelSession.Named<StackPanel>(view,"SelectionProperties")));
        Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"BodyField")));

        // The top face picked left of the line: the sketch drawn there is taken and that side stays.
        var path=document.Session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==plate.PartId).Path;
        document.ReceiveModelPick(new ModelPick(path,plate.Id,0,"",new(15,30,2),new(15,30,2)));
        await PanelSession.Until(()=>tool.FixedPoint is not null,()=>tool.Status+" / "+document.ToolStatus);
        await PanelSession.Settle();
        Assert.Equal(draft.Value.Id,tool.Sketch);Assert.Equal(new Point2d(15,30),tool.FixedPoint);Assert.Equal(plate.Id,tool.Body);
        Assert.True(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"BodyField")));
        Assert.Equal(4,PanelSession.Named<ComboBox>(form,"PositionInput").ItemCount);

        // Enter (here with the keyboard in the name box) bends and ends the tool.
        await session.PressAsync(PanelSession.Named<TextBox>(form,"NameInput"),Key.Enter);
        await PanelSession.Until(()=>!document.IsSketchedBendActive,()=>"Enter to bend: "+tool.Status);
        await tool.Running;await PanelSession.Settle();
        var feature=Assert.Single(document.Session.Snapshot.Features.Values,f=>f.Recipe is SheetMetalSketchedBendRecipe);
        Assert.False(document.IsModelPickPending);Assert.False(PanelSession.Shown(form));
        Assert.Equal(string.Format(Strings.SketchedBendMadeFormat,feature.Name),session.Main.StatusText);
        Assert.Equal(40+1.5862833,document.Session.Snapshot.Bodies[feature.OutputBodyId].Geometry.Bounds.Max.X,4);

        // The model tree's Edit opens the tool with the feature's values; Esc ends it without a change.
        document.EditFeature(feature.Id);await PanelSession.Settle();
        Assert.True(document.IsSketchedBendActive);Assert.True(PanelSession.Shown(form));
        Assert.False(PanelSession.Shown(PanelSession.Named<HeaderedContentControl>(form,"NameField")));
        Assert.Equal(90,tool.Angle);
        await session.PressAsync(PanelSession.Named<CheckBox>(form,"FlipInput"),Key.Escape);
        await PanelSession.Until(()=>!document.IsSketchedBendActive,"Esc to end the tool");
        await tool.Running;
        Assert.Same(feature,document.Session.Snapshot.Features[feature.Id]);Assert.False(PanelSession.Shown(form));
        Assert.Equal(Strings.Ready,session.Main.StatusText);
    }
}
