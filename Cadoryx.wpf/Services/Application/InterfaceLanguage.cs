using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Cadoryx.wpf.Services.Application;

/// <summary>
/// WPF chooses the font and the glyph forms of Chinese and Japanese text by the element's Language, not by the thread
/// culture. Left at its default (en-US), Chinese labels on a Japanese Windows were drawn in Japanese glyph forms with a
/// mix of fonts in one line (2026-12-01). Every element takes the interface language instead: the default for all
/// elements is set once, before the first window; a later switch sets it on the open windows, and on each window,
/// tooltip and context menu as it appears.
/// </summary>
internal static class InterfaceLanguage
{
    private static XmlLanguage? current;

    public static XmlLanguage? Current => current;

    public static void Apply(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        var language = XmlLanguage.GetLanguage(culture.IetfLanguageTag);
        if (current is null)
        {
            FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement), new FrameworkPropertyMetadata(language));
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnShown));
            EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent, new RoutedEventHandler(OnShown));
            EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler(OnShown));
        }
        current = language;
        if (System.Windows.Application.Current?.Dispatcher.CheckAccess() == true)
            foreach (Window window in System.Windows.Application.Current.Windows) window.Language = language;
    }

    private static void OnShown(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && current is not null && element.Language != current) element.Language = current;
    }
}
