using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Cadoryx.wpf;
using Cadoryx.wpf.Services.Application;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Dialogs;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Regressions for compiled App.baml styling and dark-theme DataGrid appearance (2027-01-02):
/// - An implicit Style in App.xaml using BasedOn="{StaticResource {x:Type DataGridColumnHeader}}" compiled to BAML
///   resolved BasedOn to null, dropping MaterialDesignDataGridColumnHeader and falling back to Windows Aero headers
///   (white gradient + white dark-theme text). HiddenDesktop previously split App.xaml with XamlReader.Parse and hid it.
/// - Material Design 5's default dark DataGrid selection (#FF757575) was harsh (~3.7:1 text contrast) and must be
///   replaced by a calmer opaque dark surface while keeping Light theme selection intact.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static bool HasControlTemplate(Style? style)
    {
        for (var current = style; current is not null; current = current.BasedOn)
            if (current.Setters.OfType<Setter>().Any(s => s.Property == Control.TemplateProperty && s.Value is ControlTemplate))
                return true;
        return false;
    }

    private static bool InheritsStyle(Style? style, Style target)
    {
        for (var current = style; current is not null; current = current.BasedOn)
            if (ReferenceEquals(current, target))
                return true;
        return false;
    }

    private static double RelativeLuminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static double ContrastRatio(Color a, Color b)
    {
        double l1 = RelativeLuminance(a), l2 = RelativeLuminance(b);
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    private static Color CompositeOver(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        byte Mix(byte f, byte b) => (byte)Math.Round(f * a + b * (1.0 - a));
        return Color.FromRgb(Mix(fg.R, bg.R), Mix(fg.G, bg.G), Mix(fg.B, bg.B));
    }

    private static void AssertCalmDarkDataGridSelection(ResourceDictionary resources)
    {
        var brush = Assert.IsType<SolidColorBrush>(resources["MaterialDesign.Brush.DataGrid.Selected"]);
        Color c = brush.Color;
        Assert.Equal(255, c.A);
        Assert.NotEqual(Color.FromRgb(0x75, 0x75, 0x75), c);
        Assert.InRange(c.R, (byte)0x3E, (byte)0x64);
        Assert.InRange(c.G, (byte)0x3E, (byte)0x64);
        Assert.InRange(c.B, (byte)0x3E, (byte)0x64);
        var fg = Assert.IsType<SolidColorBrush>(resources["MaterialDesign.Brush.Foreground"]).Color;
        double contrast = ContrastRatio(CompositeOver(fg, c), c);
        Assert.True(contrast >= 4.5, $"Dark DataGrid selection {c} contrast against {fg} was {contrast:0.00}:1 (< 4.5:1).");
    }

    [Fact]
    public Task CompiledAppBamlImplicitStylesPreserveTemplatesAndMaterialDesignDataGridHeaders() => desktop.Run(async () =>
    {
        Assert.IsType<App>(Application.Current);
        var resources = Application.Current.Resources;

        // Every implicit control style defined directly in App.xaml must retain a ControlTemplate through BasedOn.
        foreach (object key in resources.Keys)
        {
            if (key is Type target && typeof(Control).IsAssignableFrom(target) && resources[key] is Style style)
            {
                Assert.NotNull(style.BasedOn);
                Assert.True(HasControlTemplate(style), $"Compiled App.baml implicit Style for {target.Name} lost its ControlTemplate.");
            }
        }

        var headerStyle = Assert.IsType<Style>(resources[typeof(DataGridColumnHeader)]);
        var materialHeader = Assert.IsType<Style>(Application.Current.TryFindResource("MaterialDesignDataGridColumnHeader"));
        Assert.True(InheritsStyle(headerStyle, materialHeader), "Implicit DataGridColumnHeader style must inherit MaterialDesignDataGridColumnHeader.");

        // Lay out a real RecoveryDialog and verify its rendered headers use Material Design, not Windows Aero.
        var hostWindow = new Window { Width = 920, Height = 480, Content = new RecoveryDialog() };
        hostWindow.Show();
        try
        {
            await HiddenDesktop.Settle();
            var grid = Tree(hostWindow).OfType<DataGrid>().Single();
            var headers = Tree(grid).OfType<DataGridColumnHeader>().Where(h => h.Column is not null).ToArray();
            Assert.Equal(4, headers.Length);
            foreach (var header in headers)
            {
                Assert.Contains(Tree(header), e => e is ListSortDirectionIndicator);
                Assert.DoesNotContain(Tree(header), e => e.GetType().Name == "DataGridHeaderBorder");
                Assert.Contains(Tree(header).OfType<TextBlock>(), tb => tb.TextWrapping == TextWrapping.Wrap);
            }
        }
        finally
        {
            hostWindow.Close();
            await HiddenDesktop.Settle();
        }
    });

    [Fact]
    public Task SheetMetalCustomColumnHeaderStyleKeepsMaterialDesignTemplateAndWrapping() => InChinese(
        async () => { var d = await Document(); return (new SheetMetalEditorWindow(new(d, Kernel)), d); },
        async (window, _) =>
        {
            var grid = Find<DataGrid>(window, "SheetFlangeGrid");
            var headers = Tree(grid).OfType<DataGridColumnHeader>().Where(h => h.Column is not null).ToArray();
            Assert.Equal(8, headers.Length);
            foreach (var header in headers)
            {
                Assert.Contains(Tree(header), e => e is ListSortDirectionIndicator);
                Assert.DoesNotContain(Tree(header), e => e.GetType().Name == "DataGridHeaderBorder");
                Assert.Contains(Tree(header).OfType<TextBlock>(), tb => tb.TextWrapping == TextWrapping.Wrap);
            }
            await Press(Find<Button>(window, "CancelButton"));
        });

    [Fact]
    public Task DarkThemeDataGridSelectionIsCalmOpaqueAndSurvivesThemeSwitches() => desktop.Run(() =>
    {
        var palette = new PaletteHelper();
        var original = palette.GetTheme();
        try
        {
            // Initial startup theme from CadoryxBundledTheme in compiled App.baml (before ApplicationThemeService runs).
            AssertCalmDarkDataGridSelection(Application.Current.Resources);

            var service = new ApplicationThemeService();
            service.ApplyTheme(isDarkTheme: true, 0xFF3F51B5, 0xFF03A9F4);
            AssertCalmDarkDataGridSelection(Application.Current.Resources);

            // Switching to Light theme must not stay stuck on a dark selection brush.
            service.ApplyThemeLightDark(false);
            var lightBrush = Assert.IsType<SolidColorBrush>(Application.Current.TryFindResource("MaterialDesign.Brush.DataGrid.Selected"));
            Assert.Equal(Color.FromRgb(0xD8, 0xD8, 0xD8), lightBrush.Color);

            // Switching back to Dark theme re-applies the calm opaque dark selection.
            service.ApplyThemeLightDark(true);
            AssertCalmDarkDataGridSelection(Application.Current.Resources);

            // Extreme user primary colors stay calm and WCAG AA legible.
            service.ApplyThemeColors(0xFFFFFFFF, 0xFF03A9F4);
            AssertCalmDarkDataGridSelection(Application.Current.Resources);
            service.ApplyThemeColors(0xFF000000, 0xFF03A9F4);
            AssertCalmDarkDataGridSelection(Application.Current.Resources);
        }
        finally
        {
            palette.SetTheme(original);
        }
    });
}
