using Cadoryx.ViewModels.Services.Platform.Settings;
using MaterialDesignThemes.Wpf;
using System;
using System.Collections.Generic;
using System.Text;
using MediaColor = System.Windows.Media.Color;

namespace Cadoryx.wpf.Services.Application;

internal sealed class ApplicationThemeService : IApplicationThemeService
{
    private readonly PaletteHelper _paletteHelper = new();

    public event EventHandler<bool>? ThemeChanged;

    public bool IsDarkTheme => CurrentTheme.GetBaseTheme() == BaseTheme.Dark;

    public uint PrimaryColor => ToUintColor(CurrentTheme.PrimaryMid.Color);

    public uint SecondaryColor => ToUintColor(CurrentTheme.SecondaryMid.Color);

    private Theme CurrentTheme => _paletteHelper.GetTheme();

    public void ApplyThemeLightDark(bool isDarkTheme)
    {
        var theme = CurrentTheme;
        SetBaseTheme(theme, isDarkTheme);
        Commit(theme, isDarkTheme);
    }

    public void ApplyThemeColors(uint primaryColor, uint secondaryColor)
    {
        var theme = CurrentTheme;
        theme.SetPrimaryColor(ToMediaColor(primaryColor));
        theme.SetSecondaryColor(ToMediaColor(secondaryColor));
        Commit(theme, theme.GetBaseTheme() == BaseTheme.Dark);
    }

    public void ApplyTheme(bool isDarkTheme, uint primaryColor, uint secondaryColor)
    {
        var theme = CurrentTheme;
        SetBaseTheme(theme, isDarkTheme);
        theme.SetPrimaryColor(ToMediaColor(primaryColor));
        theme.SetSecondaryColor(ToMediaColor(secondaryColor));
        Commit(theme, isDarkTheme);
    }

    public void ToggleThemeLightDark()
    {
        ApplyThemeLightDark(!IsDarkTheme);
    }

    private void Commit(Theme theme, bool isDarkTheme)
    {
        TuneTheme(theme);
        _paletteHelper.SetTheme(theme);
        ThemeChanged?.Invoke(this, isDarkTheme);
    }

    /// <summary>
    /// Material Design 5 defaults dark DataGrid selection to a bright flat #757575 gray (~3.7:1 contrast against
    /// white text). Replace it with an opaque, primary-tinted dark surface that stays legible and matches the active
    /// accent. It must remain opaque because MaterialDesignDataGridRow and MaterialDesignDataGridCell both paint
    /// MaterialDesign.Brush.DataGrid.Selected.
    /// </summary>
    internal static void TuneTheme(Theme theme)
    {
        if (theme.GetBaseTheme() != BaseTheme.Dark)
            return;

        MediaColor bg = theme.Background.Color ?? MediaColor.FromRgb(0x32, 0x32, 0x32);
        MediaColor primary = theme.PrimaryMid.Color;
        static byte Blend(byte b, byte p)
        {
            double value = 0.76 * b + 0.08 * 255.0 + 0.16 * p;
            return (byte)Math.Clamp((int)Math.Round(value), 0x3E, 0x64);
        }

        theme.DataGrids.Selected = MediaColor.FromRgb(
            Blend(bg.R, primary.R),
            Blend(bg.G, primary.G),
            Blend(bg.B, primary.B));
    }

    private static void SetBaseTheme(Theme theme, bool isDarkTheme)
    {
        if (isDarkTheme)
            theme.SetDarkTheme();
        else
            theme.SetLightTheme();
    }

    private static MediaColor ToMediaColor(uint color) =>
    MediaColor.FromArgb(
        (byte)(color >> 24),
        (byte)(color >> 16),
        (byte)(color >> 8),
        (byte)color);

    private static uint ToUintColor(MediaColor color) =>
    ((uint)color.A << 24) |
    ((uint)color.R << 16) |
    ((uint)color.G << 8) |
    color.B;
}