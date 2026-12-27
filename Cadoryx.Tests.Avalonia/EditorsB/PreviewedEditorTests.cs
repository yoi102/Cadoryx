using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsB.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>
/// The editors that preview and keep (sweep and loft, face features, contour fillets, surfaces, sheet metal, weldments, local features),
/// opened by the main view model's commands through their hosts: they show the view model's values, have no Preview, Confirm and Cancel
/// buttons in sight but the line that names the keys, one Enter previews and keeps, and Esc cancels (Cadoryx.Tests.Window's
/// EditorKeysWindowTests and EditorWindowTests for the WPF windows).
/// </summary>
public sealed class PreviewedEditorTests
{
    [AvaloniaFact]
    public async Task SheetMetalShowsItsValuesAndOneEnterPreviewsAndKeeps()
    {
        await using var h=await StartAsync();
        var window=await h.OpenAsync<SheetMetalEditorWindow>(h.Main.SheetMetalCommand);
        var editor=window.Editor;
        Assert.Same(editor,window.DataContext);
        AssertKeysInsteadOfButtons(window);
        Assert.True(Find<Button>(window,"FitViewButton").IsVisible);
        Assert.IsType<OcctViewportHost>(Find<Border>(window,"ViewportContainer").Child);
        // The view model's values in the window.
        Assert.Equal(editor.ObjectName,Find<TextBox>(window,"SheetNameInput").Text);
        Assert.Equal(DoubleDecimalConverter.Written(editor.Thickness),Find<NumericUpDown>(window,"SheetThicknessInput").Value);
        Assert.Equal(DoubleDecimalConverter.Written(editor.KFactor),Find<NumericUpDown>(window,"SheetKInput").Value);
        Assert.Equal(editor.Flat,Find<CheckBox>(window,"SheetFlatCheck").IsChecked);
        Assert.Same(editor.OutlinePoints,Find<DataGrid>(window,"SheetOutlineGrid").ItemsSource);
        var grid=Find<DataGrid>(window,"SheetFlangeGrid");
        Assert.Same(editor.Flanges,grid.ItemsSource);Assert.Equal(4,editor.Flanges.Count);
        // The direction of each flange is chosen in its row from the editor's directions (WPF: a combo-box column).
        await Settle();
        var directions=grid.GetVisualDescendants().OfType<ComboBox>().ToArray();
        Assert.NotEmpty(directions);
        Assert.All(directions,d=>{Assert.Same(editor.Directions,d.ItemsSource);Assert.Equal(((SheetMetalFlangeViewModel)d.DataContext!).Direction,d.SelectedValue);});
        // A flange is removed through the grid's row and the Delete button; a value changed reaches the bend table.
        for(int i=3;i>=1;i--){grid.SelectedIndex=i;await Settle(20);Assert.Same(editor.Flanges[i],editor.SelectedFlange);Click(Find<Button>(window,"RemoveFlangeButton"));}
        Assert.Single(editor.Flanges);
        editor.Flanges[0].EndRadius=9;await Settle();
        Assert.Contains("9",Find<TextBox>(window,"SheetBendTable").Text);
        Assert.False(editor.CanConfirm);
        // One Enter: the preview is calculated, and when it is there it is kept. The window closes.
        var closed=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(closed,()=>"One Enter did not preview and keep: "+editor.Status);
        Assert.Equal(9,Assert.IsType<SheetMetalRecipe>(h.Document.Session.Snapshot.Features.Values.Single().Recipe).Flanges.Single().EndRadius);
        await Until(()=>!h.Main.IsEditorOpen);Assert.Null(EditorWindows.Current);
    }

