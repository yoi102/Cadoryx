using System.Windows;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.wpf.Controls;

namespace Cadoryx.wpf.Views;

/// <summary>
/// The one way editor windows are opened. They are modeless and owned by the main window, so its viewport stays live: the user turns, zooms
/// and pans the model, uses the view cube, the standard views, display modes, section and measure review and selection while the editor
/// draws its preview there. The main window refuses everything that would change the document meanwhile (see MainWindowViewModel).
/// </summary>
public static class EditorWindows
{
    /// <summary>The space kept between the editor and the edge of the main window.</summary>
    public const double Margin=8;
    /// <summary>The share of the main window's width an editor may cover, unless its least width needs more (2026-12-01).</summary>
    public const double MainShare=0.5;
    /// <summary>The open editor window; there is at most one.</summary>
    public static Window? Current {get;private set;}
    /// <summary>Shows <paramref name="window"/> beside the viewport and completes when it has closed.</summary>
    public static Task ShowAsync(Window window)
    {
        var owner=Application.Current?.MainWindow;
        if(owner is not null&&!ReferenceEquals(owner,window)&&PresentationSource.FromVisual(owner) is not null)window.Owner=owner;
        Place(window,window.Owner);
        var closed=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed+=(_,_)=>{if(ReferenceEquals(Current,window))Current=null;closed.TrySetResult();};
        Current=window;
        try{window.Show();}
        catch{if(ReferenceEquals(Current,window))Current=null;throw;}
        return closed.Task;
    }
    /// <summary>
    /// Docks the window beside the viewport: at the left edge of the main window, over the model tree (which waits while an editor is open),
    /// centred on the main window's height, and kept inside the work area as <see cref="WindowFit"/> does. It covers at most half the main
    /// window (<see cref="MainShare"/>) unless its least width needs more, so the view where the preview is drawn stays in sight beside it.
    /// </summary>
    public static void Place(Window window,Window? owner)
    {
        var area=SystemParameters.WorkArea;var frame=owner is null?area:Frame(owner);
        var (height,minHeight,_)=WindowFit.Fit(window.Height,window.MinHeight,double.NaN,area,false);
        double widest=owner is null?area.Width:Math.Max(Math.Min(window.MinWidth,area.Width),frame.Width*MainShare);
        double width=Math.Min(Math.Min(double.IsNaN(window.Width)?window.MinWidth:window.Width,widest),area.Width);
        window.MinHeight=minHeight;window.Height=height;window.MinWidth=Math.Min(window.MinWidth,width);window.Width=width;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        window.Left=Math.Clamp(frame.Left+Margin,area.Left,Math.Max(area.Left,area.Right-width));
        window.Top=Math.Clamp(frame.Top+(frame.Height-height)/2,area.Top,Math.Max(area.Top,area.Bottom-height));
    }
    /// <summary>Where the main window is on the screen, in device-independent units; a maximized window reports its restore bounds in Left and Top.</summary>
    private static Rect Frame(Window owner)
    {
        if(PresentationSource.FromVisual(owner) is not {CompositionTarget:{} target})return new(owner.Left,owner.Top,owner.ActualWidth,owner.ActualHeight);
        var origin=target.TransformFromDevice.Transform(owner.PointToScreen(new Point(0,0)));
        return new(origin.X,origin.Y,owner.ActualWidth,owner.ActualHeight);
    }
    /// <summary>Brings the open editor to the front.</summary>
    public static void Focus()
    {
        if(Current is not {} window)return;
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        window.Activate();
    }
    /// <summary>
    /// After a click in the main view that the open editor asked for (a hole's position, a pattern's direction): the editor comes to
    /// the front with the keyboard, and not on the button that asked for the click, whose own key Enter is. Enter then keeps the
    /// editor's preview, and Esc gives the editor up (2026-12-06).
    /// </summary>
    public static void FocusAfterPick()
    {
        if(Current is not {} window)return;
        Focus();
        if(System.Windows.Input.FocusManager.GetFocusedElement(window) is System.Windows.Controls.Primitives.ButtonBase)
        {
            System.Windows.Input.FocusManager.SetFocusedElement(window,null);
            window.Focus();
        }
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
public sealed class EditorWindowService:IEditorWindows
{
    public void Focus()=>EditorWindows.Focus();
    public Task<bool> CloseAsync()=>EditorWindows.CloseAsync();
}
