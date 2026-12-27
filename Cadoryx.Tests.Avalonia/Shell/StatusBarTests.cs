using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Cadoryx.Ava.Converters;
using Cadoryx.Ava.Localization;
using Cadoryx.Ava.Views;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.Shell.ShellUi;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The status bar (Cadoryx.wpf/Views/MainStatusBarView.xaml) in the real main window: the view model's status texts and key hints, the
/// document's part shown only with a document, and its switches and fields driving the document and the application's settings.
/// </summary>
public sealed class StatusBarTests
{
    private static MainStatusBarView BarOf(Window window)=>Assert.Single(Tree(window).OfType<MainStatusBarView>());

    [AvaloniaFact]
    public async Task TheStatusBarShowsTheViewModelsTexts()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var bar=BarOf(window);
                Assert.Same(window.MainStatusBar,bar);Assert.Equal("MainStatusBar",AutomationProperties.GetAutomationId(bar));
                Assert.Equal(main.StatusText,bar.StatusMessage.Text);Assert.Equal(main.StatusText,ToolTip.GetTip(bar.StatusMessage));
                main.StatusText="Ready for the status bar test";Settle(window);
                Assert.Equal("Ready for the status bar test",bar.StatusMessage.Text);
                // Without a document there is nothing of a document: no empty fields or dangling separators.
                Assert.False(bar.DocumentStatus.IsVisible);
                Assert.True(bar.ScreenToggles.IsVisible);

                main.NewCommand.Execute(null);Settle(window);
                var document=main.ActiveDocument!;
                Assert.True(bar.DocumentStatus.IsVisible);
                // The key hints of the 3D view, each its keys and its action.
                Assert.Equal("InputHints",AutomationProperties.GetAutomationId(bar.InputHints));
                Assert.Equal(Localizer.Get("InputHints"),AutomationProperties.GetName(bar.InputHints));
                Assert.Same(main.InputHints,bar.InputHints.ItemsSource);
                Assert.NotEmpty(main.InputHints);
                var first=main.InputHints[0];
                Assert.Contains(Tree(bar.InputHints).OfType<TextBlock>(),t=>t.Text==first.Keys);
                Assert.Contains(Tree(bar.InputHints).OfType<TextBlock>(),t=>t.Text==first.Action);
                // The unit, with the scale in its tooltip; the grid's labels from the view model.
                Assert.Equal(document.DisplayUnitSymbol,bar.DisplayUnitText.Text);
                Assert.Equal(document.ScaleSummary,bar.ScaleSummaryText.Text);
                Assert.Equal(main.GridVisibleLabel,ToolTip.GetTip(bar.GridVisibleInput));Assert.Equal(main.GridSnapLabel,ToolTip.GetTip(bar.GridSnapInput));
                Assert.Equal(main.GridSpacingLabel,AutomationProperties.GetName(bar.GridSpacingInput));
                Assert.Equal(main.GridVisibleLabel,AutomationProperties.GetName(bar.GridVisibleInput));
                Assert.Equal(DoubleDecimalConverter.Written(document.GridSpacingMm),bar.GridSpacingInput.Value);
                Assert.Equal(document.GridVisible,bar.GridVisibleInput.IsChecked);Assert.Equal(document.SnapToGrid,bar.GridSnapInput.IsChecked);
                Assert.Equal(!document.IsReadOnly,bar.GridControls.IsEnabled);
                // The screen toggles name themselves; their tooltips explain them.
                Assert.Equal(Localizer.Get("MaximizeView"),AutomationProperties.GetName(bar.ViewMaximizedInput));
                Assert.Equal(Localizer.Get("MaximizeViewHint"),ToolTip.GetTip(bar.ViewMaximizedInput));
                Assert.Equal(Localizer.Get("HighlightWhileHover"),AutomationProperties.GetName(bar.HoverHighlightInput));
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    private static async Task WaitFor(Window window,Func<bool> condition)
    {
        for(int i=0;i<200&&!condition();i++){Settle(window);await Task.Delay(10);}
        Assert.True(condition());
    }

