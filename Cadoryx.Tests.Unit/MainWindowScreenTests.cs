using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05: the 3D view takes the whole window, the window takes the whole screen. The view model has the two states;
/// the window carries them out. Neither is saved: the program starts as a window with its ribbon and panels.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    [Fact]
    public async Task TheViewAndTheWindowAreMaximizedAndRestoredEachOnItsOwn()
    {
        await using var f=new Fixture();
        var main=f.Main;var changed=new List<string>();main.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);
        Assert.False(main.IsViewMaximized);Assert.False(main.IsFullScreen);

        // Without a document too: the start page may take the window as well.
        main.ToggleViewMaximizedCommand.Execute(null);
        Assert.True(main.IsViewMaximized);Assert.False(main.IsFullScreen);
        Assert.Equal(Strings.ViewMaximizedStatus,main.StatusText);Assert.Contains(nameof(main.IsViewMaximized),changed);
        // The status tells the key that brings the ribbon back, which is not in view now.
        Assert.Contains("F11",Strings.ViewMaximizedStatus);

        changed.Clear();main.ToggleFullScreenCommand.Execute(null);
        Assert.True(main.IsFullScreen);Assert.True(main.IsViewMaximized);
        Assert.Equal(Strings.FullScreenOnStatus,main.StatusText);Assert.Contains(nameof(main.IsFullScreen),changed);Assert.DoesNotContain(nameof(main.IsViewMaximized),changed);
        Assert.Contains("Alt+F11",Strings.FullScreenOnStatus);

        main.ToggleViewMaximizedCommand.Execute(null);
        Assert.False(main.IsViewMaximized);Assert.True(main.IsFullScreen);Assert.Equal(Strings.ViewRestoredStatus,main.StatusText);
        main.ToggleFullScreenCommand.Execute(null);
        Assert.False(main.IsFullScreen);Assert.Equal(Strings.FullScreenOffStatus,main.StatusText);

        // With a document open the same; opening one does not leave the mode.
        main.ToggleViewMaximizedCommand.Execute(null);await New(main);
        Assert.True(main.IsViewMaximized);Assert.NotNull(main.ActiveDocument);
        main.ToggleViewMaximizedCommand.Execute(null);Assert.False(main.IsViewMaximized);

        // Neither is a setting: nothing of them is in what is saved.
        var saved=System.Text.Json.JsonSerializer.Serialize(main.ApplicationSettings);
        Assert.DoesNotContain("Maximized",saved,StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain("FullScreen",saved,StringComparison.OrdinalIgnoreCase);
    }
}
