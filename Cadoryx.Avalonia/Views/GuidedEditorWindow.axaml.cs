using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>The sweep and loft editor (Cadoryx.wpf/Views/GuidedEditorWindow.xaml.cs).</summary>
public partial class GuidedEditorWindow : Window
{
    public GuidedEditorViewModel Editor {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public GuidedEditorWindow(){InitializeComponent();}
    public GuidedEditorWindow(GuidedEditorViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;editor.CloseRequested+=OnClose;Closing+=OnClosing;AttachViewport();
        // The further options are closed for a new sweep or loft and open for one that is edited, which may use any of them (2026-12-06).
        SweepAdvanced.IsExpanded=LoftAdvanced.IsExpanded=!editor.IsNew;
        // Beside the 3D view the sweep's own preview gives way to its form (2026-12-16: it kept its 420, and the number boxes were cut off).
        SizeChanged+=(_,_)=>ViewportContainer.Width=Math.Min(420,Bounds.Width*0.43);
    }
    private void OnClose(object? sender,EventArgs e){if(!closing)Close();}
    /// <summary>The editor lets go of its preview first; the window closes when it has.</summary>
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}finally{closeReady=true;Dispatcher.UIThread.Post(Close,DispatcherPriority.Background);}
    }
}

/// <summary>Opens the sweep and loft editor beside the 3D view.</summary>
public sealed class GuidedEditorHost : IGuidedEditorHost
{
    public Task ShowAsync(GuidedEditorViewModel editor)=>EditorWindows.ShowAsync(new GuidedEditorWindow(editor));
}
