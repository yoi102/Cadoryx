using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Tests.Ava.Panels;
using Cadoryx.ViewModels;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>Headless coverage for ExportOptionsDialog, MessageDialog, ProgressDialog, DatumAxisEditorPanel and DatumPointEditorPanel.</summary>
[Collection(DialogsCollection.Name)]
public sealed class AdditionalDialogsAndPanelsTests
{
    [AvaloniaFact]
    public void ExportOptionsDialogConfiguresMeshAndExactFormatsAndRemembersChoices()
    {
        ExportOptionsDialog.ForgetLast();
        try
        {
            Assert.True(ExportOptionsDialog.AsksFor("part.stl"));
            Assert.True(ExportOptionsDialog.AsksFor("part.obj"));
            Assert.True(ExportOptionsDialog.AsksFor("part.3mf"));
            Assert.False(ExportOptionsDialog.AsksFor("part.step"));

            var stl = new ExportOptionsDialog("part.stl");
            var host = new DialogHost { SuspendsNativeViews = false };
            var window = new Window { Width = 640, Height = 480, Content = host };
            window.Show();
            try
            {
                var task = host.Show(stl);
                Ui.Settle(window);
                Assert.True(stl.StlSettings.IsVisible);
                Assert.True(stl.BinaryCheck.IsVisible);
                Assert.Equal(0.1m, stl.LinearInput.Value);
                Assert.Equal(0.1.ToString(stl.LinearInput.NumberFormat), stl.LinearInput.Text);
                stl.LinearInput.Value = 0.25m;
                stl.AngleInput.Value = 15m;
                stl.BinaryCheck.IsChecked = false;
                stl.VisibleCheck.IsChecked = false;
                stl.ExportButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.True(task.IsCompleted);
                Assert.Equal(bool.TrueString, task.Result);
                Assert.NotNull(stl.Request);
                Assert.Equal("part.stl", stl.Request!.Path);
                Assert.Equal(0.25, stl.Request.LinearDeflectionMm, 6);
                Assert.Equal(15 * Math.PI / 180, stl.Request.AngularDeflectionRad, 6);
                Assert.False(stl.Request.BinaryStl);
                Assert.False(stl.Request.VisibleOnly);

                var step = new ExportOptionsDialog("part.step");
                Assert.False(step.StlSettings.IsVisible);
                Assert.False(step.BinaryCheck.IsVisible);
                Assert.Equal(0.25m, step.LinearInput.Value);
                Assert.Equal(15m, step.AngleInput.Value);
                Assert.False(step.VisibleCheck.IsChecked);
            }
            finally { window.Close(); }
        }
        finally { ExportOptionsDialog.ForgetLast(); }
    }

    [AvaloniaFact]
    public void MessageDialogTogglesButtonsAndReturnsChoice()
    {
        var host = new DialogHost { SuspendsNativeViews = false };
        var window = new Window { Width = 640, Height = 480, Content = host };
        window.Show();
        try
        {
            var okOnly = new MessageDialog("Notice", "Saved.", MessageDialogButton.OK);
            Assert.True(okOnly.HeaderTextBlock.IsVisible);
            Assert.False(okOnly.CancelButton.IsVisible);
            Assert.True(okOnly.OkButton.IsCancel);
            var okTask = host.Show(okOnly);
            Ui.Settle(window);
            okOnly.OkButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(bool.TrueString, okTask.Result);

            var okCancel = new MessageDialog("", "Discard?", MessageDialogButton.OKCancel);
            okCancel.SetButtonContent("Yes", "No");
            Assert.False(okCancel.HeaderTextBlock.IsVisible);
            Assert.True(okCancel.CancelButton.IsVisible);
            Assert.True(okCancel.CancelButton.IsCancel);
            Assert.False(okCancel.OkButton.IsCancel);
            Assert.Equal("Yes", okCancel.OkButton.Content);
            Assert.Equal("No", okCancel.CancelButton.Content);
            var cancelTask = host.Show(okCancel);
            Ui.Settle(window);
            okCancel.CancelButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(bool.FalseString, cancelTask.Result);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ProgressDialogBindsMessageAndCancelCommand()
    {
        bool cancelled = false;
        var dialog = new ProgressDialog
        {
            Message = "Importing...",
            ShowCancelButton = true,
            CancelCommand = new RelayCommand(() => cancelled = true)
        };
        var window = new Window { Width = 480, Height = 240, Content = dialog };
        window.Show();
        try
        {
            Ui.Settle(window);
            Assert.Equal("Importing...", dialog.Message);
            Assert.True(dialog.ShowCancelButton);
            dialog.CancelCommand!.Execute(null);
            Assert.True(cancelled);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task DatumAxisAndPointEditorPanelsBindToDatumEditorViewModel()
    {
        await using var session = await PanelSession.OpenAsync();
        var kernel = session.Services.GetRequiredService<IGeometryKernel>();
        await using var editor = new DatumEditorViewModel(session.Document, kernel);
        var axisPanel = new DatumAxisEditorPanel { DataContext = editor };
        var pointPanel = new DatumPointEditorPanel { DataContext = editor };
        var window = new Window
        {
            Width = 960,
            Height = 600,
            Content = new TabControl
            {
                ItemsSource = new[]
                {
                    new TabItem { Header = "Axes", Content = axisPanel },
                    new TabItem { Header = "Points", Content = pointPanel }
                }
            }
        };
        window.Show();
        try
        {
            Ui.Settle(window);
            Assert.NotNull(axisPanel.AxisList);
            Assert.NotNull(axisPanel.NewAxisButton);
            Assert.Same(editor.NewAxisCommand, axisPanel.NewAxisButton.Command);
            Assert.Same(editor.ApplyAxisCommand, axisPanel.ApplyAxisButton.Command);
            Assert.NotNull(pointPanel.PointList);
            Assert.NotNull(pointPanel.NewPointButton);
            Assert.Same(editor.NewPointCommand, pointPanel.NewPointButton.Command);
            Assert.Same(editor.ApplyPointCommand, pointPanel.ApplyPointButton.Command);
        }
        finally { window.Close(); }
    }
}
