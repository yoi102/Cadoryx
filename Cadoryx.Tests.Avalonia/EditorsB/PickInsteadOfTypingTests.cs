using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Views;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsB.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// G8 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09; WPF: EditorWindowTests in PickInsteadOfTypingWindowTests, view models:
/// Editors.MainViewPickTests): the mechanism's joints and loops take their axis from an edge picked in the main view and a cam's lift table
/// is rows, the weldment's path points are picked, and the sheet's outline comes from a sketch.
/// </summary>
public sealed class PickInsteadOfTypingTests
{
    [AvaloniaFact]
    public async Task TheMechanismPicksItsAxesAndShowsACamsLiftsAsRows()
    {
        await using var h=await StartAsync((Block,"Block"),(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
        var window=await h.OpenAsync<MechanismEditorWindow>(h.Main.MechanismCommand);var editor=window.Editor;
        Click(Find<Button>(window,"AddJointButton"));await Settle();
        var pick=Find<Button>(window,"PickJointAxisButton");
        Assert.Same(editor.PickJointAxisCommand,pick.Command);Assert.True(pick.IsEffectivelyEnabled);
        Click(pick);await Settle();
        Assert.True(editor.IsPicking);Assert.True(h.Document.IsModelPickPending);
        h.Document.CancelModelPick();await Until(()=>!editor.IsPicking);
        Assert.Same(editor.PickLoopAxisCommand,Find<Button>(window,"PickLoopAxisButton").Command);
        // A cam's lift table is shown under the relations as rows; a gear has none.
        var cam=new MechanismRelationViewModel{Kind=MechanismRelationKind.Cam};editor.Relations.Add(cam);editor.SelectedRelation=cam;await Settle();
        var panel=Find<StackPanel>(window,"CamTablePanel");
        Assert.True(panel.IsVisible);Assert.Same(cam.CamPoints,Find<DataGrid>(window,"CamTableGrid").ItemsSource);
        Assert.Same(editor.AddCamPointCommand,Find<Button>(window,"AddCamPointButton").Command);
        cam.Kind=MechanismRelationKind.Gear;await Settle();Assert.False(panel.IsVisible);
        // Left as it was, Esc closes it without a question.
        editor.Relations.Remove(cam);editor.RemoveJointCommand.Execute(null);await Settle();
        var closed=Closed(window);Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not close the mechanism.");
    }

    [AvaloniaFact]
    public async Task TheWeldmentsPathPointsArePickedInTheMainView()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<WeldmentEditorWindow>(h.Main.WeldmentCommand);var editor=window.Editor;
        var pick=Find<Button>(window,"PickPathPointsButton");Assert.Same(editor.PickPathPointsCommand,pick.Command);
        Click(pick);await Settle();
        Assert.True(editor.IsPickingPoints);Assert.True(h.Document.IsModelPickPending);Assert.False(pick.IsEffectivelyEnabled);
        h.Document.CancelModelPick();await Until(()=>!editor.IsPickingPoints);await Settle();Assert.True(pick.IsEffectivelyEnabled);
        var closed=Closed(window);Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not close the weldment.");
    }

    [AvaloniaFact]
    public async Task TheSheetsOutlineIsTakenFromASketch()
    {
        await using var h=await StartAsync();
        var window=await h.OpenAsync<SheetMetalEditorWindow>(h.Main.SheetMetalCommand);var editor=window.Editor;
        Assert.Same(editor.OutlineSketches,Find<ComboBox>(window,"SheetOutlineSketchPicker").ItemsSource);
        var use=Find<Button>(window,"UseSketchOutlineButton");Assert.Same(editor.UseSketchOutlineCommand,use.Command);
        // Without a sketch chosen there is nothing to take.
        Assert.False(use.IsEffectivelyEnabled);
        var closed=Closed(window);Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not close the sheet metal.");
    }
}
