namespace Cadoryx.ViewModels.Services.Platform;
public enum SaveDecision { Save, Discard, Cancel }
public sealed record UnsavedDocument(string Name,string? FilePath);
public sealed record CadExportRequest(string Path,double LinearDeflectionMm,double AngularDeflectionRad,bool BinaryStl,bool VisibleOnly);
public interface ICadFileDialogs
{
    string? OpenDocument();
    string? SaveDocument(string name);
    Task<CadExportRequest?> ExportDocumentAsync(string name);
    Task<SaveDecision> ConfirmSaveAsync(string name);
    /// <summary>One decision per document in input order; null cancels the entire close.</summary>
    Task<IReadOnlyList<SaveDecision>?> ConfirmSaveDocumentsAsync(IReadOnlyList<UnsavedDocument> documents);
    /// <summary>A folder chosen by the user, or null when cancelled.</summary>
    string? ChooseFolder(string title,string? initial=null)=>null;
}
