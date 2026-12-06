using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Views.Dialogs;

/// <summary>The document's parts, layers and materials (Cadoryx.wpf/Views/Dialogs/DocumentResourcesDialog); Close closes it with "True".</summary>
public partial class DocumentResourcesDialog : UserControl
{
    public DocumentResourcesDialog()=>InitializeComponent();
    private void CloseClicked(object? sender,RoutedEventArgs e)=>DialogHost.CloseDialog(this,bool.TrueString);
}
