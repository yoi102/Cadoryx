using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Services.Dialogs;

/// <summary>
/// The recovery window in the main window's dialog host (Cadoryx.wpf/Services/Dialogs/RecoveryDialogService.cs). Asking for it again while it
/// is open does nothing; the call returns at once and the window stays until the user closes it.
/// </summary>
public sealed class RecoveryDialogService(IRecoveryStore store,DialogService dialogs,IServiceProvider services) : IRecoveryDialogService
{
    private Task? showing;
    public Task ShowAsync()
    {
        if(showing is {IsCompleted:false})return Task.CompletedTask;
        // The main window's view model restores; the main window is made before anything asks for recovery.
        var workspace=(MainWindowViewModel)services.GetRequiredService<MainWindow>().DataContext!;
        var recovery=new RecoveryDialog();
        var model=new RecoveryCenterViewModel(store,workspace.RestoreRecoveryAsync,async entries=>
        {
            // Asked inside the recovery window, which stays open behind the question and afterwards lists what is left.
            var confirmation=new ConfirmationDialog(Strings.RecoveryTitle,Question(entries),entries.Count==1?Strings.RecoveryDiscard:Strings.RecoveryDiscardAll);
            var result=await dialogs.ShowDialogAsync(confirmation,recovery.QuestionIdentifier);
            return result is string value&&value==ConfirmationDialogResult.Accept;
        });
        recovery.DataContext=model;
        showing=ShowCoreAsync(recovery);
        return Task.CompletedTask;
    }

    /// <summary>
    /// One document is named with its snapshot time: every crashed run leaves its own row, and the rows are often all named like the startup
    /// document ("Untitled 1").
    /// </summary>
    internal static string Question(IReadOnlyList<RecoveryEntry> entries)=>entries.Count==1
        ?string.Format(Strings.RecoveryDiscardQuestion,entries[0].Name,entries[0].CapturedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"))
        :string.Format(Strings.RecoveryDiscardAllQuestion,entries.Count);

    private async Task ShowCoreAsync(RecoveryDialog dialog)
    {
        try{await dialogs.ShowDialogAsync(dialog);}
        finally{showing=null;}
    }
}