    [AvaloniaFact]
    public async Task EscCancelsASheetAndEnterDoesNotKeepWhatCannotBePreviewed()
    {
        await using var h=await StartAsync();
        var window=await h.OpenAsync<SheetMetalEditorWindow>(h.Main.SheetMetalCommand);
        var editor=window.Editor;
        // An outline that is none: Enter calculates, the editor says what is wrong, and nothing is kept; the window stays.
        editor.Outline="0,0; 10";await Settle();
        Press(window,PhysicalKey.Enter);
        await Until(()=>!editor.IsWorking&&editor.Status.Length>0,()=>editor.Status);await Settle(200);
        Assert.True(window.IsVisible);Assert.False(editor.CanConfirm);Assert.Empty(h.Document.Session.Snapshot.Features);
        Assert.Contains(Controls(window).OfType<TextBlock>(),t=>t.Text==editor.Status&&t.IsEffectivelyVisible);
        // Esc cancels: the window closes and nothing is committed.
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the editor.");
        Assert.Empty(h.Document.Session.Snapshot.Features);
        await Until(()=>!h.Main.IsEditorOpen);
    }

    [AvaloniaFact]
    public async Task A3DSketchNamesItsConflictsAndEnterKeepsItWhenTheyAreGone()
    {
        await using var h=await StartAsync();
        var window=await h.OpenAsync<WeldmentEditorWindow>(h.Main.WeldmentCommand,"Sketch3D");
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.Equal(WeldmentMode.Sketch3D,editor.Mode);
        Assert.Equal(WeldmentMode.Sketch3D,Find<ComboBox>(window,"WeldmentModePicker").SelectedValue);
        Assert.True(Find<ListBox>(window,"Sketch3DConstraintList").IsEffectivelyVisible);
        Assert.False(Find<NumericUpDown>(window,"WeldmentWidthInput").IsEffectivelyVisible);
        editor.Path="0,0,0; 100,0,0; 100,50,0";editor.BendRadius=0;editor.Constraints="length 0 100; length 0 120";await Settle();
        Assert.Same(editor.PathPoints,Find<DataGrid>(window,"WeldmentPathGrid").ItemsSource);Assert.Equal(3,editor.PathPoints.Count);
        Press(window,PhysicalKey.Enter);
        await Until(()=>!editor.IsWorking&&editor.Status.Length>0,()=>editor.Status);await Settle(200);
        // The conflicting constraints are named as the constraint list names them (2026-12-01).
        var named=string.Join(Cadoryx.Lang.Strings.Strings.Sketch3DConstraintSeparator,new Sketch3DConstraint[]{new(Sketch3DConstraintKind.Length,0,-1,100),new(Sketch3DConstraintKind.Length,0,-1,120)}.Select(WeldmentEditorViewModel.Describe));
        Assert.Contains(Controls(window).OfType<TextBlock>(),t=>t.IsEffectivelyVisible&&(t.Text?.Contains(named)??false));
        Assert.True(window.IsVisible);Assert.Empty(h.Document.Session.Snapshot.Bodies);
        editor.Constraints="fix 0; length 0 120; planez 2 10";await Settle();
        var closed=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(closed,()=>"Enter did not keep the sketch: "+editor.Status);
        Assert.Single(h.Document.Session.Snapshot.Bodies);
    }

    [AvaloniaFact]
    public async Task ASolidOffsetShowsItsSourceAndOneEnterKeepsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<FaceFeatureEditorWindow>(h.Main.SolidOffsetCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.True(editor.IsOffset);
        Assert.NotNull(editor.SelectedSource);Assert.Same(editor.SelectedSource,Find<ComboBox>(window,"SourcePicker").SelectedItem);
        Assert.Equal(DoubleDecimalConverter.Written(editor.OffsetDistance),Find<NumericUpDown>(window,"OffsetDistanceInput").Value);
        Assert.True(Find<NumericUpDown>(window,"OffsetDistanceInput").IsEffectivelyVisible);
        Assert.False(Find<NumericUpDown>(window,"ThicknessInput").IsEffectivelyVisible);
        // A value typed in the box reaches the view model.
        Find<NumericUpDown>(window,"OffsetDistanceInput").Value=2;await Settle();
        Assert.Equal(2,editor.OffsetDistance);
        var closed=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(closed,()=>"One Enter did not preview and keep: "+editor.Status);
        Assert.Equal(2,Assert.Single(h.Document.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<SolidOffsetRecipe>()).Distance);
    }

