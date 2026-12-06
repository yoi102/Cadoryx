using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The surface operations (Cadoryx.wpf/Views/SurfaceEditorWindow.xaml.cs).</summary>
public partial class SurfaceEditorWindow : Window
{
    public SurfaceEditorViewModel Editor {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public SurfaceEditorWindow(){InitializeComponent();}
    public SurfaceEditorWindow(SurfaceEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Editor.CloseRequested+=OnClose;Closing+=OnClosing;
        AttachViewport();
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;Dispatcher.UIThread.Post(Close,DispatcherPriority.Background);}
    }
}

/// <summary>Opens the surface operations beside the 3D view.</summary>
public sealed class SurfaceEditorHost : ISurfaceEditorHost
{
    public Task ShowAsync(SurfaceEditorViewModel editor)=>EditorWindows.ShowAsync(new SurfaceEditorWindow(editor));
}
