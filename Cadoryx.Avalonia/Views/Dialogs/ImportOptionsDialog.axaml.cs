using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.Ava.Views.Dialogs;

public partial class ImportOptionsDialog : UserControl
{
    private static int lastUnitIndex;
    private static bool lastYUp;
    public CadImportRequest? Request { get; private set; }

    public ImportOptionsDialog() : this("model.stl") { }
    public ImportOptionsDialog(string path)
    {
        InitializeComponent();
        FileTitle.Text = Path.GetFileName(path);
        UnitCombo.SelectedIndex = lastUnitIndex;
        ConvertYUpCheck.IsChecked = lastYUp;
    }

    private void ImportClicked(object? sender, RoutedEventArgs e)
    {
        lastUnitIndex = Math.Clamp(UnitCombo.SelectedIndex, 0, 3);
        lastYUp = ConvertYUpCheck.IsChecked == true;
        double scale = UnitCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 1.0;
        Request = new CadImportRequest(scale, lastYUp);
        DialogHost.CloseDialog(this, bool.TrueString);
    }

    private void CancelClicked(object? sender, RoutedEventArgs e) => DialogHost.CloseDialog(this, bool.FalseString);
}
