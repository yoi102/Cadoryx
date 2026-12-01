using System.Windows;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class ConfigurationEditorWindow:MetroWindow
{
    public ConfigurationEditorViewModel Editor {get;}
    public ConfigurationEditorWindow(ConfigurationEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;Closed+=(_,_)=>Editor.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    /// <summary>Closes this window as Close does (asking about unsaved changes) and opens the parameter editor in its place.</summary>
    private async void OnEditParameters(object sender,RoutedEventArgs e)
    {
        var main=Application.Current?.MainWindow?.DataContext as MainWindowViewModel;
        if(ReferenceEquals(EditorWindows.Current,this)){if(!await EditorWindows.CloseAsync())return;}
        else{Close();if(IsLoaded)return;}
        // The main window takes a moment to see the editor closed before it opens another.
        for(int i=0;i<100&&main is not null&&!main.EditParametersCommand.CanExecute(null);i++)await Task.Delay(20);
        if(main?.EditParametersCommand.CanExecute(null)==true)main.EditParametersCommand.Execute(null);
    }
}
public sealed class ConfigurationEditorHost:IConfigurationEditorHost
{
    public Task ShowAsync(ConfigurationEditorViewModel editor)
    =>EditorWindows.ShowAsync(new ConfigurationEditorWindow(editor));
}
