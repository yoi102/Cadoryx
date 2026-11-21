using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Cadoryx.wpf.Controls;

/// <summary>What Enter does in an editor window, as in other CAD dialogs.</summary>
public enum DialogEnterAction { None, Preview, Confirm }

/// <summary>
/// Enter in an editor window confirms it, or, while confirming still needs a preview, calculates the preview first
/// (so Enter, Enter previews and confirms). The value being typed is committed before either runs. Enter keeps its
/// usual meaning in a multi-line box, an open drop-down, a data grid and on a focused button.
/// Mark the buttons with <c>DialogKeys.EnterAction="Confirm"</c> / <c>"Preview"</c>.
/// </summary>
public static class DialogKeys
{
    public static readonly DependencyProperty EnterActionProperty=DependencyProperty.RegisterAttached("EnterAction",
        typeof(DialogEnterAction),typeof(DialogKeys),new PropertyMetadata(DialogEnterAction.None,OnEnterActionChanged));
    public static DialogEnterAction GetEnterAction(DependencyObject element)=>(DialogEnterAction)element.GetValue(EnterActionProperty);
    public static void SetEnterAction(DependencyObject element,DialogEnterAction value)=>element.SetValue(EnterActionProperty,value);

    private static readonly DependencyProperty HookedProperty=DependencyProperty.RegisterAttached("Hooked",typeof(bool),typeof(DialogKeys));

    private static void OnEnterActionChanged(DependencyObject d,DependencyPropertyChangedEventArgs e)
    {
        if(d is not ButtonBase button||(DialogEnterAction)e.NewValue==DialogEnterAction.None)return;
        if(button.IsLoaded)Hook(button);else button.Loaded+=(_,_)=>Hook(button);
    }
    private static void Hook(ButtonBase button)
    {
        if(Window.GetWindow(button) is not {} window||(bool)window.GetValue(HookedProperty))return;
        window.SetValue(HookedProperty,true);
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.None&&!e.Handled&&Handle(window,Keyboard.FocusedElement as DependencyObject))e.Handled=true;};
    }

    /// <summary>Runs Enter for the buttons under <paramref name="root"/>; false when Enter belongs to the focused control or nothing can run.</summary>
    internal static bool Handle(DependencyObject root,DependencyObject? focused)
    {
        if(focused is ButtonBase||focused is TextBox {AcceptsReturn:true}||Ancestor<ComboBox>(focused) is {IsDropDownOpen:true}||
           Ancestor<DataGrid>(focused) is not null)
            return false;
        var buttons=Descendants(root).OfType<ButtonBase>().Where(b=>GetEnterAction(b)!=DialogEnterAction.None&&Shown(b)).ToArray();
        if(buttons.Length==0)return false;
        // Move focus off the field so its text reaches the view model (bindings and numeric boxes commit on lost focus).
        if(focused is IInputElement element&&Descendants(root).OfType<ButtonBase>().FirstOrDefault(b=>b.IsEnabled&&b.Focusable&&Shown(b)) is {} sink)
        {
            sink.Focus();
            element.Focus();
        }
        var target=buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Confirm&&b.IsEnabled)??
                   buttons.FirstOrDefault(b=>GetEnterAction(b)==DialogEnterAction.Preview&&b.IsEnabled);
        if(target is null)return false;
        if(UIElementAutomationPeer.CreatePeerForElement(target)?.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoke)invoke.Invoke();
        return true;
    }

    // Visibility rather than IsVisible, which is false until the window is on screen.
    private static bool Shown(UIElement element)
    {
        for(DependencyObject? current=element;current is not null;current=VisualTreeHelper.GetParent(current))
            if(current is UIElement {Visibility:not Visibility.Visible})return false;
        return true;
    }
    private static T? Ancestor<T>(DependencyObject? element) where T:DependencyObject
    {
        for(var current=element;current is not null;current=current is Visual?VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
            if(current is T match)return match;
        return null;
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
        {
            var child=VisualTreeHelper.GetChild(root,i);
            yield return child;
            foreach(var nested in Descendants(child))yield return nested;
        }
    }
}
