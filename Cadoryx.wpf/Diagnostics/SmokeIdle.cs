using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Threading;

namespace Cadoryx.wpf.Diagnostics;

/// <summary>
/// The smoke runs wait for the interface to become idle before each check. Unbounded, a dispatcher that never reached
/// ApplicationIdle stopped a run silently until the outer 180 s limit (2026-11-27, once, in the drawing command step).
/// Bounded, the run fails at once with the place it was waiting; the stage is added by the runner's own failure text.
/// </summary>
internal static class SmokeIdle
{
    public static TimeSpan Limit {get;set;}=TimeSpan.FromSeconds(30);

    /// <summary>Waits for ApplicationIdle at the calling line, with an optional note such as the command being run.</summary>
    public static Task Wait(string? context=null,[CallerFilePath] string file="",[CallerLineNumber] int line=0)=>WaitAt(file,line,context);

    /// <summary>For the runners' own Idle() helpers, which pass on where they were called from.</summary>
    public static async Task WaitAt(string file,int line,string? context=null)
    {
        var operation=Application.Current.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        // The timer's continuation runs at normal priority, so it fires even while higher-priority work keeps the queue busy.
        if(await Task.WhenAny(operation.Task,Task.Delay(Limit))!=operation.Task)
        {
            operation.Abort();
            throw new TimeoutException($"The interface did not become idle within {Limit.TotalSeconds:0} s at {Path.GetFileName(file)}:{line}"+
                (context is {Length:>0}?" ("+context+")":"")+".");
        }
    }
}
