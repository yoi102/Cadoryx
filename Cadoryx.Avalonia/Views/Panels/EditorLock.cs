using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views.Panels;

/// <summary>
/// While an editor window is open, the panels that change the document (modeling, properties, model tree, command line, AI assistant) take
/// no mouse or keyboard input: a press there says in the status bar that an editor is open and brings the editor to the front. The viewport,
/// the view commands, the review panel and the messages stay as they are (Cadoryx.wpf/Controls/EditorLock.cs). WPF registers class handlers
/// for the panel types; here each locked view attaches tunnel handlers to itself, which run before anything inside it sees the input. The
/// technical drawing window's content can attach them the same way.
/// </summary>
public static class EditorLock
{
    /// <summary>Makes <paramref name="panel"/> refuse presses, keys and typed text while an editor window is open.</summary>
    public static void Attach(Control panel)
    {
        panel.AddHandler(InputElement.PointerPressedEvent,OnInput,RoutingStrategies.Tunnel);
        panel.AddHandler(InputElement.KeyDownEvent,OnInput,RoutingStrategies.Tunnel);
        panel.AddHandler(InputElement.TextInputEvent,OnInput,RoutingStrategies.Tunnel);
        // The menu of a right click opens on the release; the press was refused already, so it is only kept shut.
        panel.AddHandler(InputElement.ContextRequestedEvent,(_,e)=>{if(!e.Handled&&IsLocked(panel))e.Handled=true;},RoutingStrategies.Tunnel);
    }

    private static void OnInput(object? sender,RoutedEventArgs e)
    {
        if(e.Handled||sender is not Control panel||MainOf(panel) is not {IsEditorOpen:true} main)return;
        e.Handled=true;main.RefuseWhileEditing();
    }

    /// <summary>Whether an editor window is open for the window <paramref name="control"/> is in.</summary>
    public static bool IsLocked(Control control)=>MainOf(control) is {IsEditorOpen:true};

    /// <summary>The main window's view model: the panels are in the main window; otherwise the application's main window.</summary>
    public static MainWindowViewModel? MainOf(Control control)=>
        TopLevel.GetTopLevel(control)?.DataContext as MainWindowViewModel??MainWindows.Main?.DataContext as MainWindowViewModel;
}
