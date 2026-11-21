using CommunityToolkit.Mvvm.Input;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Notifications;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    /// <summary>File > Recent files; the application gives it a store at start-up.</summary>
    public RecentFiles Recent {get;}=new();

    /// <summary>Whether Open (and dropping the file on the window) can read <paramref name="path"/>.</summary>
    public static bool CanOpenExtension(string path)=>
        Path.GetExtension(path).ToLowerInvariant() is ".cadoryx" or ".step" or ".stp" or ".iges" or ".igs" or ".stl";

    [RelayCommand(CanExecute=nameof(CanOpenRecent))]
    private async Task OpenRecentAsync(RecentFile? file)
    {
        if(file is null||IsShuttingDown)return;
        if(!File.Exists(file.Path))
        {
            Recent.Remove(file.Path);
            var message=string.Format(Strings.RecentFileMissingFormat,file.Path);
            StatusText=message;log.Add(message,CadMessageLevel.Warning,"Open.RecentMissing");
            return;
        }
        await OpenPathAsync(file.Path);
    }
    private bool CanOpenRecent(RecentFile? file)=>CanOpenFile();

    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void SelectAll()=>ActiveDocument?.SelectAllBodies();

    /// <summary>Opens files dropped on the window, one after another; unsupported ones are reported and skipped.</summary>
    public async Task OpenDroppedAsync(IEnumerable<string> paths)
    {
        foreach(var path in paths)
        {
            if(IsShuttingDown)return;
            if(!CanOpenExtension(path))
            {
                var message=string.Format(Strings.CannotOpenFileTypeFormat,Path.GetFileName(path));
                StatusText=message;log.Add(message,CadMessageLevel.Warning,"Open.Unsupported");
                continue;
            }
            await OpenPathAsync(path);
        }
    }
}
