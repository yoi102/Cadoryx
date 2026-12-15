using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Cadoryx.ViewModels.Services.Platform;
using MaterialDesignThemes.Wpf;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The dialogs of the main window and the 3D view (2026-12-16). The view is a native window in front of what the main window draws. Avalonia's
/// dialogs are drawn by the main window and the view's holder window was left on screen over them (Cadoryx.Avalonia: SelfCheck.ViewportDialog);
/// here the dialogs are in a popup window of their own, which has to lie in front of the view.
/// </summary>
public sealed partial class EditorWindowTests
{
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] private struct NativeBounds
    {
        public int Left,Top,Right,Bottom;
        public readonly bool Holds(NativePoint p)=>p.X>=Left&&p.X<Right&&p.Y>=Top&&p.Y<Bottom;
        public override readonly string ToString()=>$"{Left},{Top} {Right-Left}x{Bottom-Top}";
    }
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window,out NativeBounds bounds);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassNameW(nint window,StringBuilder name,int length);
    private static NativeBounds BoundsOf(nint window){Assert.True(GetWindowRect(window,out var bounds));return bounds;}

    [ViewportFact]
    public Task ADialogOfTheMainWindowLiesInFrontOfTheThreeDView()=>InMainWindow(_=>{},async (window,_,_)=>
    {
        var view=(await Ready(window)).Handle;var place=BoundsOf(view);
        var middle=new NativePoint{X=(place.Left+place.Right)/2,Y=(place.Top+place.Bottom)/2};
        Assert.Equal(view,WindowFromPoint(middle));
        var card=new Border{Width=420,Height=240,Child=new TextBlock{Text="A dialog over the 3D view"}};
        var shown=DialogHost.Show(card,ViewServiceIdentifiers.RootDialogHost);
        try
        {
            await Until(()=>card is {IsLoaded:true,IsVisible:true,ActualWidth:>0},()=>"The dialog did not come up.");
            // The dialog opens with an animation that scales it up.
            await HiddenDesktop.Settle(600);
            var own=((HwndSource)PresentationSource.FromVisual(card)).Handle;
            for(int row=1;row<4;row++)for(int column=1;column<4;column++)
            {
                var at=card.PointToScreen(new(card.ActualWidth*column/4,card.ActualHeight*row/4));var point=new NativePoint{X=(int)at.X,Y=(int)at.Y};
                // The check says something only where the dialog lies over the place of the view.
                Assert.True(place.Holds(point),$"The dialog's point {point.X},{point.Y} is not over the 3D view ({place}).");
                var front=WindowFromPoint(point);var name=new StringBuilder(128);GetClassNameW(front,name,name.Capacity);
                Assert.True(front==own,$"At {point.X},{point.Y} on the dialog the window in front is {name} at {BoundsOf(front)}, not the dialog's own.");
            }
        }
        finally{DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost)?.Close();await shown;}
        await Until(()=>WindowFromPoint(middle)==view,()=>"The 3D view did not come back when the dialog closed.");
        Assert.Equal(place.ToString(),BoundsOf(view).ToString());
    });
}
