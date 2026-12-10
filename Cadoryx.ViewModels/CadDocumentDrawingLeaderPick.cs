using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.ViewModels;

/// <summary>2026-12-10: the end of a note's leader picked on a view of the sheet (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3), with the document's kernel.</summary>
public partial class CadDocumentViewModel
{
    /// <summary>The face, edge or vertex under <paramref name="page"/> on a view of the sheet, where a leader ends.</summary>
    public Task<DrawingLeaderEndPick> PickDrawingLeaderEndOnSheetAsync(Guid sheetId,Point2d page,CancellationToken token)
    {
        var snapshot=Session.Snapshot;
        if(!snapshot.DrawingSheets.TryGetValue(sheetId,out var sheet))throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");
        return DrawingSheetNoteCommands.PickLeaderEndAsync(snapshot,kernel,Session.Assets,sheet,page,token);
    }
}
