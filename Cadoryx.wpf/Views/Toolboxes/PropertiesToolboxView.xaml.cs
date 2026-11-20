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
}
