using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-05, from the second look at FreeCAD and Blender (docs 9.18): the 3D view takes the whole window (FreeCAD's "Fullscreen
/// view" on F11, Blender's "Toggle Maximize Area" on Ctrl+Space), and the window takes the whole screen (FreeCAD's "Fullscreen" on
/// Alt+F11). The window carries both out; neither is saved, and the program starts with neither.
/// </summary>
public partial class MainWindowViewModel
{
    private bool isViewMaximized,isFullScreen;

    /// <summary>The ribbon and the side panels are put away and the 3D view has their room; the status bar stays and says how to get back.</summary>
    public bool IsViewMaximized
    {
        get=>isViewMaximized;
        private set{if(SetProperty(ref isViewMaximized,value))StatusText=value?Strings.ViewMaximizedStatus:Strings.ViewRestoredStatus;}
    }

    /// <summary>The window covers the screen, without its title bar.</summary>
    public bool IsFullScreen
    {
        get=>isFullScreen;
        private set{if(SetProperty(ref isFullScreen,value))StatusText=value?Strings.FullScreenOnStatus:Strings.FullScreenOffStatus;}
    }

    [RelayCommand] private void ToggleViewMaximized()=>IsViewMaximized=!IsViewMaximized;
    [RelayCommand] private void ToggleFullScreen()=>IsFullScreen=!IsFullScreen;
}
