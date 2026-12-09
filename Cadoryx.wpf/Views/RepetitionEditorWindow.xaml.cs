using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Views;

public partial class RepetitionEditorWindow:MetroWindow
{
    public RepetitionEditorViewModel Editor {get;}
    private bool closing,closeReady;
    public RepetitionEditorWindow(RepetitionEditorViewModel editor)
    {Editor=editor;InitializeComponent();WindowFit.ToWorkArea(this);DataContext=editor;editor.CloseRequested+=OnClose;Closing+=OnClosing;editor.ReadClipboardText=ReadClipboard;}
    /// <summary>The clipboard's text for the rows of a table-driven pattern; null when it has none or cannot be read now.</summary>
    private static Task<string?> ReadClipboard()
    {
        try{return Task.FromResult<string?>(Clipboard.ContainsText()?Clipboard.GetText():null);}
        catch(System.Runtime.InteropServices.ExternalException){return Task.FromResult<string?>(null);}
    }
    private void OnClose(object? sender,EventArgs e){if(!closing)Close();}
    private async void OnClosing(object? sender,CancelEventArgs e)
    {
        if(closeReady)return;e.Cancel=true;if(closing)return;closing=true;Editor.CloseRequested-=OnClose;
        try{await Editor.DisposeAsync();}finally{closeReady=true;_=Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(Close));}
    }
}
public sealed class RepetitionEditorHost:IRepetitionEditorHost
{
    public Task ShowAsync(RepetitionEditorViewModel editor)
    =>EditorWindows.ShowAsync(new RepetitionEditorWindow(editor));
}
