using System.Globalization;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Media;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Settings;

namespace Cadoryx.Ava.Views.Settings;

/// <summary>
/// The document settings window (Cadoryx.wpf/Views/Settings/DocumentSettingsWindow). OK applies and closes when the settings are valid;
/// Apply applies and stays; one application at a time. Reset puts the defaults in the fields; Cancel closes without applying.
/// </summary>
public partial class DocumentSettingsWindow : Window
{
    private bool applying;
    public DocumentSettingsWindow()=>InitializeComponent();
    public DocumentSettingsWindow(DocumentSettingsViewModel editor):this()=>DataContext=editor;
    public DocumentSettingsViewModel? Editor=>DataContext as DocumentSettingsViewModel;

    /// <summary>Applies the settings; closes the window when <paramref name="close"/> and they were applied.</summary>
    internal async Task ApplyAsync(bool close)
    {
        if(applying||Editor is not {} editor)return;
        applying=true;
        try{if(await editor.TryApplyAsync()&&close)Close();}
        finally{applying=false;}
    }
    private async void OkClicked(object? sender,RoutedEventArgs e)=>await ApplyAsync(true);
    private async void ApplyClicked(object? sender,RoutedEventArgs e)=>await ApplyAsync(false);
    private void ResetClicked(object? sender,RoutedEventArgs e)=>Editor?.ResetToDefaults();
    private void CancelClicked(object? sender,RoutedEventArgs e)=>Close();
}

/// <summary>Opens the document settings modal to the main window and completes when they have closed, as the WPF host's ShowDialog does.</summary>
public sealed class DocumentSettingsHost : IDocumentSettingsHost
{
    public Task ShowAsync(CadDocumentViewModel document)=>ModalWindows.ShowAsync(new DocumentSettingsWindow(new DocumentSettingsViewModel(document)));
}

/// <summary>
/// Whether a page of the document settings is the one chosen (the WPF window's DataTriggers on SelectedSection.Id): Grid, Origin and Units
/// by their identifier; Display for any other.
/// </summary>
public sealed class DocumentSettingsPageConverter : IValueConverter
{
    public static readonly DocumentSettingsPageConverter Instance=new();
    public object? Convert(object? value,Type targetType,object? parameter,CultureInfo culture)
    {
        var id=value as string;
        return parameter as string=="Display"?id is not ("Grid" or "Origin" or "Units"):string.Equals(id,parameter as string,StringComparison.Ordinal);
    }
    public object? ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>BindingOperations.DoNothing;
}

/// <summary>The sky of the 3D view from its top and bottom colours (ARGB), as the preview of the document settings shows it.</summary>
public sealed class SkyGradientConverter : IMultiValueConverter
{
    public static readonly SkyGradientConverter Instance=new();
    public object? Convert(IList<object?> values,Type targetType,object? parameter,CultureInfo culture)
    {
        if(values.Count<2||values[0] is not uint top||values[1] is not uint bottom)return null;
        return new LinearGradientBrush
        {
            StartPoint=new Avalonia.RelativePoint(0,0,Avalonia.RelativeUnit.Relative),EndPoint=new Avalonia.RelativePoint(0,1,Avalonia.RelativeUnit.Relative),
            GradientStops={new GradientStop(Color.FromUInt32(top),0),new GradientStop(Color.FromUInt32(bottom),1)}
        };
    }
}
