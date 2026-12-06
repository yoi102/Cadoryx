using Avalonia.Controls;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The configurations of the document (Cadoryx.wpf/Views/ConfigurationEditorWindow.xaml.cs). The table keeps its changes until Save, so
/// the window asks before they are lost.
/// </summary>
public partial class ConfigurationEditorWindow : Window
{
    public ConfigurationEditorViewModel Editor {get;}=null!;
    private bool closed;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public ConfigurationEditorWindow(){InitializeComponent();}
    public ConfigurationEditorWindow(ConfigurationEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;
        Closed+=(_,_)=>{closed=true;Editor.CloseRequested-=OnClose;};
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    /// <summary>Closes this window as Close does (asking about unsaved changes) and opens the parameter editor in its place.</summary>
    private async void OnEditParameters(object? sender,RoutedEventArgs e)
    {
        var main=MainWindows.Main?.DataContext as MainWindowViewModel;
        if(ReferenceEquals(EditorWindows.Current,this)){if(!await EditorWindows.CloseAsync())return;}
        else{Close();if(!closed)return;}
        // The main window takes a moment to see the editor closed before it opens another.
        for(int i=0;i<100&&main is not null&&!main.EditParametersCommand.CanExecute(null);i++)await Task.Delay(20);
        if(main?.EditParametersCommand.CanExecute(null)==true)main.EditParametersCommand.Execute(null);
    }
}

/// <summary>Opens the configurations beside the 3D view.</summary>
public sealed class ConfigurationEditorHost : IConfigurationEditorHost
{
    public Task ShowAsync(ConfigurationEditorViewModel editor)=>EditorWindows.ShowAsync(new ConfigurationEditorWindow(editor));
}
