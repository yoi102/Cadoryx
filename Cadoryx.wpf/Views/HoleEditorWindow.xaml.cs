using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class HoleEditorWindow:MetroWindow
{
    public HoleEditorViewModel Editor {get;}
    private bool closing,closeReady;
    public HoleEditorWindow(HoleEditorViewModel editor)
    {Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;editor.CloseRequested+=OnClose;Closing+=OnClosing;}
    private void OnClose(object? sender,EventArgs e){if(!closing)Close();}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}finally{closeReady=true;_=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Close));}
    }
}
public sealed class HoleEditorHost:IHoleEditorHost,IThreadFeatureEditorHost
{
    public Task ShowAsync(HoleEditorViewModel editor)
    =>EditorWindows.ShowAsync(new HoleEditorWindow(editor));
    /// <summary>The thread on a cylinder (2026-12-09) opens beside the 3D view as the hole editor does.</summary>
    public Task ShowAsync(ThreadFeatureEditorViewModel editor)=>EditorWindows.ShowAsync(new ThreadFeatureEditorWindow(editor));
}
