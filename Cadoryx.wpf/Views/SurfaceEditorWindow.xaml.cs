using System.ComponentModel;
using System.Windows;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class SurfaceEditorWindow:MetroWindow
{
    public SurfaceEditorViewModel Editor {get;}
    private bool closing,closeReady;
    public SurfaceEditorWindow(SurfaceEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;Editor.CloseRequested+=OnClose;Closing+=OnClosing;
        AttachViewport();
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;_=Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,new Action(Close));}
    }
}
public sealed class SurfaceEditorHost:ISurfaceEditorHost
{
    public Task ShowAsync(SurfaceEditorViewModel editor)
    {new SurfaceEditorWindow(editor){Owner=Application.Current.MainWindow}.ShowDialog();return Task.CompletedTask;}
}
