using Avalonia.Controls;
using Avalonia.Threading;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The history queries (Cadoryx.wpf/Views/HistoryQueryWindow.xaml.cs): a saved query is analysed as soon as the window is there, and the
/// window closes when the editor has let go of its work.
/// </summary>
public partial class HistoryQueryWindow : Window
{
    public HistoryQueryViewModel Editor {get;}=null!;
    private bool closing,closeReady;
    /// <summary>For the XAML loader only; the editor is opened with its view model.</summary>
    public HistoryQueryWindow(){InitializeComponent();}
    public HistoryQueryWindow(HistoryQueryViewModel editor)
    {
        Editor=editor;InitializeComponent();DataContext=editor;
        Loaded+=(_,_)=>{if(Editor.SelectedQuery is not null)Editor.AnalyzeCommand.Execute(null);};
        Closing+=OnClosing;
    }
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;
        try{await Editor.DisposeAsync();}
        finally{closeReady=true;Dispatcher.UIThread.Post(Close);}
    }
}

/// <summary>Opens the history queries beside the 3D view.</summary>
public sealed class HistoryQueryHost : IHistoryQueryHost
{
    public Task ShowAsync(HistoryQueryViewModel editor)=>EditorWindows.ShowAsync(new HistoryQueryWindow(editor));
}
