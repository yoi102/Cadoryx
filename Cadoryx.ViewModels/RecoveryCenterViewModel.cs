using System.Collections.ObjectModel;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>
/// The recovery window: one row per document an earlier Cadoryx run left unsaved. Discard removes the chosen row, Discard all every row,
/// each after one question that is given the rows it is about. When a restore or discard leaves no row, <see cref="Emptied"/> lets the
/// window close; rows that are left stay listed, so the user sees what the next start would offer again.
/// </summary>
public partial class RecoveryCenterViewModel(IRecoveryStore store, Func<RecoveryKey, Task<bool>> restore,
    Func<IReadOnlyList<RecoveryEntry>, Task<bool>> confirmDiscard) : ObservableObject
{
    public RecoveryCenterViewModel(IRecoveryStore store, Func<RecoveryKey, Task<bool>> restore,
        Func<IReadOnlyList<RecoveryEntry>, bool> confirmDiscard)
        : this(store, restore, entries => Task.FromResult(confirmDiscard(entries)))
    {
    }

    public ObservableCollection<RecoveryEntry> Entries { get; } = [];
    /// <summary>Raised when a restore or discard has left nothing to recover.</summary>
    public event EventHandler? Emptied;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand), nameof(DiscardCommand))]
    private RecoveryEntry? selectedEntry;
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand), nameof(RestoreCommand), nameof(DiscardCommand), nameof(DiscardAllCommand))]
    private bool isBusy;
    [ObservableProperty] private string status = "";
    private bool CanRefresh() => !IsBusy;
    private bool CanChoose() => !IsBusy && SelectedEntry is not null;
    private bool CanDiscardAll() => !IsBusy && Entries.Count > 0;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync()
    {
        IsBusy = true;
        try { await ReloadAsync(); }
        catch (Exception ex) { Status=CadMessageText.Of(ex); }
        finally { IsBusy = false; }
    }
    private async Task ReloadAsync()
    {
        var scan = await store.ScanAsync(); Entries.Clear();
        foreach (var entry in scan.Entries) Entries.Add(entry);
        SelectedEntry = Entries.FirstOrDefault();
        DiscardAllCommand.NotifyCanExecuteChanged();
        Status = string.Join(Environment.NewLine, scan.Diagnostics.Select(d => d.Message));
        if (Entries.Count == 0 && Status.Length == 0) Status = Strings.RecoveryEmpty;
    }
    [RelayCommand(CanExecute = nameof(CanChoose))]
    private async Task RestoreAsync()
    {
        if (SelectedEntry is not {} entry) return;
        IsBusy = true; bool emptied = false;
        try
        {
            if (await restore(entry.Key)) { await ReloadAsync(); Status = Strings.RecoveryOpened; emptied = Entries.Count == 0; }
            else Status = Strings.RecoveryRestoreFailed;
        }
        catch (Exception ex) { Status=CadMessageText.Of(ex); }
        finally { IsBusy = false; }
        if (emptied) Emptied?.Invoke(this, EventArgs.Empty);
    }
    [RelayCommand(CanExecute = nameof(CanChoose))]
    private Task DiscardAsync() => SelectedEntry is {} entry ? DiscardEntriesAsync([entry]) : Task.CompletedTask;
    /// <summary>
    /// Every listed document at once. Each crashed run leaves its own row (often all named like the startup document), so discarding them one by
    /// one took as many questions as rows.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDiscardAll))]
    private Task DiscardAllAsync() => DiscardEntriesAsync(Entries.ToArray());
    private async Task DiscardEntriesAsync(IReadOnlyList<RecoveryEntry> entries)
    {
        if (entries.Count == 0 || !await confirmDiscard(entries)) return;
        IsBusy = true; bool emptied = false;
        try
        {
            // A row that cannot be removed (another Cadoryx opened it meanwhile) does not stop the others; its error is shown.
            var failures = new List<string>();
            foreach (var entry in entries)
            {
                try { await store.DiscardAsync(entry.Key); }
                catch (Exception ex) { failures.Add(CadMessageText.Of(ex)); }
            }
            await ReloadAsync();
            if (failures.Count > 0) Status = string.Join(Environment.NewLine, failures);
            // A row another Cadoryx holds is not listed while it holds it: the window stays open to say why it is not gone.
            emptied = Entries.Count == 0 && failures.Count == 0;
        }
        catch (Exception ex) { Status=CadMessageText.Of(ex); }
        finally { IsBusy = false; }
        if (emptied) Emptied?.Invoke(this, EventArgs.Empty);
    }
}
