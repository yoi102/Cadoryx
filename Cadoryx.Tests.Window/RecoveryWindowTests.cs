using System.Windows.Controls;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.wpf.Services.Application;
using Cadoryx.wpf.Views.Dialogs;
using MaterialDesignThemes.Wpf;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// The recovery window at start (2026-12-03, user: after "Discard snapshots" and a new start the recovery window came back). The recovery
/// folder of the user held 27 crashed runs, nearly all named "Untitled 1"; Discard removed only the chosen row, and its question replaced the
/// recovery window in the main window's dialog host, so the window was gone and the rows left over showed up again at the next start.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static string RecoveryFolder=>Path.Combine(UserData.Local,"Recovery");
    /// <summary>Runs that ended without closing their documents (a crash), each with one document named like the startup document.</summary>
    private static async Task Crashed(IServiceProvider provider,int runs)
    {
        var storage=provider.GetRequiredService<IDocumentStorage>();var assets=new MemoryAssetStore();
        for(int i=0;i<runs;i++)
        {
            using var crashed=new CadRecoveryStore(RecoveryFolder,storage);
            await crashed.WriteAsync(Guid.NewGuid(),DocumentSnapshot.Create("Untitled 1"),assets,null);
        }
    }
    private static RecoveryDialog? RecoveryWindow()=>DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost)?.Content as RecoveryDialog;
    /// <summary>The discard question, wherever it is shown: in the main window's host (before the fix) or in a host inside the recovery window.</summary>
    private static ConfirmationDialog? RecoveryQuestion(RecoveryDialog window)=>
        DialogHost.GetDialogSession(ViewServiceIdentifiers.RootDialogHost)?.Content as ConfirmationDialog??
        Tree(window).OfType<DialogHost>().Select(h=>h.CurrentSession?.Content).OfType<ConfirmationDialog>().FirstOrDefault();
    private static Button CommandButton(RecoveryDialog window,System.Windows.Input.ICommand command)=>
        Tree(window).OfType<Button>().Single(b=>ReferenceEquals(b.Command,command));

    [ViewportFact]
    public Task DiscardingOneDocumentKeepsTheRecoveryWindowOpenWithTheRest()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        await Crashed(provider,3);
        await main.CheckForRecoveryAsync();
        await Until(()=>RecoveryWindow()?.DataContext is RecoveryCenterViewModel{Entries.Count:3,IsBusy:false});
        var dialog=RecoveryWindow()!;var center=(RecoveryCenterViewModel)dialog.DataContext;
        center.SelectedEntry=center.Entries[1];var chosen=center.Entries[1].Key;
        await Press(CommandButton(dialog,center.DiscardCommand));
        await Until(()=>RecoveryQuestion(dialog) is not null);
        Assert.Same(dialog,RecoveryWindow());
        await Press((Button)RecoveryQuestion(dialog)!.FindName("AcceptButton"));
        await Until(()=>center.Entries.Count==2&&!center.IsBusy&&RecoveryQuestion(dialog) is null,()=>$"{center.Entries.Count} rows, {center.Status}");
        Assert.Same(dialog,RecoveryWindow());
        Assert.DoesNotContain(center.Entries,e=>e.Key==chosen);
        // "Later" still closes the recovery window; the two rows not discarded are offered again at the next start.
        await Press(CommandButton(dialog,DialogHost.CloseDialogCommand));
        await Until(()=>RecoveryWindow() is null);
        using var restarted=new CadRecoveryStore(RecoveryFolder,provider.GetRequiredService<IDocumentStorage>());
        Assert.Equal(2,(await restarted.ScanAsync()).Entries.Count);
    });

    /// <summary>Discard all asks once, in the recovery window (Cancel keeps everything), then removes every row and closes the window.</summary>
    [ViewportFact]
    public Task DiscardAllAsksOnceThenClosesTheRecoveryWindowWithNothingLeft()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        await Crashed(provider,4);
        await main.CheckForRecoveryAsync();
        await Until(()=>RecoveryWindow()?.DataContext is RecoveryCenterViewModel{Entries.Count:4,IsBusy:false});
        var dialog=RecoveryWindow()!;var center=(RecoveryCenterViewModel)dialog.DataContext;
        var discardAll=(Button)dialog.FindName("DiscardAllButton");
        await Press(discardAll);
        await Until(()=>RecoveryQuestion(dialog) is not null);
        var question=RecoveryQuestion(dialog)!;Assert.Same(dialog,RecoveryWindow());
        Assert.Contains("4",((TextBlock)question.FindName("MessageText")).Text);
        Assert.Equal(Cadoryx.Lang.Strings.Strings.RecoveryDiscardAll,((Button)question.FindName("AcceptButton")).Content);
        await Press(Tree(question).OfType<Button>().Single(b=>b.IsCancel));
        await Until(()=>RecoveryQuestion(dialog) is null);
        Assert.Same(dialog,RecoveryWindow());Assert.Equal(4,center.Entries.Count);
        await Press(discardAll);
        await Until(()=>RecoveryQuestion(dialog) is not null);
        await Press((Button)RecoveryQuestion(dialog)!.FindName("AcceptButton"));
        await Until(()=>RecoveryWindow() is null,()=>$"{center.Entries.Count} rows, {center.Status}");
        Assert.Empty(center.Entries);
        using var restarted=new CadRecoveryStore(RecoveryFolder,provider.GetRequiredService<IDocumentStorage>());
        Assert.Empty((await restarted.ScanAsync()).Entries);
    });

    /// <summary>The startup document is new and empty: unsaved, but nothing in it is written for recovery, so a crash leaves nothing to offer.</summary>
    [ViewportFact]
    public Task TheEmptyStartupDocumentIsNotWrittenForRecovery()=>InMainWindow(_=>{},async (window,main,provider)=>
    {
        var startup=Assert.Single(main.Documents);Assert.True(startup.Session.IsDirty);
        await provider.GetRequiredService<DocumentRecoveryService>().CheckpointAllAsync();
        var running=(CadRecoveryStore)provider.GetRequiredService<IRecoveryStore>();
        Assert.False(Directory.Exists(Path.Combine(RecoveryFolder,running.RunId.ToString("N"))),"The empty startup document was written for recovery.");
    });
}