    [AvaloniaFact]
    public async Task TheGridSwitchesAndSpacingDriveTheDocument()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var bar=BarOf(window);var document=main.ActiveDocument!;
                bool visible=document.GridVisible,snap=document.SnapToGrid;
                Click(window,bar.GridVisibleInput);await WaitFor(window,()=>document.GridVisible!=visible);
                Assert.Equal(document.GridVisible,bar.GridVisibleInput.IsChecked);
                Click(window,bar.GridVisibleInput);await WaitFor(window,()=>document.GridVisible==visible);
                Click(window,bar.GridSnapInput);await WaitFor(window,()=>document.SnapToGrid!=snap);
                Assert.Equal(document.SnapToGrid,bar.GridSnapInput.IsChecked);

                // A spacing typed and taken with Enter.
                double before=document.GridSpacingMm,typed=before==7.5?2.5:7.5;
                bar.GridSpacingInput.Focus();Settle(window);
                bar.GridSpacingInput.Text=typed.ToString(System.Globalization.CultureInfo.CurrentCulture);
                window.KeyPress(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);window.KeyRelease(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);
                await WaitFor(window,()=>document.GridSpacingMm==typed);
                // Esc gives up a typed value and shows the document's again.
                bar.GridSpacingInput.Text="42";
                window.KeyPress(Key.Escape,RawInputModifiers.None,PhysicalKey.Escape,null);window.KeyRelease(Key.Escape,RawInputModifiers.None,PhysicalKey.Escape,null);
                Settle(window);
                Assert.Equal(typed,document.GridSpacingMm);Assert.Equal(DoubleDecimalConverter.Written(typed),bar.GridSpacingInput.Value);
                // A spacing set elsewhere (the document settings, the command line) shows in the field.
                await document.SetGridAsync(spacingMm:before);await WaitFor(window,()=>bar.GridSpacingInput.Value==DoubleDecimalConverter.Written(before));
                // Leaving the field takes its value.
                bar.GridSpacingInput.Focus();Settle(window);
                bar.GridSpacingInput.Text=typed.ToString(System.Globalization.CultureInfo.CurrentCulture);
                bar.GridVisibleInput.Focus();Settle(window);
                await WaitFor(window,()=>document.GridSpacingMm==typed);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task TheSelectionLevelAndPointerTogglesDriveTheViewModel()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Settle(window);
                var bar=BarOf(window);var document=main.ActiveDocument!;
                var (entity,face,edge)=(ById<RadioButton>(bar,"StatusSelectionEntity"),ById<RadioButton>(bar,"StatusSelectionFace"),ById<RadioButton>(bar,"StatusSelectionEdge"));
                Assert.True(bar.SelectionLevelInputs.IsEffectivelyEnabled);
                Assert.Equal(Localizer.Get("SelectionFace"),ToolTip.GetTip(face));Assert.Equal(Localizer.Get("SelectionFace"),AutomationProperties.GetName(face));
                Assert.True(entity.IsChecked);
                Click(window,face);Assert.Equal(CadSelectionLevel.Face,document.Review.SelectionLevel);Assert.False(entity.IsChecked);
                Click(window,edge);Assert.Equal(CadSelectionLevel.Edge,document.Review.SelectionLevel);Assert.False(face.IsChecked);
                // G4 (2026-12-09): vertices too.
                var vertex=ById<RadioButton>(bar,"StatusSelectionVertex");Assert.Equal(Localizer.Get("SelectionVertex"),ToolTip.GetTip(vertex));
                Click(window,vertex);Assert.Equal(CadSelectionLevel.Vertex,document.Review.SelectionLevel);Assert.False(edge.IsChecked);
                document.Review.SelectionLevel=CadSelectionLevel.Entity;Settle(window);Assert.True(entity.IsChecked);Assert.False(vertex.IsChecked);
                // While a box is drawn the face and edge levels are not offered (they would clear the selection).
                document.StartTool("Box");Settle(window);Assert.False(bar.SelectionLevelInputs.IsEffectivelyEnabled);
                document.CancelModeling();Settle(window);Assert.True(bar.SelectionLevelInputs.IsEffectivelyEnabled);

