using Cadoryx.wpf.Services.Application;
using MaterialDesignThemes.MahApps;
using MaterialDesignThemes.Wpf;

namespace Cadoryx.wpf;

/// <summary>
/// Applies Cadoryx theme adjustments (such as a calmer dark-theme DataGrid selection surface)
/// during initial App.xaml resource loading, before ApplicationThemeService runs.
/// </summary>
public sealed class CadoryxBundledTheme : MahAppsBundledTheme
{
    protected override void ApplyTheme(Theme theme)
    {
        ApplicationThemeService.TuneTheme(theme);
        base.ApplyTheme(theme);
    }
}
