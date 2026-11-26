using CommunityToolkit.Mvvm.ComponentModel;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>
    /// Set while an editor window works on this document. The viewport still turns, zooms, pans, selects and reviews; only the editor changes
    /// the document, so that nothing changes under it.
    /// </summary>
    [ObservableProperty] private bool isLockedByEditor;
    /// <summary>Raised when something other than the editor tried to change the document; the main window says why and shows the editor.</summary>
    public event EventHandler? EditRefused;
    /// <summary>True, after raising <see cref="EditRefused"/>, while an editor holds the document.</summary>
    public bool RefuseEdit()
    {
        if(!IsLockedByEditor)return false;
        EditRefused?.Invoke(this,EventArgs.Empty);return true;
    }
}
