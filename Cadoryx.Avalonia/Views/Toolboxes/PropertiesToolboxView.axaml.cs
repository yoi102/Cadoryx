using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Ava.Views.Panels;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>The Properties panel (Cadoryx.wpf/Views/Toolboxes/PropertiesToolboxView.xaml.cs): the tool's values, or the selection's.</summary>
public partial class PropertiesToolboxView : UserControl
{
    public PropertiesToolboxView()
    {
        InitializeComponent();
        EditorLock.Attach(this);
        NameInput.AddHandler(KeyDownEvent,OnNameKeyDown,RoutingStrategies.Tunnel);
        MaterialInput.AddHandler(KeyDownEvent,OnMaterialListKeyDown,RoutingStrategies.Tunnel);
    }

    // The name applies when the box loses focus; Enter applies it at once and Esc puts the current name back.
    private void OnNameKeyDown(object? sender,KeyEventArgs e)
    {
        var binding=BindingOperations.GetBindingExpressionBase(NameInput,TextBox.TextProperty);
        if(e.Key==Key.Enter){binding?.UpdateSource();e.Handled=true;}
        else if(e.Key==Key.Escape){binding?.UpdateTarget();NameInput.SelectAll();e.Handled=true;}
    }

    /// <summary>
    /// The arrow keys on the closed material list open it instead of choosing the next row (review of 2026-12-06): a row of the library
    /// chosen is added to the document at once, so browsing the closed list with the keys added a material at each row. In the open list the
    /// keys only move the highlight, and Enter chooses. Typing a letter does not choose either (IsTextSearchEnabled is off in the XAML).
    /// </summary>
    private void OnMaterialListKeyDown(object? sender,KeyEventArgs e)
    {
        if(sender is not ComboBox list||e.KeyModifiers!=KeyModifiers.None)return;
        if(!list.IsDropDownOpen)
        {
            if(e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End){list.IsDropDownOpen=true;e.Handled=true;}
            return;
        }
        // Avalonia's open list selects the row the keys move to; here they move only the highlight, as in the WPF list.
        if(e.Key is not (Key.Up or Key.Down)||list.ItemCount==0)return;
        int current=TopLevel.GetTopLevel(list)?.FocusManager?.GetFocusedElement() is ComboBoxItem focused?list.IndexFromContainer(focused):list.SelectedIndex;
        int next=current<0?(e.Key==Key.Down?0:list.ItemCount-1):Math.Clamp(current+(e.Key==Key.Down?1:-1),0,list.ItemCount-1);
        list.ScrollIntoView(next);
        if(list.ContainerFromIndex(next) is ComboBoxItem item)item.Focus(NavigationMethod.Unspecified);
        e.Handled=true;
    }
}
