using System.ComponentModel;
using System.Windows;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class MechanismEditorWindow:MetroWindow
{
    public MechanismEditorViewModel Editor {get;}
    public MechanismEditorWindow(MechanismEditorViewModel editor)
    {Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);ClosePrompt.Attach(this,editor);DataContext=editor;Editor.CloseRequested+=OnClose;Closed+=OnClosed;}
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosed(object? sender,EventArgs e){Editor.CloseRequested-=OnClose;await Editor.DisposeAsync();}
}
public sealed class MechanismEditorHost:IMechanismEditorHost
{
    public Task ShowAsync(MechanismEditorViewModel editor)
    {new MechanismEditorWindow(editor){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
}
public partial class StandardPartWindow:MetroWindow
{
    public StandardPartWindow(StandardPartViewModel library){InitializeComponent();DataContext=library;library.CloseRequested+=(_,_)=>Close();}
}
public sealed class StandardPartHost:IStandardPartHost
{
    public Task ShowAsync(StandardPartViewModel library)
    {new StandardPartWindow(library){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
}
