using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;

namespace Cadoryx.Ava.Controls.Shell;

/// <summary>
/// The keys a menu item shows, written as the WPF interface writes them. Avalonia's <see cref="MenuItem.InputGesture"/> is a
/// <see cref="KeyGesture"/> and shows Avalonia's key names ("Alt+Left Arrow", "NumPad9", "Delete"); WPF's menu items show their
/// InputGestureText ("Alt+←", "Num 9", "Del"). <see cref="TextProperty"/> is that text; the menu items' style (Themes/MenuGestures.axaml)
/// shows it in place of the gesture. A menu item without it shows its gesture as the window's shortcuts write keys ("Ctrl+1",
/// "Ctrl+Shift+S"), which is what the WPF interface writes into the menu items of the shortcut table's commands.
/// The gesture stays on the item: the search of the commands reads it.
/// </summary>
public static class MenuGesture
{
    public static readonly AttachedProperty<string?> TextProperty=AvaloniaProperty.RegisterAttached<MenuItem,string?>("Text",typeof(MenuGesture));
    public static string? GetText(MenuItem item)=>item.GetValue(TextProperty);
    public static void SetText(MenuItem item,string? value)=>item.SetValue(TextProperty,value);

    /// <summary>What <paramref name="item"/> shows for its keys.</summary>
    public static string? Shown(MenuItem item)=>Shown(item.InputGesture,GetText(item));
    internal static string? Shown(KeyGesture? gesture,string? text)=>text is {Length:>0}?text:Format(gesture);
    /// <summary>A gesture as the shortcut table writes keys ("Ctrl+Alt+Shift+Left"); Avalonia's own text for a key that has no name there.</summary>
    public static string? Format(KeyGesture? gesture)=>gesture is null?null
        :WindowShortcutBindings.KeysOf(gesture.Key,gesture.KeyModifiers)?.ToString()??gesture.ToString("p",CultureInfo.CurrentCulture);

    /// <summary>For the style: the item's gesture and <see cref="TextProperty"/> to the text shown.</summary>
    public static readonly IMultiValueConverter ShownText=new ShownTextConverter();
    private sealed class ShownTextConverter : IMultiValueConverter
    {
        public object? Convert(IList<object?> values,Type targetType,object? parameter,CultureInfo culture)=>
            Shown(values.Count>0?values[0] as KeyGesture:null,values.Count>1?values[1] as string:null);
    }
}
