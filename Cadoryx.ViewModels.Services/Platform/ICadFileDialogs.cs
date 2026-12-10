namespace Cadoryx.ViewModels.Services.Platform;
public enum SaveDecision { Save, Discard, Cancel }
public sealed record UnsavedDocument(string Name,string? FilePath);
public sealed record CadExportRequest(string Path,double LinearDeflectionMm,double AngularDeflectionRad,bool BinaryStl,bool VisibleOnly);
public interface ICadFileDialogs
{
    string? OpenDocument();
    /// <summary>A saved Cadoryx document to start a new document from (G6), or null when cancelled.</summary>
    string? OpenTemplate()=>null;
    string? SaveDocument(string name);
    /// <summary>Asks where to export. <paramref name="anyHidden"/>: the document has hidden bodies or layers, which an exact format (STEP, IGES) then asks whether to leave out.</summary>
    Task<CadExportRequest?> ExportDocumentAsync(string name,bool anyHidden=false);
    Task<SaveDecision> ConfirmSaveAsync(string name);
    /// <summary>One decision per document in input order; null cancels the entire close.</summary>
    Task<IReadOnlyList<SaveDecision>?> ConfirmSaveDocumentsAsync(IReadOnlyList<UnsavedDocument> documents);
    /// <summary>A folder chosen by the user, or null when cancelled.</summary>
    string? ChooseFolder(string title,string? initial=null)=>null;
    /// <summary>Any existing file, or null when cancelled.</summary>
    string? OpenAnyFile(string title)=>null;
    /// <summary>A file name to write to. The caller decides whether an existing file may be replaced.</summary>
    string? SaveAnyFile(string title,string name)=>null;
    /// <summary>A PNG, JPEG or BMP file name to write a picture of the 3D view to (the dialog asks before replacing a file), or null when cancelled.</summary>
    string? SaveViewImage(string name)=>null;
    /// <summary>A PDF file name to write the 3D view to (the dialog asks before replacing a file), or null when cancelled.</summary>
    string? SaveViewPdf(string name)=>null;
    /// <summary>2026-12-10: a DXF file name to write a sheet-metal body's flat pattern to (the dialog asks before replacing a file), or null when cancelled.</summary>
    string? SaveFlatPatternDxf(string name)=>null;
    /// <summary>A file name to write the review's marks to (the dialog asks before replacing a file), or null when cancelled.</summary>
    string? SaveMarkup(string name)=>null;
    /// <summary>An existing file of marks to load, or null when cancelled.</summary>
    string? OpenMarkup()=>null;
}
