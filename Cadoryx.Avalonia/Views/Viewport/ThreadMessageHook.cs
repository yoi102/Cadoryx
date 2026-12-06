using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Cadoryx.Ava.Views.Viewport;

/// <summary>
/// The messages of the UI thread before any window gets them: WPF's ComponentDispatcher.ThreadPreprocessMessage, which Avalonia has not.
/// A thread hook (WH_GETMESSAGE) sees every message the thread takes from its queue; a handler that returns true takes the message, which
/// then reaches no window (it becomes WM_NULL). The radial menu takes the wheel this way while it is open, whichever window of the
/// application the wheel was sent to.
/// </summary>
internal static unsafe partial class ThreadMessageHook
{
    private static readonly List<Func<uint,nuint,bool>> Handlers=[];
    private static nint hook;
    private static int threadId;
    /// <summary>Adds a handler of the calling (UI) thread's messages: the message and its wParam; true takes the message.</summary>
    public static void Add(Func<uint,nuint,bool> handler)
    {
        Handlers.Add(handler);
        if(hook!=0)return;
        threadId=GetCurrentThreadId();
        hook=SetWindowsHookExW(3,(nint)(delegate* unmanaged<int,nuint,nint,nint>)&Procedure,0,threadId); // WH_GETMESSAGE
        if(hook==0){Handlers.Remove(handler);throw new Win32Exception(Marshal.GetLastPInvokeError());}
    }
    public static void Remove(Func<uint,nuint,bool> handler)
    {
        Handlers.Remove(handler);
        if(Handlers.Count==0&&hook!=0){UnhookWindowsHookEx(hook);hook=0;}
    }
    /// <summary>Whether the hook is on (a handler is registered).</summary>
    internal static bool IsInstalled=>hook!=0;
    [StructLayout(LayoutKind.Sequential)]
    private struct Message{public nint Window;public uint Id;public nuint WParam;public nint LParam;public uint Time;public int X,Y;}
    [UnmanagedCallersOnly]
    private static nint Procedure(int code,nuint w,nint l)
    {
        // Only messages taken from the queue (PM_REMOVE), not those a PeekMessage only looks at.
        if(code>=0&&w==1&&l!=0&&GetCurrentThreadId()==threadId)
        {
            var message=(Message*)l;
            try
            {
                foreach(var handler in Handlers.ToArray())
                    if(handler(message->Id,message->WParam)){message->Id=0;break;}
            }
            catch(Exception error){System.Diagnostics.Trace.TraceError(error.ToString());}
        }
        return CallNextHookEx(0,code,w,l);
    }
    [LibraryImport("user32.dll",SetLastError=true)]private static partial nint SetWindowsHookExW(int hookId,nint procedure,nint module,int threadId);
    [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static partial bool UnhookWindowsHookEx(nint hook);
    [LibraryImport("user32.dll")]private static partial nint CallNextHookEx(nint hook,int code,nuint w,nint l);
    [LibraryImport("kernel32.dll")]private static partial int GetCurrentThreadId();
}
