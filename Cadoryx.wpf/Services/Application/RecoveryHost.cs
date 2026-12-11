using System.Windows.Threading;
using Cadoryx.Editor;
using Cadoryx.ViewModels;
namespace Cadoryx.wpf.Services.Application;

public sealed class RecoveryHost(DocumentRecoveryService recovery) : IDisposable
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource lifetime = new();
    private MainWindowViewModel? workspace;
    private Task tick = Task.CompletedTask;
    private DateTime lastAutoSave = DateTime.UtcNow;
    public void Start(MainWindowViewModel workspace)
    {
        this.workspace = workspace;
        recovery.Failed += OnFailure; timer.Tick += OnTick; timer.Start();
    }
    private bool disposed;
    private void OnFailure(object? sender, Exception ex)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(() => workspace?.ReportRecoveryFailure(ex));
    }
    private void OnTick(object? sender, EventArgs e)
    {
        if (!tick.IsCompleted) return;
        tick = CheckpointAsync();
    }
    private async Task CheckpointAsync()
    {
        try { await recovery.CheckpointAllAsync(lifetime.Token); await AutoSaveAsync(); }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { workspace?.ReportRecoveryFailure(ex); }
    }
    // G6: with an interval set in the settings, documents that have a file are saved once it has passed since the last save; a check that
    // could not save now (an editor is open, another operation runs) tries again on the next tick. Counted from when it is turned on.
    private async Task AutoSaveAsync()
    {
        if (workspace is null || workspace.AutoSaveMinutes <= 0) { lastAutoSave = DateTime.UtcNow; return; }
        if (lifetime.IsCancellationRequested || DateTime.UtcNow - lastAutoSave < TimeSpan.FromMinutes(workspace.AutoSaveMinutes)) return;
        if (await workspace.AutoSaveAsync() is not null) lastAutoSave = DateTime.UtcNow;
    }
    public async Task StopAsync()
    {
        timer.Stop(); if (!disposed) lifetime.Cancel(); await tick; await recovery.DrainAsync();
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        timer.Stop(); timer.Tick -= OnTick; recovery.Failed -= OnFailure;
        lifetime.Cancel(); lifetime.Dispose();
    }
}
