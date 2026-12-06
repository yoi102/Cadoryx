using System.Windows.Controls;
using System.Windows.Input;

namespace Cadoryx.wpf.Views.Toolboxes;

public partial class PropertiesToolboxView
{
    public PropertiesToolboxView()
    {
        InitializeComponent();
    }

    // The name applies when the box loses focus; Enter applies it at once and Esc puts the current name back.
    private void OnNameKeyDown(object sender,KeyEventArgs e)
    {
        var binding=NameInput.GetBindingExpression(TextBox.TextProperty);
        if(e.Key==Key.Enter){binding?.UpdateSource();e.Handled=true;}
        else if(e.Key==Key.Escape){binding?.UpdateTarget();NameInput.SelectAll();e.Handled=true;}
    }

    /// <summary>
    /// The arrow keys on the closed material list open it instead of choosing the next row (review of 2026-12-06): a row of the
    /// library chosen is added to the document at once, so browsing the closed list with the keys added a material at each row.
    /// In the open list the keys only move the highlight, and Enter chooses. Typing a letter does not choose either
    /// (IsTextSearchEnabled is off in the XAML).
    /// </summary>
    private void OnMaterialListKeyDown(object sender,KeyEventArgs e)
    {
        if(sender is not ComboBox {IsDropDownOpen:false} list)return;
        if(e.Key is Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End){list.IsDropDownOpen=true;e.Handled=true;}
    }
}
