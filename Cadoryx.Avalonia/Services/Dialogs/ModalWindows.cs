using Avalonia.Controls;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>
/// The dialog windows that answer before anything else happens (the document settings and the delivery, which the WPF interface opens with
/// ShowDialog over the main window): modal to the main window, centred on it.
/// </summary>
public static class ModalWindows
{
    /// <summary>The main window: the application's, or the one whose dialog host is the main dialog host (a window made without the desktop lifetime).</summary>
    public static Window? Owner=>MainWindows.Main??(DialogHosts.Root is {} root?TopLevel.GetTopLevel(root) as Window:null);

    /// <summary>Shows <paramref name="window"/> modal to the main window and completes when it has closed.</summary>
    public static async Task ShowAsync(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if(Owner is {IsVisible:true} owner&&!ReferenceEquals(owner,window)){await window.ShowDialog(owner);return;}
        // Without a main window on the screen there is nothing to be modal to; the window is shown by itself.
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>closed.TrySetResult();
        window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
        window.Show();
        await closed.Task;
    }
}
