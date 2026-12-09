using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>The thread on a cylinder (2026-12-09); shown by <see cref="HoleEditorHost"/>.</summary>
public partial class ThreadFeatureEditorWindow:MetroWindow
{
    public ThreadFeatureEditorViewModel Editor {get;}
    private bool closing,closeReady;
    public ThreadFeatureEditorWindow(ThreadFeatureEditorViewModel editor)
    {Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;editor.CloseRequested+=OnClose;Closing+=OnClosing;}
    private void OnClose(object? sender,EventArgs e){if(!closing)Close();}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}finally{closeReady=true;_=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Close));}
    }
}
