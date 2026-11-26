using System.Globalization;
using System.Windows.Data;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Notifications;

namespace Cadoryx.wpf.Converters;

/// <summary>The level of a message (information, warning, error) in the interface language instead of the enum name.</summary>
public sealed class MessageLevelConverter : IValueConverter
{
    public static MessageLevelConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is CadMessageLevel level ? Strings.ResourceManager.GetString("MessageLevel" + level, Strings.Culture) ?? level.ToString() : value;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}
