using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

/// <summary>
/// The self-check's "title-bar" step: the main window's own title bar (MainWindow.axaml) as Windows takes it, which the headless tests cannot
/// show (the headless platform does not extend a window into its decorations). The window is asked through its window procedure, as Windows
/// asks it, what is under points of the bar (WM_NCHITTEST): the free part and the title must be the caption, the File menu, the GitHub
/// button and the pin, theme and language buttons the window's content, and the caption buttons not the caption. A double click on the
/// caption (WM_NCLBUTTONDBLCLK with the caption's hit, what Windows sends then) must maximize the window and a second restore it; full
/// screen must cover the monitor without the bar and give the window back with it.
/// </summary>
internal static partial class TitleBarCheck
{
    private const uint WmNcHitTest=0x0084,WmNcLButtonDblClk=0x00A3;
    private const int HtClient=1,HtCaption=2,HtMinButton=8,HtMaxButton=9,HtClose=20;

    public static async Task<string> RunAsync()
    {
        var collection=new ServiceCollection();
        Services.AppComposition.ConfigureServices(collection);
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        var main=(MainWindowViewModel)window.DataContext!;
        var notes=new List<string>();
        try
        {
            window.ShowActivated=false;
            window.Show();
            for(int i=0;i<400&&(!window.IsVisible||window.TitleBar.Bounds.Width<=0);i++)await Task.Delay(25);
            await Task.Delay(200);
            if(!window.IsExtendedIntoWindowDecorations)throw new InvalidOperationException("Windows did not extend the main window into its decorations.");
            var handle=window.TryGetPlatformHandle()?.Handle??throw new InvalidOperationException("The main window has no window handle.");
            if(!window.TitleBar.IsVisible||window.TitleBar.Bounds.Height<29)throw new InvalidOperationException($"The title bar is {window.TitleBar.Bounds} (visible {window.TitleBar.IsVisible}).");

            // The window answers from the frame drawn last: before its first one everything is the caption, and a busy machine draws that one later
            // than the 200 ms above (2026-12-16).
            await Until(()=>HitTest(handle,window.FileMenu.PointToScreen(Centre(window.FileMenu)))==HtClient);

            // What is under the points of the bar.
            var bar=window.TitleBar;
            double middle=bar.Bounds.Height/2;
            var left=window.LeftWindowCommands;var right=window.RightWindowCommands;
            var leftEnd=left.TranslatePoint(new Point(left.Bounds.Width,0),bar)!.Value.X;
            var rightStart=right.TranslatePoint(new Point(0,0),bar)!.Value.X;
            if(rightStart-leftEnd<100)throw new InvalidOperationException($"The free part of the title bar is {rightStart-leftEnd:0} px wide.");
            var problems=new List<string>();
            void Expect(string what,Visual over,Point at,Func<int,bool> expected,string wanted)
            {
                var hit=HitTest(handle,over.PointToScreen(at));
                notes.Add($"{what} {Name(hit)}");
                if(!expected(hit))problems.Add($"{what} is {Name(hit)}, not {wanted}");
            }
            Expect("free part",bar,new Point(leftEnd+20,middle),h=>h==HtCaption,"the caption");
            Expect("title",bar,new Point(bar.Bounds.Width/2,middle),h=>h==HtCaption,"the caption");
            Expect("between the commands and the caption buttons",bar,new Point(rightStart-20,middle),h=>h==HtCaption,"the caption");
            Expect("File menu",window.FileMenu,Centre(window.FileMenu),h=>h==HtClient,"the content");
            foreach(var command in left.Children.Concat(right.Children).OfType<Control>().Where(c=>c.IsVisible&&c.Bounds.Width>0))
                Expect(Describe(command),command,Centre(command),h=>h==HtClient,"the content");
            // The caption buttons at the right end of the bar (Fluent's are 45 px wide): theirs, or the content where Avalonia draws them,
            // never the caption.
            var rightEdge=bar.Bounds.Width;
            foreach(var (what,from) in new[]{("close button",22.0),("maximize button",68.0),("minimize button",114.0)})
                Expect(what,bar,new Point(rightEdge-from,middle),h=>h is HtClose or HtMaxButton or HtMinButton or HtClient,"a caption button");
            var commandsEnd=right.TranslatePoint(new Point(right.Bounds.Width,0),bar)!.Value.X;
            if(rightEdge-commandsEnd<3*45)problems.Add($"the pin, theme and language buttons end {rightEdge-commandsEnd:0} px before the window's right edge, over the caption buttons");
            if(problems.Count>0)throw new InvalidOperationException(string.Join("; ",problems));

            // A double click on the caption maximizes the window, a second one restores it.
            var caption=bar.PointToScreen(new Point(leftEnd+20,middle));
            if(window.WindowState!=WindowState.Normal)throw new InvalidOperationException($"The main window opened {window.WindowState}.");
            await DoubleClickCaptionAsync(handle,caption);
            if(!await Until(()=>IsZoomed(handle)&&window.WindowState==WindowState.Maximized))
                throw new InvalidOperationException($"A double click on the caption left the window {window.WindowState} (zoomed {IsZoomed(handle)}).");
            if(!bar.IsVisible)throw new InvalidOperationException("The maximized window has no title bar.");
            await DoubleClickCaptionAsync(handle,bar.PointToScreen(new Point(leftEnd+20,middle)));
            if(!await Until(()=>!IsZoomed(handle)&&window.WindowState==WindowState.Normal))
                throw new InvalidOperationException($"A second double click on the caption left the window {window.WindowState} (zoomed {IsZoomed(handle)}).");
            notes.Add("double click maximized and restored");

            // Full screen covers the monitor without the bar; leaving it gives the window and the bar back.
            main.ToggleFullScreenCommand.Execute(null);
            var monitor=MonitorOf(handle);
            if(!await Until(()=>window.WindowState==WindowState.FullScreen&&WindowRect(handle) is var r&&Covers(r,monitor)))
                throw new InvalidOperationException($"Full screen is {window.WindowState} at {Format(WindowRect(handle))}, the monitor at {Format(monitor)}.");
            if(bar.IsVisible)throw new InvalidOperationException("The title bar stays on the whole screen.");
            main.ToggleFullScreenCommand.Execute(null);
            if(!await Until(()=>window.WindowState==WindowState.Normal&&bar.IsVisible&&!Covers(WindowRect(handle),monitor)))
                throw new InvalidOperationException($"Leaving full screen left the window {window.WindowState} at {Format(WindowRect(handle))} (bar visible {bar.IsVisible}).");
            notes.Add($"full screen covered {Format(monitor)} and was left");
            return string.Join(", ",notes);
        }
        finally
        {
            window.CloseAfterSmoke();
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }

    private static Point Centre(Visual visual)=>new(visual.Bounds.Width/2,visual.Bounds.Height/2);
    private static string Describe(Control control)=>
        Avalonia.Automation.AutomationProperties.GetAutomationId(control) is {Length:>0} id?id:control.Name is {Length:>0} name?name:control.GetType().Name;
    private static string Name(int hit)=>hit switch
    {
        HtClient=>"HTCLIENT",HtCaption=>"HTCAPTION",HtMinButton=>"HTMINBUTTON",HtMaxButton=>"HTMAXBUTTON",HtClose=>"HTCLOSE",_=>$"hit {hit}",
    };
    private static nint LParam(PixelPoint point)=>(nint)(((point.Y&0xFFFF)<<16)|(point.X&0xFFFF));
    private static int HitTest(nint window,PixelPoint point)=>(int)SendMessageW(window,WmNcHitTest,0,LParam(point));
    /// <summary>What the window says is under a screen point (WM_NCHITTEST), by name: HTCLIENT, HTCAPTION, ... (the look steps ask it at each scale).</summary>
    internal static string HitAt(nint window,PixelPoint point)=>Name(HitTest(window,point));
    /// <summary>What Windows sends a window whose caption is double-clicked; the window's procedure passes it to the system's, which maximizes or restores.</summary>
    private static async Task DoubleClickCaptionAsync(nint window,PixelPoint point)
    {
        var hit=HitTest(window,point);
        if(hit!=HtCaption)throw new InvalidOperationException($"The point double-clicked is {Name(hit)}.");
        SendMessageW(window,WmNcLButtonDblClk,HtCaption,LParam(point));
        await Task.Delay(50);
    }
    private static async Task<bool> Until(Func<bool> condition)
    {
        for(int i=0;i<200;i++){if(condition())return true;await Task.Delay(25);}
        return condition();
    }
    private static bool Covers(Rect32 window,Rect32 monitor)=>
        window.Left<=monitor.Left&&window.Top<=monitor.Top&&window.Right>=monitor.Right&&window.Bottom>=monitor.Bottom;
    private static string Format(Rect32 r)=>$"({r.Left},{r.Top})-({r.Right},{r.Bottom})";
    private static Rect32 WindowRect(nint window)=>GetWindowRect(window,out var rect)?rect:default;
    private static Rect32 MonitorOf(nint window)
    {
        var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
        return GetMonitorInfoW(MonitorFromWindow(window,2),ref info)?info.Monitor:throw new InvalidOperationException("The window's monitor is unknown.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo {public int Size;public Rect32 Monitor,Work;public uint Flags;}

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint window,uint message,nint wParam,nint lParam);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsZoomed(nint window);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint window,out Rect32 rect);
    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window,uint flags);
    [LibraryImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint monitor,ref MonitorInfo info);
}
