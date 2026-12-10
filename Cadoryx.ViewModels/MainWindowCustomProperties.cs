using Cadoryx.Db;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>Which properties window to show: the document's (<see cref="Owner"/> null) or a part's or an assembly's.</summary>
public sealed record CustomPropertiesRequest(CadDocumentViewModel Document,DefinitionId? Owner);

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): custom properties are reached from File, Properties (the document's)
/// and from the right-click menu of a part or assembly instance in the model tree (its part's or assembly's). The bill of materials
/// with a column for each property is the engineering delivery's BOM CSV (File, Engineering delivery).
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Raised for a properties window; each interface shows one modeless window per document and owner.</summary>
    public event EventHandler<CustomPropertiesRequest>? CustomPropertiesRequested;
    [RelayCommand(CanExecute=nameof(CanUseDocument))]
    private void OpenDocumentProperties()
    {
        if(ActiveDocument is {} document)CustomPropertiesRequested?.Invoke(this,new(document,null));
    }
    /// <summary>The properties of a part or an assembly of the active document (the model tree's menu of an instance).</summary>
    public void OpenCustomProperties(DefinitionId owner)
    {
        if(ActiveDocument is {} document&&document.Session.Snapshot.Definitions.ContainsKey(owner))
            CustomPropertiesRequested?.Invoke(this,new(document,owner));
    }
}