    [AvaloniaFact]
    public async Task AShellWithoutFacesIsNotKeptByEnterAndEscCancelsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var before=h.Document.Session.Snapshot;
        var window=await h.OpenAsync<FaceFeatureEditorWindow>(h.Main.ShellCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.True(editor.IsShell);
        Assert.Equal(DoubleDecimalConverter.Written(editor.Thickness),Find<NumericUpDown>(window,"ThicknessInput").Value);
        Assert.True(Find<CheckBox>(window,"OutwardCheck").IsEffectivelyVisible);Assert.Equal(editor.Outward,Find<CheckBox>(window,"OutwardCheck").IsChecked);
        Assert.False(Find<ListBox>(window,"WallList").IsEffectivelyVisible);
        editor.PicksWalls=true;await Settle();Assert.True(Find<ListBox>(window,"WallList").IsEffectivelyVisible);
        Press(window,PhysicalKey.Enter);await Settle(300);
        await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.True(window.IsVisible);Assert.Same(before,h.Document.Session.Snapshot);
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the shell.");
        Assert.Same(before,h.Document.Session.Snapshot);
    }

    /// <summary>
    /// 2026-12-16: "along the normals" is the first row of the ways to move faces and chosen like the others: after a move was chosen, the
    /// faces can be offset again. Its value is null in the view model, and a list keeps null to itself (ListValueConverter), so the list is
    /// bound by its row.
    /// </summary>
    [AvaloniaFact]
    public async Task FacesToBeMovedCanBeOffsetAlongTheirNormalsAgain()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<FaceFeatureEditorWindow>(h.Main.OffsetFacesCommand);
        var editor=window.Editor;var ways=Find<ComboBox>(window,"MoveKindChoice");
        Assert.Null(editor.MoveKind);Assert.True(editor.IsMoveOffset);Assert.Equal(0,ways.SelectedIndex);
        Assert.False(Find<NumericUpDown>(window,"MoveXInput").IsEffectivelyVisible);
        ways.SelectedIndex=1;await Settle();
        Assert.Equal(FaceMoveKind.Translate,editor.MoveKind);Assert.True(Find<NumericUpDown>(window,"MoveXInput").IsEffectivelyVisible);
        ways.SelectedIndex=0;await Settle();
        Assert.Null(editor.MoveKind);Assert.True(editor.IsMoveOffset);Assert.Equal(0,ways.SelectedIndex);
        Assert.False(Find<NumericUpDown>(window,"MoveXInput").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task ALocalFilletOnAPickedEdgeIsKeptByOneEnter()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<LocalFeatureWindow>(h.Main.LocalFeatureCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.NotNull(editor.SelectedBox);Assert.Same(editor.SelectedBox,Find<ComboBox>(window,"BoxPicker").SelectedItem);
        Assert.Equal(DoubleDecimalConverter.Written(editor.Size),Find<NumericUpDown>(window,"SizeInput").Value);
        Assert.Equal(editor.SelectionKind,Find<ComboBox>(window,"SelectionKindPicker").SelectedValue);
        // The edge as the editor's own 3D view reports a click on it (the native view is not made on the headless platform).
        editor.Pick(BoxBoundary.XMax,BoxBoundary.ZMax);await Settle();
        Assert.True(editor.CanPreview,editor.Status);
        var closed=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(closed,()=>"One Enter did not preview and keep: "+editor.Status);
        Assert.Single(h.Document.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<LocalFeatureRecipe>());
    }

    [AvaloniaFact]
    public async Task AContourFilletShowsItsSourceAndEscCancelsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var before=h.Document.Session.Snapshot;
        var window=await h.OpenAsync<ContourLocalEditorWindow>(h.Main.ContourFilletCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.Equal(editor.Title,window.Title);
        Assert.Same(editor.Sources,Find<ComboBox>(window,"SourcePicker").ItemsSource);
        Assert.Same(editor.SelectedSource,Find<ComboBox>(window,"SourcePicker").SelectedItem);
        Assert.Equal(editor.ObjectName,Find<TextBox>(window,"NameInput").Text);
        Assert.Same(editor.Programs,Find<ListBox>(window,"ProgramList").ItemsSource);
        // Without a chain there is nothing to keep: Enter leaves the window open.
        Press(window,PhysicalKey.Enter);await Settle(300);
        Assert.True(window.IsVisible);Assert.Same(before,h.Document.Session.Snapshot);
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the contour fillet.");
        Assert.Same(before,h.Document.Session.Snapshot);
    }

    [AvaloniaFact]
    public async Task ASweepShowsItsSectionsAndItsFurtherOptionsStartClosed()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<GuidedEditorWindow>(h.Main.SweepCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.Equal(editor.Title,window.Title);
        Assert.True(Find<StackPanel>(window,"SweepPanel").IsVisible);Assert.False(Find<StackPanel>(window,"LoftPanel").IsVisible);
        Assert.True(Find<Border>(window,"ViewportContainer").IsVisible);
        Assert.IsType<OcctViewportHost>(Find<Border>(window,"ViewportContainer").Child);
        // A new sweep: the further options are closed (2026-12-06).
        Assert.True(editor.IsNew);Assert.False(Find<Expander>(window,"SweepAdvanced").IsExpanded);
        Assert.Equal(editor.Output,Find<ComboBox>(window,"OutputPicker").SelectedValue);
        Assert.Same(editor.SelectedPart,Find<ComboBox>(window,"PartPicker").SelectedItem);
        Assert.Equal(editor.ObjectName,Find<TextBox>(window,"NameInput").Text);
        var before=h.Document.Session.Snapshot;
        Press(window,PhysicalKey.Enter);await Settle(300);
        Assert.True(window.IsVisible);Assert.Same(before,h.Document.Session.Snapshot);
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the sweep.");
        // The editor's own 3D view is let go of with the window.
        Assert.Null(Find<Border>(window,"ViewportContainer").Child);
    }

    /// <summary>2026-12-16: "none" is a row of the list of surfaces a sweep can follow: the list shows it, and choosing it takes the surface away again.</summary>
    [AvaloniaFact]
    public async Task TheSurfaceASweepFollowsIsChosenAndTakenAwayAgain()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<GuidedEditorWindow>(h.Main.SweepCommand);
        var editor=window.Editor;
        Find<Expander>(window,"SweepAdvanced").IsExpanded=true;await Settle();
        var kinds=Find<ComboBox>(window,"SupportKindPicker");
        Assert.Null(editor.SupportKind);Assert.Equal(0,kinds.SelectedIndex);
        kinds.SelectedIndex=1;await Settle();
        Assert.Equal(SweepSupportKind.Cylinder,editor.SupportKind);
        kinds.SelectedIndex=0;await Settle();
        Assert.Null(editor.SupportKind);Assert.Equal(0,kinds.SelectedIndex);
    }

