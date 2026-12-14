using System.Globalization;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-14: the drawing files of an engineering delivery. One out-of-date view used to fail the whole package; now the drawings are brought
/// up to date before they are written, and a sheet that still is not (a reference to reselect) is left out of the drawing files and named.
/// </summary>
public static class DeliveryDrawings
{
    /// <summary>Whether the delivery writes drawing files while a sheet of <paramref name="snapshot"/> is out of date.</summary>
    public static bool HasStale(DocumentSnapshot snapshot,DeliveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(snapshot);ArgumentNullException.ThrowIfNull(options);
        return options.Output==DeliveryOutput.Package&&(options.IncludeDrawingPdf||options.IncludeDrawingDxf)&&
            snapshot.DrawingSheets.Values.Any(DrawingStaleness.IsStale);
    }

    /// <summary>
    /// Brings the out-of-date drawings of <paramref name="document"/> up to date before they are delivered, as Refresh projections does (one
    /// undo step). Nothing is done when no drawing file is asked for, when every sheet is current, when the document cannot be edited or when it
    /// is no longer the one shown in the delivery window (<paramref name="shown"/>). True when the drawings were refreshed.
    /// </summary>
    public static async Task<bool> RefreshAsync(CadDocumentViewModel document,DocumentSnapshot shown,DeliveryOptions options,CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(document);
        if(document.IsReadOnly||document.Session.Snapshot.StateId!=shown.StateId||!HasStale(shown,options))return false;
        await document.Session.ExecuteAsync(TechnicalDrawingCommands.RefreshStale(),token).ConfigureAwait(true);
        return true;
    }

    /// <summary>What the status bar says once the package is written: the out-of-date sheets left out of its drawing files are named.</summary>
    public static string Completed(string path,DocumentSnapshot delivered,DeliveryOptions options)
    {
        ArgumentNullException.ThrowIfNull(delivered);ArgumentNullException.ThrowIfNull(options);
        string file=Path.GetFileName(path);
        if(!HasStale(delivered,options))return string.Format(CultureInfo.CurrentCulture,Strings.DeliveryCompleted,file);
        DrawingStaleness.WithCurrentSheets(delivered,out var stale);
        return string.Format(CultureInfo.CurrentCulture,Strings.DeliveryDrawingsLeftOut,file,string.Join(Strings.CadListSeparator,stale));
    }
}
