using Cadoryx.Editor;

namespace Cadoryx.ViewModels;

/// <summary>
/// Writes recovery checkpoints of open documents every 30 seconds and triggers autosave on the configured interval.
/// Shared by both WPF and Avalonia interfaces using <see cref="PeriodicTimer"/> and <see cref="ISessionDispatcher"/>.
/// </summary>
public sealed class RecoveryHost(DocumentRecoveryService recovery, ISessionDispatcher dispatcher) : IDisposable
{
    private readonly CancellationTokenSource lifetime = new();
    private PeriodicTimer? timer;
    private MainWindowViewModel? workspace;
    private Task loop = Task.CompletedTask;
    private DateTime lastAutoSave = DateTime.UtcNow;
    private bool started;
    private bool disposed;

    public void Start(MainWindowViewModel workspace)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        if (disposed || started) return;
        started = true;
        this.workspace = workspace;
        recovery.Failed += OnFailure;
        timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        loop = RunLoopAsync(timer, lifetime.Token);
    }

    private void OnFailure(object? sender, Exception ex)
    {
        if (disposed) return;
        _ = dispatcher.InvokeAsync(() => workspace?.ReportRecoveryFailure(ex));
    }

    private async Task RunLoopAsync(PeriodicTimer activeTimer, CancellationToken cancellationToken)
    {
        try
        {
            while (await activeTimer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                await CheckpointAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
    }

    private async Task CheckpointAsync(CancellationToken cancellationToken)
    {
        try
        {
            await recovery.CheckpointAllAsync(cancellationToken).ConfigureAwait(false);
            await AutoSaveAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!disposed)
                _ = dispatcher.InvokeAsync(() => workspace?.ReportRecoveryFailure(ex));
        }
    }

    // With an interval set in the settings, documents that have a file are saved once it has passed since the last save;
    // a check that could not save now (an editor is open, another operation runs) tries again on the next tick.
    private async Task AutoSaveAsync(CancellationToken cancellationToken)
    {
        if (workspace is null) return;
        var minutes = workspace.AutoSaveMinutes;
        if (minutes <= 0) { lastAutoSave = DateTime.UtcNow; return; }
        if (cancellationToken.IsCancellationRequested || DateTime.UtcNow - lastAutoSave < TimeSpan.FromMinutes(minutes)) return;
        Task<int?>? saveTask = null;
        await dispatcher.InvokeAsync(() => saveTask = workspace.AutoSaveAsync()).ConfigureAwait(false);
        if (saveTask is not null && await saveTask.ConfigureAwait(false) is not null)
            lastAutoSave = DateTime.UtcNow;
    }

    public async Task StopAsync()
    {
        if (!disposed) lifetime.Cancel();
        timer?.Dispose();
        try { await loop.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        await recovery.DrainAsync().ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (started) recovery.Failed -= OnFailure;
        lifetime.Cancel();
        timer?.Dispose();
        lifetime.Dispose();
    }
}
