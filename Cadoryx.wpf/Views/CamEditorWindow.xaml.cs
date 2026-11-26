using System.Windows;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class CamEditorWindow:MetroWindow
{
    public CamEditorViewModel Editor {get;}
    public CamEditorWindow(CamEditorViewModel editor)
    {Editor=editor;InitializeComponent();ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;Loaded+=OnLoaded;Closed+=OnClosed;}
    private async void OnLoaded(object sender,RoutedEventArgs e)=>await Editor.ReadBodyAsync();
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Editor.CloseRequested-=OnClose;await Editor.DisposeAsync();}
}
public sealed class CamEditorHost:ICamEditorHost
{
    public Task ShowAsync(CamEditorViewModel editor)
    {new CamEditorWindow(editor){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
    public string? ChooseProgram(string name)
    {
        var invalid=System.IO.Path.GetInvalidFileNameChars();
        var dialog=new Microsoft.Win32.SaveFileDialog{Title=Strings.CamExport,FileName=new string([..name.Select(c=>invalid.Contains(c)?'_':c)]),Filter="G-code (*.nc)|*.nc|*.*|*.*",DefaultExt=".nc",AddExtension=true,OverwritePrompt=true};
        return dialog.ShowDialog(Application.Current.MainWindow)==true?dialog.FileName:null;
    }
}
