using Cadoryx.Kernel.Abstractions;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    private PdmVaultViewModel? vault;
    /// <summary>File > Version vault; the application gives it a window at start-up.</summary>
    public IPdmVaultHost? VaultHost {get;set;}

    /// <summary>Opens the vault window. The last vault and author stay for this run of the application.</summary>
    [RelayCommand(CanExecute=nameof(CanStartOperation))]
    private async Task OpenVaultAsync()
    {
        if(VaultHost is not {} host||storage is not IDocumentIdentityReader identities)return;
        var model=vault??=new(identities,files,HasUnsavedChanges,dialogs:_dialogService);
        await RunEditorAsync(()=>host.ShowAsync(model));
        if(model.TakeFileToOpen() is {} path)await OpenPathAsync(path);
    }
    private bool HasUnsavedChanges(string path)=>Documents.Any(d=>d.Session.IsDirty&&d.Session.FilePath is {} file&&
        string.Equals(Path.GetFullPath(file),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase));
}
