namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-14: whether a drawing sheet is up to date with the model, as its export and delivery need it.</summary>
public static class DrawingStaleness
{
    /// <summary>
    /// Whether anything on <paramref name="sheet"/> is out of date: a view, size, annotation, centre mark, model item, table or note (what the
    /// drawing window refuses to export). Such a sheet is not written to delivered drawing files.
    /// </summary>
    public static bool IsStale(TechnicalDrawingSheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return sheet.Views.Any(v=>v.StaleReason is not null)||sheet.Dimensions.Any(d=>d.StaleReason is not null)||
            sheet.DatumSymbols.Any(d=>d.StaleReason is not null)||sheet.ControlFrames.Any(f=>f.StaleReason is not null)||
            sheet.WeldSymbols.Any(w=>w.StaleReason is not null)||sheet.SurfaceFinishSymbols.Any(f=>f.StaleReason is not null)||
            sheet.CentreMarks.Any(c=>c.StaleReason is not null)||sheet.Balloons.Any(b=>b.StaleReason is not null)||
            sheet.ModelItems.Any(m=>m.StaleReason is not null)||
            sheet.HoleTables.Any(t=>t.StaleReason is not null||t.Rows.Any(r=>r.StaleReason is not null))||
            sheet.SheetNotes.Any(n=>n.IsStale)||sheet.FlatSizes.Any(f=>f.StaleReason is not null);
    }

    /// <summary>
    /// <paramref name="snapshot"/> with only its up-to-date drawing sheets (itself when all are), and the names of the others in the order
    /// the drawing files list sheets: what a delivery writes to its drawing files and what it says it left out.
    /// </summary>
    public static DocumentSnapshot WithCurrentSheets(DocumentSnapshot snapshot,out string[] staleSheets)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var stale=snapshot.DrawingSheets.Values.Where(IsStale).OrderBy(s=>s.Name,StringComparer.Ordinal).ThenBy(s=>s.Id).ToArray();
        staleSheets=[..stale.Select(s=>s.Name)];
        return stale.Length==0?snapshot:snapshot with{DrawingSheets=snapshot.DrawingSheets.RemoveRange(stale.Select(s=>s.Id))};
    }
}
