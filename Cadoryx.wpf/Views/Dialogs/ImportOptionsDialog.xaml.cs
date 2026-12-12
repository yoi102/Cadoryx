using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Cadoryx.ViewModels.Services.Platform;
using MaterialDesignThemes.Wpf;

namespace Cadoryx.wpf.Views.Dialogs;

public partial class ImportOptionsDialog
{
    private static int lastUnitIndex;
    private static bool lastYUp;
    public CadImportRequest? Request { get; private set; }

    public ImportOptionsDialog(string path)
    {
        InitializeComponent();
        FileTitle.Text = Path.GetFileName(path);
        UnitCombo.SelectedIndex = lastUnitIndex;
        ConvertYUpCheck.IsChecked = lastYUp;
    }

    private void ImportClicked(object sender, RoutedEventArgs e)
    {
        lastUnitIndex = Math.Clamp(UnitCombo.SelectedIndex, 0, 3);
        lastYUp = ConvertYUpCheck.IsChecked == true;
        double scale = UnitCombo.SelectedItem is ComboBoxItem { Tag: string tag } &&
            double.TryParse(tag, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : 1.0;
        Request = new CadImportRequest(scale, lastYUp);
        DialogHost.CloseDialogCommand.Execute(bool.TrueString, this);
    }
}
