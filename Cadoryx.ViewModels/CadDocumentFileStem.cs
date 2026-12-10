namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>
    /// 2026-12-10: the saved file's name without its extension, or null before the document is saved: what a custom property linked
    /// to the file name shows (unsaved, the document's name).
    /// </summary>
    public string? FileStem=>Session.FilePath is {Length:>0} path?System.IO.Path.GetFileNameWithoutExtension(path):null;
}
