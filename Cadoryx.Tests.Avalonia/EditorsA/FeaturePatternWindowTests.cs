using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsA.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsA;

/// <summary>
/// "Repeat features" in the pattern editor window (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09), as in the WPF interface
/// (Cadoryx.Tests.Window/FeaturePatternWindowTests.cs): the check box shows the features to tick, the layout picker shows the fields of the
/// chosen layout only, a table takes rows, the copies of a preview are listed to be ticked out, and one Enter keeps the pattern, which opens
/// again in the editor from the tree.
/// </summary>
[Collection(EditorsACollection.Name)]
public sealed class FeaturePatternWindowTests
{
    private static readonly BoxRecipe Plate=new(60,60,5,RigidTransform3d.Identity);

    [AvaloniaFact]
    public async Task RepeatedFeaturesShowTheFieldsOfTheirLayoutListTheirCopiesAndAreKeptWithOneEnter()
    {
        await using var h=await StartAsync((Plate,"Plate"));
        var body=h.Document.Session.Snapshot.Bodies.Values.Single();
        await h.Document.Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,5),new(20,20),2,true,0),"Hole"));
        var window=await h.OpenAsync<RepetitionEditorWindow>(()=>h.Main.EditRepetitionsCommand.ExecuteAsync(null));
        var editor=window.Editor;
        AssertKeysButtonsHidden(window);
        Assert.False(window.SeedList.IsEffectivelyVisible);Assert.True(window.KindPicker.IsEffectivelyVisible);Assert.False(window.PatternKindPicker.IsEffectivelyVisible);
        window.RepeatFeaturesInput.IsChecked=true;await Settle();
        Assert.True(editor.RepeatFeatures);Assert.Equal(editor.Hint,window.HintText.Text);
        Assert.True(window.SeedList.IsEffectivelyVisible);Assert.False(window.KindPicker.IsEffectivelyVisible);Assert.True(window.PatternKindPicker.IsEffectivelyVisible);
        Assert.Equal(1,window.SeedList.ItemCount);Assert.True(window.SecondSymmetricInput.IsEffectivelyVisible);Assert.True(window.CountInput.IsEffectivelyVisible);
        // A table: no count, spacing or layout frame; its rows, and the origin and rotation its X and Y are measured from.
        window.PatternKindPicker.SelectedValue=FeaturePatternKind.Table;await Settle();
        Assert.Equal(FeaturePatternKind.Table,editor.PatternKind);
        Assert.True(window.TableRowList.IsEffectivelyVisible);Assert.False(window.CountInput.IsEffectivelyVisible);Assert.False(window.PickEdgeButton.IsEffectivelyVisible);
        Assert.True(window.OriginXInput.IsEffectivelyVisible);Assert.True(window.ReferencePicker.IsEffectivelyVisible);
        window.AddRowButton.Command!.Execute(null);await Settle();
        Assert.Equal(2,editor.TableRows.Count);Assert.Equal(2,window.TableRowList.ItemCount);
        // A fill of polygons: their size and sides, no seeds and no reference point.
        window.PatternKindPicker.SelectedValue=FeaturePatternKind.Fill;await Settle();
        window.FillShapePicker.SelectedValue=PatternFillShape.Polygon;await Settle();
        Assert.True(window.FillSpacingInput.IsEffectivelyVisible);Assert.True(window.FillSidesInput.IsEffectivelyVisible);Assert.True(window.FillSizeInput.IsEffectivelyVisible);
        Assert.False(window.SeedList.IsEffectivelyVisible);Assert.False(window.ReferencePicker.IsEffectivelyVisible);Assert.False(window.TableRowList.IsEffectivelyVisible);
        // Back to a row of three: the preview lists two copies, and one ticked in the list is left out.
        window.FillShapePicker.SelectedValue=PatternFillShape.Seeds;window.PatternKindPicker.SelectedValue=FeaturePatternKind.Linear;await Settle();
        window.CountInput.Value=3;window.StepInput.Value=10;window.NameInput.Text="Holes";await Settle();
        Assert.Equal(3,editor.Count);Assert.Equal(10,editor.Step);
        await editor.PreviewCommand.ExecuteAsync(null);await Settle();
        Assert.True(editor.CanConfirm,editor.Status);Assert.True(window.CopyList.IsEffectivelyVisible);Assert.Equal(2,window.CopyList.ItemCount);
        await Until(()=>window.CopyList.GetVisualDescendants().OfType<CheckBox>().Any());
        window.CopyList.GetVisualDescendants().OfType<CheckBox>().First().IsChecked=true;await Settle();
        Assert.Equal(1,editor.SkippedCount);Assert.False(editor.CanConfirm);
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        var pattern=h.Document.Session.Snapshot.Features.Values.Single(f=>f.Name=="Holes");
        var recipe=Assert.IsType<FeaturePatternRecipe>(pattern.Recipe);Assert.Single(recipe.Skipped);Assert.Equal(3,recipe.Layout!.Count);

        // From the tree, the pattern opens again in this editor with its values; Esc leaves it as it is.
        var kept=h.Document.Session.Snapshot;
        var again=await h.OpenAsync<RepetitionEditorWindow>(()=>{h.Document.EditFeature(pattern.Id);return Until(()=>EditorWindows.Current is RepetitionEditorWindow {IsVisible:true});});
        Assert.True(again.Editor.RepeatFeatures);Assert.False(again.RepeatFeaturesInput.IsEnabled);Assert.Equal(3,again.Editor.Count);
        again.NameInput.Focus();
        await Press(again,Key.Escape);
        await h.ClosedAsync(again);
        Assert.Same(kept,h.Document.Session.Snapshot);
    }
}
