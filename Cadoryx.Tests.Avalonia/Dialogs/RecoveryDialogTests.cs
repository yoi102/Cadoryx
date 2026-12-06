using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.Ava.Views.Dialogs;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Dialogs;

/// <summary>
/// The recovery window at start (WPF: RecoveryWindowTests, 2026-12-03: after "Discard snapshots" and a new start the recovery window came
/// back; its question had replaced it in the main window's dialog host, so the rows left over showed up again at the next start).
/// </summary>
[Collection(DialogsCollection.Name)]
public sealed class RecoveryDialogTests
{
    private static string RecoveryFolder=>Path.Combine(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"recovery");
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
    private static RecoveryDialog? RecoveryWindow()=>DialogHosts.Root?.CurrentContent as RecoveryDialog;
    /// <summary>The discard question, wherever it is shown: in the main window's host or in the recovery window's own.</summary>
    private static ConfirmationDialog? Question(RecoveryDialog window)=>
        DialogHosts.Root?.CurrentContent as ConfirmationDialog??window.QuestionHost.CurrentContent as ConfirmationDialog;

    [AvaloniaFact]
    public async Task DiscardingOneDocumentKeepsTheRecoveryWindowOpenWithTheRest()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                await Crashed(services,3);
                await main.CheckForRecoveryAsync();
                await Ui.Until(()=>RecoveryWindow()?.DataContext is RecoveryCenterViewModel{Entries.Count:3,IsBusy:false});
                var dialog=RecoveryWindow()!;var center=(RecoveryCenterViewModel)dialog.DataContext!;Ui.Settle(window);
                Assert.Equal(3,dialog.EntriesGrid.ItemsSource!.Cast<object>().Count());
                // Asking again while it is open shows no second window.
                await main.CheckForRecoveryAsync();Ui.Settle(window);Assert.Same(dialog,RecoveryWindow());
                center.SelectedEntry=center.Entries[1];var chosen=center.Entries[1].Key;Ui.Settle(window);
                Ui.Click(dialog.DiscardButton);
                await Ui.Until(()=>Question(dialog) is not null);
                Assert.Same(dialog,RecoveryWindow());
                var question=Question(dialog)!;
                Assert.Contains(center.Entries[1].CapturedAt.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss"),question.FindControl<TextBlock>("MessageText")!.Text);
                Assert.Equal(Strings.RecoveryDiscard,question.FindControl<Button>("AcceptButton")!.Content);
                // The list waits under the question.
                Assert.False(dialog.DiscardButton.IsEffectivelyEnabled);
                Ui.Click(question.FindControl<Button>("AcceptButton")!);
                await Ui.Until(()=>center.Entries.Count==2&&!center.IsBusy&&Question(dialog) is null,()=>$"{center.Entries.Count} rows, {center.Status}");
                Assert.Same(dialog,RecoveryWindow());
                Assert.DoesNotContain(center.Entries,e=>e.Key==chosen);
                // "Later" still closes the recovery window; the two rows not discarded are offered again at the next start.
                Ui.Click(dialog.LaterButton);
                await Ui.Until(()=>RecoveryWindow() is null);
                // The window's question host is let go with it.
                Assert.Null(DialogHosts.Get(dialog.QuestionIdentifier));
                using var restarted=new CadRecoveryStore(RecoveryFolder,services.GetRequiredService<IDocumentStorage>());
                Assert.Equal(2,(await restarted.ScanAsync()).Entries.Count);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>Discard all asks once, in the recovery window (Cancel keeps everything), then removes every row and closes the window.</summary>
    [AvaloniaFact]
    public async Task DiscardAllAsksOnceThenClosesTheRecoveryWindowWithNothingLeft()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Ui.Enlarge(window);
                await Crashed(services,4);
                // File > Recovery opens the same window.
                await main.OpenRecoveryCommand.ExecuteAsync(null);
                await Ui.Until(()=>RecoveryWindow()?.DataContext is RecoveryCenterViewModel{Entries.Count:4,IsBusy:false});
                var dialog=RecoveryWindow()!;var center=(RecoveryCenterViewModel)dialog.DataContext!;Ui.Settle(window);
                Ui.Click(dialog.DiscardAllButton);
                await Ui.Until(()=>Question(dialog) is not null);
                var question=Question(dialog)!;Assert.Same(dialog,RecoveryWindow());
                Assert.Contains("4",question.FindControl<TextBlock>("MessageText")!.Text);
                Assert.Equal(Strings.RecoveryDiscardAll,question.FindControl<Button>("AcceptButton")!.Content);
                Ui.Click(Ui.Logical<Button>(question).Single(b=>b.IsCancel));
                await Ui.Until(()=>Question(dialog) is null);
                Assert.Same(dialog,RecoveryWindow());Assert.Equal(4,center.Entries.Count);
                Ui.Click(dialog.DiscardAllButton);
                await Ui.Until(()=>Question(dialog) is not null);
                Ui.Click(Question(dialog)!.FindControl<Button>("AcceptButton")!);
                await Ui.Until(()=>RecoveryWindow() is null,()=>$"{center.Entries.Count} rows, {center.Status}");
                Assert.Empty(center.Entries);
                using var restarted=new CadRecoveryStore(RecoveryFolder,services.GetRequiredService<IDocumentStorage>());
                Assert.Empty((await restarted.ScanAsync()).Entries);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
