using Avalonia.Controls;
using Avalonia.Threading;

namespace Cadoryx.Ava.Views.EditorsA;

/// <summary>
/// How the editor windows of this group close, as their WPF code-behind does (Cadoryx.wpf/Views/*EditorWindow.xaml.cs): the first Closing
/// is cancelled, the editor lets go of its preview and its work (DisposeAsync), and the window then closes for good. However the window is
/// closed (Esc, the editor's own request, the title bar, the main window), the editor is disposed before it goes. The editor's request to
/// close (<see cref="RequestClose"/>) is ignored once closing has begun.
/// </summary>
internal sealed class EditorClosing
{
    private readonly Window window;
    private readonly Func<ValueTask> dispose;
    private readonly Action? before,after;
    private bool closing,closeReady;
    private EditorClosing(Window window,Func<ValueTask> dispose,Action? before,Action? after)
    {
        this.window=window;this.dispose=dispose;this.before=before;this.after=after;
        window.Closing+=OnClosing;
    }
    /// <summary>
    /// Closes <paramref name="window"/> only after <paramref name="dispose"/> has completed. <paramref name="before"/> runs when closing
    /// begins (letting go of events, a native view), <paramref name="after"/> when the editor has been disposed.
    /// </summary>
    public static EditorClosing Attach(Window window,Func<ValueTask> dispose,Action? before=null,Action? after=null)=>new(window,dispose,before,after);
    /// <summary>Whether the window has begun to close.</summary>
    public bool IsClosing=>closing;
    /// <summary>The editor asks to close (it was confirmed, cancelled or its document went away).</summary>
    public void RequestClose(){if(!closing)window.Close();}
    private async void OnClosing(object? sender,WindowClosingEventArgs e)
    {
        if(closeReady)return;
        e.Cancel=true;
        if(closing)return;
        closing=true;
        try
        {
            before?.Invoke();
            await dispose();
        }
        catch(Exception error){System.Diagnostics.Trace.TraceError(error.ToString());}
        finally
        {
            try{after?.Invoke();}
            catch(Exception error){System.Diagnostics.Trace.TraceError(error.ToString());}
            closeReady=true;
            // Disposal can complete synchronously; the active Closing event is left before the window is closed again.
            Dispatcher.UIThread.Post(window.Close,DispatcherPriority.Background);
        }
    }
}
