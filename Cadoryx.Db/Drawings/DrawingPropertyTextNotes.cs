namespace Cadoryx.Db.Drawings;

public static partial class DrawingPropertyText
{
    /// <summary>
    /// 2026-12-10: <paramref name="sheet"/> with the <c>$PRP:"Name"</c> links of its sheet notes resolved, as the notes are drawn,
    /// framed and hit on the sheet and in every output: the box of a note fits the text it shows. The stored notes keep their links,
    /// so a note is edited with them; only what is shown is resolved.
    /// </summary>
    public static TechnicalDrawingSheet WithResolvedNotes(DocumentSnapshot document,TechnicalDrawingSheet sheet,string? fileName=null)
    {
        ArgumentNullException.ThrowIfNull(document);ArgumentNullException.ThrowIfNull(sheet);
        if(sheet.SheetNotes.IsDefaultOrEmpty||!sheet.SheetNotes.Any(n=>HasLinks(n.Text)))return sheet;
        return sheet with{SheetNotes=[..sheet.SheetNotes.Select(n=>HasLinks(n.Text)?n with{Text=Resolve(document,sheet,n.Text,fileName)}:n)]};
    }
}