    /// <summary>
    /// 2026-12-16: a sweep that follows a copied face still has the copy when it is opened again. The list of the kinds of surface let go
    /// of its value while its window was made; the editor takes another kind for another surface and forgets the copied one.
    /// </summary>
    [AvaloniaFact]
    public async Task ASweepOpenedAgainKeepsTheFaceItFollows()
    {
        await using var h=await StartAsync();
        // A square along a straight path on a flat face, its X along the face's normal.
        var face=new SweepSupportSurface(1,1,[0,1],[2,2],[0,1],[2,2],2,[new(-5,-5,0),new(-5,5,0),new(25,-5,0),new(25,5,0)]);double half=Math.Sqrt(.5);
        var recipe=new SweepRecipe(new(new([new(-1,-1),new(1,-1),new(1,1),new(-1,1)]),new(Vector3d.Zero,new(half,0,half,0))),
            new([new(new(0,0),new(20,0))],RigidTransform3d.Identity)){Options=new(){Support=SweepSupport.FromSurface(face,RigidTransform3d.Identity)}};
        await h.Document.Session.ExecuteAsync(new AddBodyCommand(recipe,"Rail"));await Settle();
        var feature=Assert.Single(h.Document.Session.Snapshot.Features.Values).Id;
        h.Document.EditFeature(feature);
        await Until(()=>EditorWindows.Current is GuidedEditorWindow {IsVisible:true,IsLoaded:true},()=>"No sweep editor: "+h.Main.StatusText);
        var window=(GuidedEditorWindow)EditorWindows.Current!;var editor=window.Editor;await Settle();
        var kinds=Find<ComboBox>(window,"SupportKindPicker");
        Assert.Equal(SweepSupportKind.Freeform,editor.SupportKind);Assert.Equal(SweepSupportKind.Freeform,((GuidedChoice<SweepSupportKind?>)kinds.SelectedItem!).Value);
        Assert.NotEqual("",editor.SupportSurfaceLabel);Assert.Equal(editor.SupportSurfaceLabel,Find<TextBlock>(window,"SupportSurfaceText").Text);
        // Kept with another corner only, it follows the same copy.
        Find<ComboBox>(window,"CornerPicker").SelectedIndex=1;await Settle();
        var closed=Closed(window);
        Press(window,PhysicalKey.Enter);
        await WaitClosed(closed,()=>"One Enter did not preview and keep: "+editor.Status);
        var kept=(SweepRecipe)h.Document.Session.Snapshot.Features[feature].Recipe;
        Assert.Equal(SweepCorner.RightCorner,kept.Corner);Assert.True(recipe.Options!.SameAs(kept.Options));
    }

