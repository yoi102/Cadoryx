namespace Cadoryx.wpf.Views.Settings;

public partial class ApplicationSettingsView
{
    public ApplicationSettingsView()
    {
        InitializeComponent();
    }

    /// <summary>Copies the full registration command (the HTTP one with its access token, which the box hides).</summary>
    private void OnCopyClicked(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is not System.Windows.FrameworkElement { Tag: string { Length: > 0 } text }) return;
        try { System.Windows.Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }
}
