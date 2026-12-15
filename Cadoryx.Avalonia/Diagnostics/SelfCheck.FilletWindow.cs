using Avalonia.Controls;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;

namespace Cadoryx.Ava.Diagnostics;

internal sealed partial class ViewInput
{
    /// <summary>
    /// A new fillet of edges, cancelled (2026-12-16, found by hand in the published application: the full-round editor opened by itself after
    /// every new fillet, kept or cancelled, because the list of the fillet's kinds wrote "nothing chosen" to the view model while the window
    /// was made). The window comes up with the fillet of edges chosen; when it has closed the command has ended and no other editor follows.
    /// </summary>
    public async Task<string> FilletWindowAloneAsync()
    {
        await ResetAsync();
        var running=main.ContourFilletCommand.ExecuteAsync(null);
        try
        {
            ContourLocalEditorWindow? opened=null;
            await Until(()=>(opened=EditorWindows.Current as ContourLocalEditorWindow) is {IsVisible:true,IsLoaded:true},()=>"The fillet window did not open.");
            await Settle(500);
            var fillet=opened!;var shown=fillet.FindControl<ComboBox>("FilletTypePicker")?.SelectedValue;
            if(fillet.Editor.FilletType!="Edges"||!Equals(shown,"Edges"))throw new InvalidOperationException($"A new fillet is of \"{fillet.Editor.FilletType}\" and its list shows \"{shown}\".");
            fillet.Editor.CancelCommand.Execute(null);
            await Until(()=>!ReferenceEquals(EditorWindows.Current,fillet),()=>"The fillet window did not close.");
            // The command goes on for as long as an editor it opened is open.
            await Task.WhenAny(running,Task.Delay(5000));await Settle(300);
            if(!running.IsCompleted||EditorWindows.Current is not null||main.IsEditorOpen)
                throw new InvalidOperationException($"After the fillet was cancelled {EditorWindows.Current?.GetType().Name??"no window"} \"{EditorWindows.Current?.Title}\" is open and the command has {(running.IsCompleted?"ended":"not ended")}.");
            await running;
            return "a new fillet is one of edges; cancelled, the command ended and no other editor opened";
        }
        finally
        {
            if(EditorWindows.Current is {} open){open.Close();await Until(()=>EditorWindows.Current is null,()=>open.GetType().Name+" did not close.");}
            await Task.WhenAny(running,Task.Delay(15000));
        }
    }
}
