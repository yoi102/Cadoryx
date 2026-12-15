using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Diagnostics;

internal sealed partial class ViewInput
{
    /// <summary>
    /// A dialog of the main window over the 3D view (2026-12-16, found by hand in the published application: the question about unsaved
    /// changes and the application settings could not be seen once a document was open). The view is a window of its own and would draw
    /// over the dialog, so it is hidden while the dialog is open; Avalonia keeps it in a holder window, and with the view's own window
    /// alone hidden that holder stayed on screen with the last picture, over the dialog. Here no native window of the main window may be
    /// left on screen over the dialog, and when it has closed the view is back where it was and draws the box.
    /// </summary>
    public async Task<string> DialogOverTheViewAsync()
    {
        await ResetAsync();
        var dialogs=window.FindControl<DialogHost>("RootDialogs")??throw new InvalidOperationException("The main window has no dialog host.");
        nint top=window.TryGetPlatformHandle()?.Handle??0;
        if(top==0)throw new InvalidOperationException("The main window has no native window.");
        nint view=Handle;
        if(!Native.IsWindowVisible(view)||!Native.GetWindowRect(view,out var place))throw new InvalidOperationException("The 3D view is not on screen before the dialog.");
        var before=Shot("dialog-before");
        var content=new Border{Width=420,Height=240,Child=new TextBlock{Text="Self-check: a dialog over the 3D view",Margin=new(24)}};
        Native.Rect card=default;
        var shown=dialogs.Show(content);
        try
        {
            await Until(()=>content.IsEffectivelyVisible&&content.Bounds.Width>0,()=>"The dialog did not come up.");
            await Settle(100);
            var origin=content.PointToScreen(default);double scale=window.RenderScaling;
            card=new(){Left=origin.X,Top=origin.Y,Right=origin.X+(int)Math.Round(content.Bounds.Width*scale),Bottom=origin.Y+(int)Math.Round(content.Bounds.Height*scale)};
            // The check says something only where the dialog lies over the place of the view.
            if(!Overlap(card,place))throw new InvalidOperationException($"The dialog ({Text(card)}) is not over the 3D view ({Text(place)}).");
            var shownCard=card;
            string[] Over()=>[..Descendants(top).Where(w=>Native.IsWindowVisible(w)&&Native.GetWindowRect(w,out var r)&&Overlap(r,shownCard)).Select(NativeName)];
            // Avalonia moves and hides the holder after its next layout.
            try{await Until(()=>Over().Length==0,()=>"",3000);}
            catch(InvalidOperationException){throw new InvalidOperationException($"With the dialog open at {Text(card)} these native windows are still on screen over it: {string.Join("; ",Over())}.");}
            if(Native.IsWindowVisible(view))throw new InvalidOperationException("The 3D view's own window is still shown under the dialog.");
        }
        finally{dialogs.Close();await shown;}
        await Until(()=>Native.IsWindowVisible(view),()=>"The 3D view did not come back when the dialog closed.");
        await Settle(300);
        if(!Native.GetWindowRect(view,out var back)||Text(back)!=Text(place))throw new InvalidOperationException($"After the dialog the 3D view is at {Text(back)}; it was at {Text(place)}.");
        int changed=Different(before,Shot("dialog-after"));
        return $"dialog open: no native window over its card ({Text(card)}, over the 3D view at {Text(place)}); closed: the view is back in its place, {changed} pixels differ";
    }

    private static bool Overlap(Native.Rect a,Native.Rect b)=>a.Left<b.Right&&b.Left<a.Right&&a.Top<b.Bottom&&b.Top<a.Bottom;
    private static string Text(Native.Rect r)=>$"{r.Left},{r.Top} {r.Right-r.Left}x{r.Bottom-r.Top}";
    private static string NativeName(nint native)
    {
        var name=new char[128];int length=Native.GetClassNameW(native,name,name.Length);
        return (length>0?new string(name,0,length):"window")+(Native.GetWindowRect(native,out var r)?" at "+Text(r):"");
    }
    /// <summary>Every native window inside <paramref name="parent"/>, children before their own children.</summary>
    private static IEnumerable<nint> Descendants(nint parent)
    {
        const uint Child=5,Next=2;
        for(nint child=Native.GetWindow(parent,Child);child!=0;child=Native.GetWindow(child,Next))
        {
            yield return child;
            foreach(nint deeper in Descendants(child))yield return deeper;
        }
    }

    private static partial class Native
    {
        [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)] public static partial bool IsWindowVisible(nint window);
        [LibraryImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)] public static partial bool GetWindowRect(nint window,out Rect rect);
        [LibraryImport("user32.dll")] public static partial nint GetWindow(nint window,uint relation);
        [LibraryImport("user32.dll",StringMarshalling=StringMarshalling.Utf16)] public static partial int GetClassNameW(nint window,[Out] char[] name,int length);
    }
}
