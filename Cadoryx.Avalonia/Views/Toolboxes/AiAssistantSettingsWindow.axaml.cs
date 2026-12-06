using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The assistant's settings (Cadoryx.wpf/Views/Toolboxes/AiAssistantSettingsWindow.xaml.cs): edited on the panel's view model as a draft that
/// Save keeps and Cancel, Esc or the title bar's close give up. Closes with true when saved.
/// </summary>
public partial class AiAssistantSettingsWindow : Window
{
    private bool saved;
    public AiAssistantSettingsWindow()
    {
        InitializeComponent();
        Loaded+=(_,_)=>(DataContext as AiAssistantToolboxViewModel)?.BeginSettingsEdit();
        Closing+=(_,_)=>{if(!saved&&DataContext is AiAssistantToolboxViewModel model)model.CancelSettingsEdit();};
    }

    private void OnSaveClick(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not AiAssistantToolboxViewModel model)return;
        if(model.TrySaveSettings()){saved=true;Close(true);}
    }

    private void OnCancelClick(object? sender,RoutedEventArgs e)=>Close(false);
}
