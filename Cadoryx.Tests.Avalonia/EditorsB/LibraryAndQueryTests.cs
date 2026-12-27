using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Services;
using Cadoryx.Ava.Views;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Cadoryx.Tests.Ava.EditorsB.EditorHarness;

namespace Cadoryx.Tests.Ava.EditorsB;

/// <summary>The standard parts, the history queries, and the hosts this group registers in place of the application's stand-ins.</summary>
public sealed class LibraryAndQueryTests
{
    [AvaloniaFact]
    public async Task EveryHostOfThisGroupIsRegisteredInPlaceOfTheStandIn()
    {
        await using var h=await StartAsync();
        var s=h.Services;
        Assert.IsType<GuidedEditorHost>(s.GetRequiredService<IGuidedEditorHost>());
        Assert.IsType<FaceFeatureEditorHost>(s.GetRequiredService<IFaceFeatureEditorHost>());
        Assert.IsType<ContourLocalEditorHost>(s.GetRequiredService<IContourLocalEditorHost>());
        Assert.IsType<SurfaceEditorHost>(s.GetRequiredService<ISurfaceEditorHost>());
        Assert.IsType<SheetMetalEditorHost>(s.GetRequiredService<ISheetMetalEditorHost>());
        Assert.IsType<WeldmentEditorHost>(s.GetRequiredService<IWeldmentEditorHost>());
        Assert.IsType<ConfigurationEditorHost>(s.GetRequiredService<IConfigurationEditorHost>());
        Assert.IsType<ExplodedViewEditorHost>(s.GetRequiredService<IExplodedViewEditorHost>());
        Assert.IsType<MechanismEditorHost>(s.GetRequiredService<IMechanismEditorHost>());
        Assert.IsType<CamEditorHost>(s.GetRequiredService<ICamEditorHost>());
        Assert.IsType<StaticStudyHost>(s.GetRequiredService<IStaticStudyHost>());
        Assert.IsType<StandardPartHost>(s.GetRequiredService<IStandardPartHost>());
        Assert.IsType<LocalFeatureHost>(s.GetRequiredService<ILocalFeatureHost>());
        Assert.IsType<HistoryQueryHost>(s.GetRequiredService<IHistoryQueryHost>());
        Assert.NotNull(s.GetRequiredService<ILocalFeatureHost>());
        Assert.NotNull(s.GetRequiredService<IHistoryQueryHost>());
    }

    [AvaloniaFact]
    public async Task TheStandardPartLibraryShowsItsChoicesInsertsAPartAndEscClosesIt()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<StandardPartWindow>(h.Main.StandardPartsCommand);
        var library=window.Library;
        Assert.Same(library,window.DataContext);
        Assert.Equal(library.Kind,Find<ComboBox>(window,"StandardKindPicker").SelectedValue);
        Assert.Equal(library.IsFastener,Find<ComboBox>(window,"StandardSizePicker").IsEffectivelyVisible);
        Assert.Equal(library.Size,Find<ComboBox>(window,"StandardSizePicker").SelectedItem);
        Assert.Equal(library.IsBolt,Find<NumericUpDown>(window,"StandardLengthInput").IsEffectivelyVisible);
        Assert.Equal(DoubleDecimalConverter.Written(library.Length),Find<NumericUpDown>(window,"StandardLengthInput").Value);
        Assert.Same(library.PickPositionCommand,Find<Button>(window,"PickPositionButton").Command);
        // Another kind from the window's list shows its own values.
        var gear=library.Kinds.First(k=>k.Value.ToString().Contains("Gear",StringComparison.Ordinal));
        Find<ComboBox>(window,"StandardKindPicker").SelectedValue=gear.Value;await Settle();
        Assert.Equal(gear.Value,library.Kind);Assert.True(Find<NumericUpDown>(window,"StandardTeethInput").IsEffectivelyVisible);
        Assert.Equal((decimal)library.Teeth,Find<NumericUpDown>(window,"StandardTeethInput").Value);
        var before=h.Document.Session.Snapshot;
        Click(Find<Button>(window,"InsertButton"));
        await Until(()=>!ReferenceEquals(before,h.Document.Session.Snapshot),()=>library.Status);
        Assert.True(window.IsVisible);
        var closed=Closed(window);
        Press(window,PhysicalKey.Escape);
        await WaitClosed(closed,()=>"Esc did not close the library.");
        await Until(()=>!h.Main.IsEditorOpen);
    }

    /// <summary>The exploded view editor (2026-12-14) makes a view at once; its steps show only while a view is chosen; Close closes it.</summary>
    [AvaloniaFact]
    public async Task TheExplodedViewEditorMakesAViewAtOnceAndShowsItsSteps()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<ExplodedViewEditorWindow>(h.Main.ExplodedViewsCommand);
        var editor=window.Editor;
        Assert.Same(editor,window.DataContext);
        Assert.True(editor.IsExploded);Assert.True(Find<CheckBox>(window,"ShowExplodedToggle").IsChecked);
        Assert.False(Find<DataGrid>(window,"ExplodedStepGrid").IsEffectivelyVisible);
        Click(Find<Button>(window,"NewExplodedViewButton"));
        await Until(()=>!h.Document.Session.Snapshot.ExplodedViews.IsEmpty,()=>editor.Status);
        Assert.Same(editor.SelectedView,Find<ListBox>(window,"ExplodedViewList").SelectedItem);
        Assert.Same(editor.Steps,Find<DataGrid>(window,"ExplodedStepGrid").ItemsSource);
        Assert.True(Find<DataGrid>(window,"ExplodedStepGrid").IsEffectivelyVisible);
        Assert.Equal(editor.SelectedComponentText,Find<TextBlock>(window,"ExplodedViewComponentText").Text);
        Assert.Same(editor.AddStepCommand,Find<Button>(window,"AddExplodedStepButton").Command);
        var closed=Closed(window);
        Click(Find<Button>(window,"CloseExplodedViewsButton"));
        await WaitClosed(closed,()=>"Close did not close the exploded view editor.");
        await Until(()=>!h.Main.IsEditorOpen);
        Assert.Single(h.Document.Session.Snapshot.ExplodedViews.Views);
    }

    [AvaloniaFact]
    public async Task TheHistoryQueriesShowTheirLabelsAndCloseWhenTheEditorHasLetGo()
    {
        await using var h=await StartAsync((Block,"Block"));
        var window=await h.OpenAsync<HistoryQueryWindow>(h.Main.HistoryQueryCommand);
        var editor=window.Editor;
        Assert.Equal(editor.Labels.Title,window.Title);
        Assert.Same(editor.Queries,Find<ListBox>(window,"QueryList").ItemsSource);
        Assert.Same(editor.Sources,Find<ComboBox>(window,"SourcePicker").ItemsSource);
        Assert.Equal(editor.Radius.ToString(System.Globalization.CultureInfo.CurrentCulture),Find<TextBox>(window,"RadiusInput").Text);
        Assert.Equal(editor.Labels.Analyze,Find<Button>(window,"AnalyzeButton").Content);
        Click(Find<Button>(window,"NewQueryButton"));await Settle();
        Assert.Equal(editor.QueryName,Find<TextBox>(window,"QueryNameInput").Text);
        var closed=Closed(window);
        window.Close();
        await WaitClosed(closed,()=>"The history queries did not close.");
        await Until(()=>!h.Main.IsEditorOpen);Assert.Null(EditorWindows.Current);
    }
}
