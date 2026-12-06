using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels.Settings;

namespace Cadoryx.Ava.Views.Settings;

/// <summary>
/// The application settings dialog (Cadoryx.wpf/Views/Settings/ApplicationSettingsWindow). The dialog service shows an
/// <see cref="ApplicationSettingsViewModel"/> in the main window's dialog host and the registry gives it this view. OK applies and closes
/// with "True" when the settings are valid; Apply applies and stays; Cancel closes with "False"; Reset puts every page back to its defaults.
/// </summary>
public partial class ApplicationSettingsWindow : UserControl
{
    public ApplicationSettingsWindow()=>InitializeComponent();
    private ApplicationSettingsViewModel? Settings=>DataContext as ApplicationSettingsViewModel;
    private void OkClicked(object? sender,RoutedEventArgs e)
    {
        if(Settings is {} settings&&settings.TryApply())DialogHost.CloseDialog(this,bool.TrueString);
    }
    private void ApplyClicked(object? sender,RoutedEventArgs e)=>Settings?.TryApply();
    private void ResetClicked(object? sender,RoutedEventArgs e)=>Settings?.ResetToDefaults();
    private void CancelClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.FalseString);
}
