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
        Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;Editor.CloseRequested+=OnClose;Closed+=(_,_)=>Editor.CloseRequested-=OnClose;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
}
public sealed class ConfigurationEditorHost:IConfigurationEditorHost
{
    public Task ShowAsync(ConfigurationEditorViewModel editor)
    {new ConfigurationEditorWindow(editor){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
}
