using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Views;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsA.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsA;

/// <summary>
/// The part editors of this group (parameters, datums, holes, extrusions, repetitions, assembly patterns), opened from the real main view
/// model through the hosts the application registers: they show the view model's values, one Enter previews and keeps, Esc cancels, and
/// closing the window (title bar, main window) lets go of the preview without a question, as in the WPF interface (none of them keeps
/// changes of its own that a question could save).
/// </summary>
[Collection(EditorsACollection.Name)]
public sealed class PartEditorWindowTests
{
    [AvaloniaFact]
    public async Task TheApplicationRegistersTheHostsOfTheseEditors()
    {
        await using var h=await StartAsync();
        Assert.IsType<SketchEditorHost>(h.Services.GetRequiredService<ISketchEditorHost>());
        Assert.IsType<ParameterEditorHost>(h.Services.GetRequiredService<IParameterEditorHost>());
        Assert.IsType<DatumEditorHost>(h.Services.GetRequiredService<IDatumEditorHost>());
        Assert.IsType<HoleEditorHost>(h.Services.GetRequiredService<IHoleEditorHost>());
        Assert.IsType<ExtrusionEditorHost>(h.Services.GetRequiredService<IExtrusionEditorHost>());
        Assert.IsType<RepetitionEditorHost>(h.Services.GetRequiredService<IRepetitionEditorHost>());
        Assert.IsType<AssemblyRepetitionEditorHost>(h.Services.GetRequiredService<IAssemblyRepetitionEditorHost>());
    }

    [AvaloniaFact]
    public async Task ParametersShowTheirValuesAndOneEnterAppliesTheRowPreviewsAndKeeps()
    {
        await using var h=await StartAsync((Block,"Block"));
        var feature=h.Document.Session.Snapshot.Features.Values.Single();
        var window=await h.OpenAsync<ParameterEditorWindow>(()=>h.Main.EditParametersCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.DocumentParameters,window.Title);
        AssertKeysButtonsHidden(window);
        // The view model's lists and values are shown, and what is typed reaches it.
        Assert.Equal(editor.Targets.Count,window.DrivingPicker.ItemCount);
        Assert.Equal(editor.Dimensions.Count,window.DimensionPicker.ItemCount);
        window.ParameterNameInput.Text="plate_width";window.ExpressionInput.Text="30 mm";await Settle();
        Assert.Equal("plate_width",editor.ParameterName);Assert.Equal("30 mm",editor.Expression);
        editor.DrivingTarget=editor.Targets.Single(t=>t.Target==ParameterTarget.Feature(feature.Id,"X"));await Settle();
        Assert.Same(editor.DrivingTarget,window.DrivingPicker.SelectedItem);
        await Until(()=>!editor.IsWorking);
        // One Enter: the row being typed is handed over (ApplyPending), the preview is calculated and kept.
        window.ExpressionInput.Focus();
        var baseline=h.Document.Session.Snapshot;
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        var parameter=Assert.Single(h.Document.Session.Snapshot.Parameters.Parameters);
        Assert.Equal("plate_width",parameter.Name);Assert.NotSame(baseline,h.Document.Session.Snapshot);
    }

