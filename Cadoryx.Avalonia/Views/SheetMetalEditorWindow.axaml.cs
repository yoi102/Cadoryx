using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The sheet metal editor (Cadoryx.wpf/Views/SheetMetalEditorWindow.xaml.cs).</summary>
public partial class SheetMetalEditorWindow : Window
{
    public SheetMetalEditorViewModel Editor {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public SheetMetalEditorWindow(){InitializeComponent();}
    public SheetMetalEditorWindow(SheetMetalEditorViewModel editor)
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

/// <summary>Opens the sheet metal editor beside the 3D view.</summary>
public sealed class SheetMetalEditorHost : ISheetMetalEditorHost
{
    public Task ShowAsync(SheetMetalEditorViewModel editor)=>EditorWindows.ShowAsync(new SheetMetalEditorWindow(editor));
}
