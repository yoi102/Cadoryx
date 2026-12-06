using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class GuidedEditorWindow:MetroWindow
{
    public GuidedEditorViewModel Editor {get;}
    private bool closing,closeReady;
    public GuidedEditorWindow(GuidedEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;editor.CloseRequested+=OnClose;Closing+=OnClosing;AttachViewport();
        // The further options are closed for a new sweep or loft and open for one that is edited, which may use any of them (2026-12-06).
        SweepAdvanced.IsExpanded=LoftAdvanced.IsExpanded=!editor.IsNew;
    }
    private void OnClose(object? sender,EventArgs e){if(!closing)Close();}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}finally{closeReady=true;_=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Close));}
    }
}
public sealed class GuidedEditorHost:IGuidedEditorHost
{
    public Task ShowAsync(GuidedEditorViewModel editor)
    =>EditorWindows.ShowAsync(new GuidedEditorWindow(editor));
}