    /// <summary>
    /// The table of parameters sorts by a column both ways, as a click on the column's header sorts it (the grid reads the column's binding
    /// path from the rows by reflection; the published application's self-check sorts the same table without the JIT).
    /// </summary>
    [AvaloniaFact]
    public async Task TheParameterTableSortsByItsNameColumn()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<ParameterEditorWindow>(()=>h.Main.EditParametersCommand.ExecuteAsync(null));
        var editor=window.Editor;
        foreach(var name in new[]{"height","width","depth"}){editor.NewParameterCommand.Execute(null);editor.ParameterName=name;editor.ApplyParameterCommand.Execute(null);}
        await Settle();
        Assert.Equal(["height","width","depth"],editor.Parameters.Select(p=>p.Name));
        var grid=window.FindControl<DataGrid>("ParameterList")!;
        // Whether a bound column can be edited is read from its row property by reflection too: only the value has a setter.
        Assert.Equal([true,true,true,false],grid.Columns.Select(c=>c.IsReadOnly));
        string[] Order()=>[..grid.CollectionView.Cast<ParameterRow>().Select(r=>r.Name)];
        grid.Columns[0].Sort(System.ComponentModel.ListSortDirection.Ascending);await Settle();
        Assert.Equal(["depth","height","width"],Order());
        grid.Columns[0].Sort(System.ComponentModel.ListSortDirection.Descending);await Settle();
        Assert.Equal(["width","height","depth"],Order());
        Assert.True(await EditorWindows.CloseAsync());
        await h.ClosedAsync(window);
    }

    [AvaloniaFact]
    public async Task EscCancelsTheParametersAndClosingTheWindowAsksNothing()
    {
        await using var h=await StartAsync((Block,"Block"));
        var baseline=h.Document.Session.Snapshot;
        var window=await h.OpenAsync<ParameterEditorWindow>(()=>h.Main.EditParametersCommand.ExecuteAsync(null));
        window.ParameterNameInput.Text="unused";window.ParameterNameInput.Focus();await Settle();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(baseline,h.Document.Session.Snapshot);Assert.Null(h.Document.PreviewScene);

        // A changed form whose window is closed from its title bar (or by the main window) closes at once: the editor has nothing that a
        // question could keep, as in WPF (no ClosePrompt), and lets go of its preview.
        window=await h.OpenAsync<ParameterEditorWindow>(()=>h.Main.EditParametersCommand.ExecuteAsync(null));
        window.Editor.NewParameterCommand.Execute(null);await window.Editor.PreviewCommand.ExecuteAsync(null);await Settle();
        Assert.Null(ClosePrompt.Of(window));
        Assert.True(await EditorWindows.CloseAsync());
        await h.ClosedAsync(window);
        Assert.Same(baseline,h.Document.Session.Snapshot);Assert.Null(h.Document.PreviewScene);
    }

    [AvaloniaFact]
    public async Task ADatumPlaneIsMadeWithOneEnterAndEscCancels()
    {
        await using var h=await StartAsync((Block,"Block"));
        var box=h.Document.Session.Snapshot.Features.Values.Single();
        var window=await h.OpenAsync<DatumEditorWindow>(()=>h.Main.EditDatumsCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.DatumToolsTitle,window.Title);
        AssertKeysButtonsHidden(window);
        // The three tabs, the planes' form, and the side with the native source (whose 3D view is not made on the headless platform).
        Assert.Equal(3,window.ConstructionTabs.ItemCount);Assert.Equal(0,window.ConstructionTabs.SelectedIndex);
        Assert.True(window.ViewportContainer.Child is OcctViewportHost);
        Assert.Equal(editor.Sources.Count,window.PrimarySource.ItemCount);
        editor.ConstructionTab=1;await Settle();
        Assert.Equal(1,window.ConstructionTabs.SelectedIndex);Assert.True(window.AxisPanel.IsEffectivelyVisible);
        Assert.Equal(editor.AxisKinds.Count,Named<ComboBox>(window.AxisPanel,"AxisKindInput").ItemCount);
        window.ConstructionTabs.SelectedIndex=2;await Settle();
        Assert.Equal(2,editor.ConstructionTab);Assert.True(window.PointPanel.IsEffectivelyVisible);
        window.ConstructionTabs.SelectedIndex=0;await Settle();

        window.PlaneNameInput.Text="Top clearance";
        editor.Primary=editor.Sources.Single(s=>s.Source==DatumPlaneSource.Box(box.Id,BoxBoundary.ZMax));
        window.ValueInput.Value=2;await Settle();
        Assert.Equal("Top clearance",editor.PlaneName);Assert.Equal(2,editor.Value);
        Assert.Same(editor.Primary,window.PrimarySource.SelectedItem);
        // A number stands in its box as it is written, typed or set by the view model (2026-12-16: 12.7 became 12.699999999999999289457264240).
        window.ValueInput.Focus();window.ValueInput.Text=12.7.ToString(window.ValueInput.NumberFormat);await Settle();
        Assert.Equal(12.7,editor.Value);
        window.PlaneNameInput.Focus();await Settle();
        Assert.Equal(12.7.ToString(window.ValueInput.NumberFormat),window.ValueInput.Text);
        editor.Value=0.1;await Settle();
        Assert.Equal(0.1.ToString(window.ValueInput.NumberFormat),window.ValueInput.Text);
        window.ValueInput.Value=2;await Settle();Assert.Equal(2,editor.Value);
        window.PlaneNameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        var plane=Assert.Single(h.Document.Session.Snapshot.Datums.Planes.Values);Assert.Equal("Top clearance",plane.Name);

        var made=h.Document.Session.Snapshot;
        window=await h.OpenAsync<DatumEditorWindow>(()=>h.Main.EditDatumsCommand.ExecuteAsync(null));
        Assert.Single(window.PlaneList.ItemsSource!.Cast<object>());
        window.Editor.NewPlaneCommand.Execute(null);await Settle();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(made,h.Document.Session.Snapshot);
    }

    [AvaloniaFact]
    public async Task AHoleShowsItsValuesPreviewsAndKeepsWithOneEnter()
    {
        await using var h=await StartAsync((new BoxRecipe(10,12,15,RigidTransform3d.Identity),"Source"));
        var window=await h.OpenAsync<HoleEditorWindow>(()=>h.Main.EditHolesCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.Hole,window.Title);
        AssertKeysButtonsHidden(window);
        // The defaults of the view model: on the top of the box, in its middle.
        Assert.Equal(15,editor.OriginZ);Assert.Equal(5,editor.U);Assert.Equal(6,editor.V);
        Assert.Equal(DoubleDecimalConverter.Written(editor.Diameter),window.DiameterInput.Value);Assert.Equal(5m,window.UInput.Value);Assert.Equal(6m,window.VInput.Value);
        // What a choice does not use is not shown: a through hole has no depth, a plain one no head.
        Assert.True(editor.Through);Assert.False(window.DepthInput.IsEffectivelyVisible);Assert.False(window.HeadDiameterInput.IsEffectivelyVisible);
        window.ThroughInput.IsChecked=false;await Settle();
        Assert.False(editor.Through);Assert.True(window.DepthInput.IsEffectivelyVisible);
        window.DepthInput.Value=6;window.NameInput.Text="Blind";await Settle();
        Assert.Equal(6,editor.Depth);Assert.Equal("Blind",editor.ObjectName);
        var baseline=h.Document.Session.Snapshot;
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        Assert.NotSame(baseline,h.Document.Session.Snapshot);
        Assert.Contains(h.Document.Session.Snapshot.Features.Values,f=>f.Name=="Blind");
        Assert.Equal(1800-6*Math.PI*(editor.Diameter/2)*(editor.Diameter/2),h.Document.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
    }

    [AvaloniaFact]
    public async Task EscCancelsAHole()
    {
        await using var h=await StartAsync((new BoxRecipe(10,12,15,RigidTransform3d.Identity),"Source"));
        var baseline=h.Document.Session.Snapshot;
        var window=await h.OpenAsync<HoleEditorWindow>(()=>h.Main.EditHolesCommand.ExecuteAsync(null));
        await window.Editor.PreviewCommand.ExecuteAsync(null);await Settle();
        Assert.True(window.Editor.CanConfirm,window.Editor.Status);Assert.NotNull(h.Document.PreviewScene);
        window.DiameterInput.Focus();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(baseline,h.Document.Session.Snapshot);Assert.Null(h.Document.PreviewScene);
    }

    [AvaloniaFact]
    public async Task AnExtrusionOfASketchProfileIsKeptWithOneEnterAndEscCancels()
    {
        await using var h=await StartAsync((Block,"Block"));
        var part=h.Document.Session.Snapshot.Features.Values.Single().PartId;
        var draft=new SketchDraft(CadSketch.Create(part,"Profile",RigidTransform3d.Translate(0,0,20)));draft.AddRectangle(new(5,5),new(15,10));
        await h.Document.Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        var baseline=h.Document.Session.Snapshot;

        var window=await h.OpenAsync<ExtrusionEditorWindow>(()=>h.Main.EditExtrusionsCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.ExtrusionAdvanced,window.Title);
        AssertKeysButtonsHidden(window);
        Assert.NotEmpty(editor.Profiles);
        editor.SelectedProfile??=editor.Profiles[0];await Settle();
        Assert.Same(editor.SelectedProfile,window.ProfilePicker.SelectedItem);
        Assert.Equal(editor.Directions.Count,window.DirectionPicker.ItemCount);
        // The fields of the end that is chosen: a distance, not a plane's frame.
        Assert.True(window.DistanceInput.IsEffectivelyVisible);Assert.False(window.LimitZInput.IsEffectivelyVisible);
        editor.Termination=ExtrusionTermination.Plane;await Settle();
        Assert.True(window.DatumPicker.IsEffectivelyVisible);Assert.False(window.FacePicker.IsEffectivelyVisible);
        editor.Termination=ExtrusionTermination.Distance;await Settle();
        window.DistanceInput.Value=5;await Settle();Assert.Equal(5,editor.Distance);
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        Assert.Contains(h.Document.Session.Snapshot.Features.Values,f=>f.Recipe is ExtrudeRecipe {Distance:5});

        var kept=h.Document.Session.Snapshot;
        window=await h.OpenAsync<ExtrusionEditorWindow>(()=>h.Main.EditExtrusionsCommand.ExecuteAsync(null));
        window.NameInput.Focus();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(kept,h.Document.Session.Snapshot);Assert.NotSame(baseline,kept);
    }

    [AvaloniaFact]
    public async Task ARepetitionShowsTheFieldsOfItsKindAndIsKeptWithOneEnter()
    {
        await using var h=await StartAsync((new BoxRecipe(2,3,4,RigidTransform3d.Identity),"Source"));
        var window=await h.OpenAsync<RepetitionEditorWindow>(()=>h.Main.EditRepetitionsCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.Repetition,window.Title);
        AssertKeysButtonsHidden(window);
        Assert.Equal(editor.Hint,window.HintText.Text);
        window.KindPicker.SelectedValue=RepetitionKind.Mirror;await Settle();
        Assert.Equal(RepetitionKind.Mirror,editor.Kind);
        Assert.False(window.CountInput.IsEffectivelyVisible);Assert.False(window.SecondDirectionFields.IsEffectivelyVisible);Assert.True(window.IncludeSourceInput.IsEffectivelyVisible);
        window.KindPicker.SelectedValue=RepetitionKind.Linear;await Settle();
        Assert.True(window.CountInput.IsEffectivelyVisible);Assert.True(window.SecondDirectionFields.IsEffectivelyVisible);Assert.False(window.FullCircleInput.IsEffectivelyVisible);
        window.CountInput.Value=3;window.StepInput.Value=6;window.NameInput.Text="Row";await Settle();
        Assert.Equal(3,editor.Count);Assert.Equal(6,editor.Step);
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        Assert.Contains(h.Document.Session.Snapshot.Features.Values,f=>f.Name=="Row");

        var kept=h.Document.Session.Snapshot;
        window=await h.OpenAsync<RepetitionEditorWindow>(()=>h.Main.EditRepetitionsCommand.ExecuteAsync(null));
        window.NameInput.Focus();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(kept,h.Document.Session.Snapshot);
    }

    [AvaloniaFact]
    public async Task AnAssemblyPatternOfTheSelectedInstanceIsKeptWithOneEnterAndEscCancels()
    {
        await using var h=await StartAsync((new BoxRecipe(4,3,2,RigidTransform3d.Identity),"Source"));
        var session=h.Document.Session;
        var sourceSlot=session.Snapshot.EnumerateOccurrences().Single().Path.Slots.Single();
        var root=new OccurrencePath(session.Snapshot.Id,[]);var groupSlot=ComponentSlotId.New();
        await session.ExecuteAsync(AssemblyOccurrenceCommands.CreateAssembly(root,DefinitionId.New(),groupSlot,"Parent",RigidTransform3d.Identity));
        var parent=root.Append(groupSlot);await session.ExecuteAsync(AssemblyOccurrenceCommands.Reparent(root.Append(sourceSlot),parent));
        var source=parent.Append(sourceSlot);h.Document.Selection.SelectOccurrence(source);await Settle();
        var baseline=session.Snapshot;

        var window=await h.OpenAsync<AssemblyRepetitionEditorWindow>(()=>h.Main.EditAssemblyRepetitionsCommand.ExecuteAsync(null));
        var editor=window.Editor;
        Assert.Equal(Strings.AssemblyPattern,window.Title);
        AssertKeysButtonsHidden(window);
        Assert.True(window.DetachButton.IsVisible);
        Assert.Same(editor.SelectedSource,window.SourcePicker.SelectedItem);Assert.Equal(source,editor.SelectedSource!.Path);
        window.NameInput.Text="Instance array";window.CountInput.Value=3;window.StepInput.Value=8;await Settle();
        Assert.Equal("Instance array",editor.ObjectName);Assert.Equal(3,editor.Count);Assert.Equal(8,editor.Step);
        window.NameInput.Focus();
        await Press(window,Key.Enter);
        await h.ClosedAsync(window);
        Assert.Single(session.Snapshot.AssemblyPatterns);

        var kept=session.Snapshot;
        h.Document.Selection.SelectOccurrence(source);await Settle();
        window=await h.OpenAsync<AssemblyRepetitionEditorWindow>(()=>h.Main.EditAssemblyRepetitionsCommand.ExecuteAsync(null));
        await window.Editor.PreviewCommand.ExecuteAsync(null);await Settle();
        window.NameInput.Focus();
        await Press(window,Key.Escape);
        await h.ClosedAsync(window);
        Assert.Same(kept,session.Snapshot);Assert.NotSame(baseline,kept);Assert.Null(h.Document.PreviewScene);
    }
}