                // The application's switches: the body under the mouse lights up, the gizmo moves the selection.
                bool hover=main.HoverHighlight,gizmo=main.ShowMoveGizmo;
                Assert.Equal(hover,bar.HoverHighlightInput.IsChecked);Assert.Equal(gizmo,bar.MoveGizmoInput.IsChecked);
                Click(window,bar.HoverHighlightInput);await WaitFor(window,()=>main.HoverHighlight!=hover);Assert.Equal(main.HoverHighlight,bar.HoverHighlightInput.IsChecked);
                Click(window,bar.HoverHighlightInput);await WaitFor(window,()=>main.HoverHighlight==hover);Assert.Equal(hover,bar.HoverHighlightInput.IsChecked);
                Click(window,bar.MoveGizmoInput);await WaitFor(window,()=>main.ShowMoveGizmo!=gizmo);Assert.Equal(main.ShowMoveGizmo,bar.MoveGizmoInput.IsChecked);
                Click(window,bar.MoveGizmoInput);await WaitFor(window,()=>main.ShowMoveGizmo==gizmo);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// The screen toggles, with or without a document: the 3D view takes the whole window, the window takes the screen, and back. The status
    /// bar is shown here on a main view model of the application's services in a window of its own: what the main window does with these
    /// switches (putting the ribbon and the panels away) is the main window's, not the status bar's.
    /// </summary>
    [AvaloniaFact]
    public async Task TheScreenTogglesDriveTheViewModel()
    {
        using var data=new TestUserData();
        var collection=new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Cadoryx.Ava.Services.AppComposition.ConfigureServices(collection,Path.Combine(data.Folder,"recovery"));
        await using var services=Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(collection);
        var main=Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<MainWindowViewModel>(services);
        var bar=new MainStatusBarView{DataContext=main};
        var window=new Window{Width=1200,Height=80,Content=bar};
        window.Show();
        try
        {
            Settle(window);
            Assert.False(bar.DocumentStatus.IsVisible);Assert.True(bar.ScreenToggles.IsEffectivelyVisible);
            Assert.Same(main.ToggleViewMaximizedCommand,bar.ViewMaximizedInput.Command);Assert.Same(main.ToggleFullScreenCommand,bar.FullScreenInput.Command);
            Assert.False(main.IsViewMaximized);Assert.False(bar.ViewMaximizedInput.IsChecked);
            Click(window,bar.ViewMaximizedInput);Assert.True(main.IsViewMaximized);Assert.True(bar.ViewMaximizedInput.IsChecked);
            Click(window,bar.ViewMaximizedInput);Assert.False(main.IsViewMaximized);Assert.False(bar.ViewMaximizedInput.IsChecked);
            // Set elsewhere (F11), the toggle shows it.
            main.ToggleViewMaximizedCommand.Execute(null);Settle(window);Assert.True(bar.ViewMaximizedInput.IsChecked);
            main.ToggleViewMaximizedCommand.Execute(null);Settle(window);Assert.False(bar.ViewMaximizedInput.IsChecked);

            Assert.False(main.IsFullScreen);Assert.False(bar.FullScreenInput.IsChecked);
            Click(window,bar.FullScreenInput);Assert.True(main.IsFullScreen);Assert.True(bar.FullScreenInput.IsChecked);
            Click(window,bar.FullScreenInput);Assert.False(main.IsFullScreen);Assert.False(bar.FullScreenInput.IsChecked);
        }
        finally{window.Close();}
    }

    /// <summary>In the main window, full screen through the status bar gives the window the whole screen and gives it back.</summary>
    [AvaloniaFact]
    public async Task TheFullScreenToggleTakesTheScreen()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                var bar=BarOf(window);var before=window.WindowState;
                Click(window,bar.FullScreenInput);
                Assert.True(main.IsFullScreen);Assert.True(bar.FullScreenInput.IsChecked);Assert.Equal(WindowState.FullScreen,window.WindowState);
                Click(window,bar.FullScreenInput);
                Assert.False(main.IsFullScreen);Assert.False(bar.FullScreenInput.IsChecked);Assert.Equal(before,window.WindowState);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
