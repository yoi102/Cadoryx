using System.Windows;
using System.Windows.Controls;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// Shows a control's keyboard shortcut after its tooltip text ("Undo  (Ctrl+Z)"), as ribbon tooltips do elsewhere.
/// The localized tooltip binding is left alone; only the opened tooltip's string format gains the shortcut.
/// </summary>
public static class ShortcutHint
{
    public static readonly DependencyProperty GestureProperty=DependencyProperty.RegisterAttached("Gesture",typeof(string),
        typeof(ShortcutHint),new PropertyMetadata(null));
    public static string? GetGesture(DependencyObject element)=>(string?)element.GetValue(GestureProperty);
    public static void SetGesture(DependencyObject element,string? value)=>element.SetValue(GestureProperty,value);

    static ShortcutHint()
    {
        EventManager.RegisterClassHandler(typeof(ToolTip),FrameworkElement.LoadedEvent,new RoutedEventHandler(OnToolTipShown));
        EventManager.RegisterClassHandler(typeof(ToolTip),ToolTip.OpenedEvent,new RoutedEventHandler(OnToolTipShown));
    }
    // Touching the type from XAML runs the static constructor; App also calls this at start-up.
    public static void Register(){}

    private static void OnToolTipShown(object sender,RoutedEventArgs e)
    {
        if(sender is ToolTip {PlacementTarget:{} owner,Content:string} tip&&GetGesture(owner) is {Length:>0} gesture)
            tip.ContentStringFormat=Format(gesture);
    }
    internal static string Format(string gesture)=>"{0}  ("+gesture.Replace("{","{{").Replace("}","}}")+")";
}
