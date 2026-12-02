using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Cadoryx.wpf.Converters;

/// <summary>
/// Visible when the first text says something the other texts of the panel do not already say (2026-12-02: the modeling panel showed the
/// drawing hint under its button and again as the status line at its foot).
/// </summary>
public sealed class NewTextVisibilityConverter : IMultiValueConverter
{
    public static readonly NewTextVisibilityConverter Instance = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length == 0 || values[0] is not string { Length: > 0 } text) return Visibility.Collapsed;
        return values.Skip(1).Any(other => other is string shown && string.Equals(shown.Trim(), text.Trim(), StringComparison.Ordinal)) ? Visibility.Collapsed : Visibility.Visible;
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
