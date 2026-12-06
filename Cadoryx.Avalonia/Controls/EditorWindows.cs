using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;

namespace Cadoryx.Ava.Controls;

/// <summary>The application's main window, for owners and placement.</summary>
public static class MainWindows
{
    /// <summary>The desktop lifetime's main window; without one (the headless tests), the window of the main dialog host.</summary>
    public static Window? Main=>(Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow??
        (DialogHosts.Root is {} root?TopLevel.GetTopLevel(root) as Window:null);
    /// <summary>The window a file dialog or a message belongs to: the open editor, otherwise the main window.</summary>
    public static Window? Owner=>EditorWindows.Current??Main;
}

/// <summary>
/// The one way editor windows are opened (Cadoryx.wpf/Views/EditorWindows.cs). They are modeless and owned by the main window, so its 3D
/// view stays live: the user turns, zooms and pans the model, uses the view cube, the standard views, display modes, section and measure
/// review and selection while the editor draws its preview there. The main window refuses everything that would change the document
/// meanwhile (see MainWindowViewModel).
/// </summary>
public static class EditorWindows
{
    /// <summary>The space kept between the editor and the edge of the main window.</summary>
    public const double Margin=8;
    /// <summary>The share of the main window's width an editor may cover, unless its least width needs more (2026-12-01).</summary>
    public const double MainShare=0.5;
    /// <summary>The open editor window; there is at most one.</summary>
    public static Window? Current {get;private set;}
    /// <summary>Shows <paramref name="window"/> beside the 3D view and completes when it has closed.</summary>
    public static Task ShowAsync(Window window)
    {
        var owner=MainWindows.Main;
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>{if(ReferenceEquals(Current,window))Current=null;closed.TrySetResult();};
        Current=window;
        try
        {
            Place(window,owner);
            if(owner is not null&&!ReferenceEquals(owner,window)&&owner.IsVisible)window.Show(owner);else window.Show();
        }
        catch{if(ReferenceEquals(Current,window))Current=null;throw;}
        return closed.Task;
    }
    /// <summary>
    /// Docks the window beside the 3D view: at the left edge of the main window, over the model tree (which waits while an editor is open),
    /// centred on the main window's height and kept inside the work area. It covers at most half the main window unless its least width
    /// needs more, so the view where the preview is drawn stays in sight beside it.
    /// </summary>
    public static void Place(Window window,Window? owner)
    {
        var screen=(owner??window).Screens.ScreenFromWindow(owner??window)??(owner??window).Screens.Primary;
        double scale=screen?.Scaling??1;
        var area=screen is null?new Rect(0,0,1920,1040):new Rect(screen.WorkingArea.X/scale,screen.WorkingArea.Y/scale,screen.WorkingArea.Width/scale,screen.WorkingArea.Height/scale);
        var frame=owner is null?area:new Rect(owner.Position.X/scale,owner.Position.Y/scale,owner.Bounds.Width,owner.Bounds.Height);
        var (height,minHeight,_)=WindowFit.Fit(double.IsNaN(window.Height)?600:window.Height,window.MinHeight,double.NaN,area,false);
        double widest=owner is null?area.Width:Math.Max(Math.Min(window.MinWidth,area.Width),frame.Width*MainShare);
        double width=Math.Min(Math.Min(double.IsNaN(window.Width)?Math.Max(window.MinWidth,360):window.Width,widest),area.Width);
        window.MinHeight=minHeight;window.Height=height;window.MinWidth=Math.Min(window.MinWidth,width);window.Width=width;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        double left=Math.Clamp(frame.Left+Margin,area.Left,Math.Max(area.Left,area.Right-width));
        double top=Math.Clamp(frame.Top+(frame.Height-height)/2,area.Top,Math.Max(area.Top,area.Bottom-height));
        window.Position=new PixelPoint((int)(left*scale),(int)(top*scale));
    }
    /// <summary>Brings the open editor to the front.</summary>
    public static void Focus()
    {
        if(Current is not {} window)return;
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    /// <summary>
    /// After a click in the main view that the open editor asked for (a hole's position, a pattern's direction): the editor comes to the front
    /// with the keyboard, and not on the button that asked for the click, whose own key Enter is (2026-12-06).
    /// </summary>
    public static void FocusAfterPick()
    {
        if(Current is not {} window)return;
        Focus();
        if(window.FocusManager?.GetFocusedElement() is Button)window.Focus();
    }
    /// <summary>Closes the open editor as its Close button would, with its questions; false when it stays open.</summary>
    public static async Task<bool> CloseAsync()
    {
        if(Current is not {} window)return true;
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnClosed(object? sender,EventArgs e)=>closed.TrySetResult();
        window.Closed+=OnClosed;
        try
        {
            if(ClosePrompt.Of(window) is {} prompt){if(!await prompt.TryCloseAsync())return false;}
            else window.Close();
            // Editors that let go of a preview or a native view first close a moment later.
            return await Task.WhenAny(closed.Task,Task.Delay(TimeSpan.FromSeconds(30)))==closed.Task;
        }
        finally{window.Closed-=OnClosed;}
    }
}

/// <summary>The open editor for the main window's view model.</summary>
public sealed class EditorWindowService : IEditorWindows
{
    public void Focus()=>EditorWindows.Focus();
    public Task<bool> CloseAsync()=>EditorWindows.CloseAsync();
}

/// <summary>Keeps an editor window inside the work area (1080 lines at 125 % leave about 830 device-independent pixels).</summary>
public static class WindowFit
{
    public const double Margin=32;
    public static (double Height,double MinHeight,double Top) Fit(double height,double minHeight,double top,Rect area,bool manual)
    {
        double available=Math.Max(200,area.Height-Margin);
        height=Math.Min(height,available);minHeight=Math.Min(minHeight,height);
        if(manual&&!double.IsNaN(top))top=Math.Max(area.Top,Math.Min(top,area.Bottom-height));
        return (height,minHeight,top);
    }
}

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
        var content=window.Content as Control;window.Content=null;
        var host=new DialogHost{HostedContent=content,SuspendsNativeViews=false};
        window.Content=host;
        DialogHosts.Register(identifier,host);
        window.Closed+=(_,_)=>DialogHosts.Unregister(identifier);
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
    public bool IsAsking=>asking;
    private void OnClosing(object? sender,WindowClosingEventArgs e)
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
        await Dispatcher.UIThread.InvokeAsync(window.Close,DispatcherPriority.Background);
        return true;
    }
}
