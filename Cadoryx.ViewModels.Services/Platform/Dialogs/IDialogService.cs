using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.ViewModels.Services.Platform;

/// <summary>
/// 应用层对话框抽象。ViewModel 只依赖这个接口，不直接引用 WPF 或 MaterialDesign。
/// </summary>
public interface IDialogService
{
    void Close(string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    Task ShowOrReplaceMessageDialogAsync(
        string message,
        string header = "",
        string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    Task<bool> ShowOrReplaceMessageDialogWithCancelAsync(
        string message,
        string header = "",
        string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    IDisposable ShowProgressBarDialog(
        string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost,
        bool showCancelButton = false, Action? cancel = null, string? message = null);

    /// <summary>Owns the progress dialog until the operation exits. Cancellation is cooperative.</summary>
    Task RunWithProgressAsync(Func<CancellationToken, Task> operation, bool canCancel = false,
        string? message = null, string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    /// <summary>Asks whether the changes of an editor are saved before it closes: Save, Discard (close without them) or Cancel (stay open).</summary>
    Task<SaveDecision> ConfirmSaveChangesAsync(string message,
        string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    /// <summary>Asks before a step that cannot be undone; true when the user takes it with <paramref name="acceptLabel"/>.</summary>
    Task<bool> ConfirmAsync(string message, string acceptLabel,
        string dialogIdentifier = ViewServiceIdentifiers.RootDialogHost);

    /// <summary>The application settings; <paramref name="page"/> names the page they open on (the section's type name without "ApplicationSettingsViewModel", e.g. "Interaction").</summary>
    void ShowApplicationSettingsDialog(
        CadoryxApplicationSettings settings,
        Action<CadoryxApplicationSettings> applySettings,
        string? page = null);
}
