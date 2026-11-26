namespace Cadoryx.ViewModels.Services.Platform;

/// <summary>The editor window that is open beside the main window, if any (there is at most one).</summary>
public interface IEditorWindows
{
    /// <summary>Brings the open editor to the front, so that the user sees what keeps the document from changing.</summary>
    void Focus();
    /// <summary>Closes the open editor through its own close, including its questions; false when it stays open. True when none is open.</summary>
    Task<bool> CloseAsync();
}
