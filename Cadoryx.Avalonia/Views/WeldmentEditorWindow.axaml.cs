using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The weldment editor (Cadoryx.wpf/Views/WeldmentEditorWindow.xaml.cs).</summary>
public partial class WeldmentEditorWindow : Window
{
    public WeldmentEditorViewModel Editor {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public WeldmentEditorWindow(){InitializeComponent();}
    public WeldmentEditorWindow(WeldmentEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;Editor.CloseRequested+=OnClose;Closing+=OnClosing;
    }
    private void OnClose(object? sender,EventArgs e)=>Close();
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;Dispatcher.UIThread.Post(Close,DispatcherPriority.Background);}
    }
}

/// <summary>Opens the weldment editor beside the 3D view.</summary>
public sealed class WeldmentEditorHost : IWeldmentEditorHost
{
    public Task ShowAsync(WeldmentEditorViewModel editor)=>EditorWindows.ShowAsync(new WeldmentEditorWindow(editor));
}
