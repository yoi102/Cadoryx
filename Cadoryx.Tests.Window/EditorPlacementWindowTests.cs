using System.Windows;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// An editor opens docked at the left of the main window and covers at most half of it, unless its least width needs more, so the view where
/// its preview is drawn stays in sight beside it (2026-12-01).
/// </summary>
public sealed partial class EditorWindowTests
{
    [Fact]
    public Task AnEditorCoversAtMostHalfTheMainWindowUnlessItsLeastWidthNeedsMore()=>desktop.Run(async ()=>
    {
        var area=SystemParameters.WorkArea;
        var owner=new Window{WindowStartupLocation=WindowStartupLocation.Manual,Left=area.Left,Top=area.Top,Width=Math.Min(1400,area.Width),Height=Math.Min(800,area.Height),ShowActivated=false};
        owner.Show();
        try
        {
            await HiddenDesktop.Settle(50);
            double Placed(double width,double least){var editor=new Window{Width=width,MinWidth=least,Height=500};EditorWindows.Place(editor,owner);return editor.Width;}
            double half=owner.ActualWidth*EditorWindows.MainShare;
            Assert.Equal(Math.Min(half,area.Width),Placed(1320,500),1);
            // A least width larger than half the main window wins; a narrow editor keeps its own width.
            Assert.Equal(Math.Min(half+100,area.Width),Placed(1320,half+100),1);
            Assert.Equal(Math.Min(half-100,area.Width),Placed(half-100,300),1);
            // Without a main window only the work area limits it.
            var alone=new Window{Width=area.Width+500,MinWidth=300,Height=500};EditorWindows.Place(alone,null);Assert.Equal(area.Width,alone.Width,1);
        }
        finally{owner.Close();}
    });
}
