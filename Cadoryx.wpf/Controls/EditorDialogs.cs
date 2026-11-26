using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using Cadoryx.ViewModels;
using MaterialDesignThemes.Wpf;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// A dialog host of the editor window itself. The questions of an editor (unsaved changes, steps that cannot be undone) are shown there,
/// above the editor, by the application's dialog service; the host of the main window would be hidden behind the editor.
/// </summary>
public static class EditorDialogs
{
    private static readonly ConditionalWeakTable<Window,string> Identifiers=new();
    /// <summary>Puts the content of <paramref name="window"/> into a dialog host of its own (once) and returns the identifier of that host.</summary>
    public static string Attach(Window window)
    {
        if(Identifiers.TryGetValue(window,out var known))return known;
        var identifier="Editor."+Guid.NewGuid().ToString("N");
        var content=window.Content;window.Content=null;
        window.Content=new DialogHost{Identifier=identifier,Content=content};
        Identifiers.Add(window,identifier);
        return identifier;
    }
}

/// <summary>
/// Asks the editor before its window closes. The Close button, Esc, the title bar and the main window all close the window, so all of them
/// come here; nothing is asked when nothing changed.
/// </summary>
public sealed class ClosePrompt
{
    private static readonly ConditionalWeakTable<Window,ClosePrompt> Prompts=new();
    private readonly Window window;
    private readonly IUnsavedChangesEditor editor;
    private bool asking,allowed;
    private ClosePrompt(Window window,IUnsavedChangesEditor editor)
    {
        this.window=window;this.editor=editor;editor.DialogIdentifier=EditorDialogs.Attach(window);
        window.Closing+=OnClosing;
    }
    public static ClosePrompt Attach(Window window,IUnsavedChangesEditor editor)
    {
        var prompt=new ClosePrompt(window,editor);Prompts.AddOrUpdate(window,prompt);return prompt;
    }
    public static ClosePrompt? Of(Window window)=>Prompts.TryGetValue(window,out var prompt)?prompt:null;
    /// <summary>Whether a question is open.</summary>
    public bool IsAsking=>asking;
    private void OnClosing(object? sender,CancelEventArgs e)
    {
        if(allowed||e.Cancel||!editor.NeedsCloseQuestion)return;
        e.Cancel=true;
        _=AskAsync();
    }
    /// <summary>Closes the window after the question; false when the user keeps it open (or a question is already open).</summary>
    public async Task<bool> TryCloseAsync()
    {
        if(!editor.NeedsCloseQuestion){allowed=true;window.Close();return true;}
        return await AskAsync();
    }
    private async Task<bool> AskAsync()
    {
        if(asking)return false;
        asking=true;
        try{if(!await editor.ConfirmCloseAsync())return false;}
        catch(Exception error){System.Diagnostics.Trace.TraceError(error.ToString());return false;}
        finally{asking=false;}
        allowed=true;
        // The answer can come while the window is still in its Closing event, where another Close is ignored.
        await window.Dispatcher.InvokeAsync(window.Close,System.Windows.Threading.DispatcherPriority.Background);
        return true;
    }
}