    [AvaloniaFact]
    public async Task ALoftShowsItsStationsAndEscCancelsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<GuidedEditorWindow>(h.Main.LoftCommand);
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.False(Find<StackPanel>(window,"SweepPanel").IsVisible);Assert.True(Find<StackPanel>(window,"LoftPanel").IsVisible);
        Assert.False(Find<Border>(window,"ViewportContainer").IsVisible);
        Assert.False(Find<Expander>(window,"LoftAdvanced").IsExpanded);
        Assert.Same(editor.Stations,Find<ListBox>(window,"StationsList").ItemsSource);
        Assert.Equal(editor.Ruled,Find<CheckBox>(window,"RuledCheckBox").IsChecked);
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the loft.");
    }

    [AvaloniaFact]
    public async Task TheSurfaceEditorShowsItsOperationAndEscCancelsIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var before=h.Document.Session.Snapshot;
        var window=await h.OpenAsync<SurfaceEditorWindow>(h.Main.SurfaceEditCommand,"Extend");
        var editor=window.Editor;
        AssertKeysInsteadOfButtons(window);
        Assert.Equal(SurfaceEditOperation.Extend,editor.Operation);
        Assert.Equal(editor.Operation,Find<ComboBox>(window,"OperationPicker").SelectedValue);
        Assert.True(Find<NumericUpDown>(window,"ExtendLengthInput").IsEffectivelyVisible);
        Assert.Equal(DoubleDecimalConverter.Written(editor.ExtendLength),Find<NumericUpDown>(window,"ExtendLengthInput").Value);
        Assert.False(Find<ListBox>(window,"SewBodyList").IsEffectivelyVisible);
        // Another operation from the window's list shows its own values.
        Find<ComboBox>(window,"OperationPicker").SelectedValue=SurfaceEditOperation.Sew;await Settle();
        Assert.Equal(SurfaceEditOperation.Sew,editor.Operation);Assert.True(Find<ListBox>(window,"SewBodyList").IsEffectivelyVisible);
        Assert.Equal(editor.Report,Find<TextBox>(window,"SurfaceReport").Text??"");
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not cancel the surface editor.");
        Assert.Same(before,h.Document.Session.Snapshot);
    }
}
