using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-09: the faces and circles of a drawn view picked on the sheet for a dimension (comparison D2), with the document's
/// kernel, in place of the 3D window's pick. The kernel's answers for each body revision are kept while the document is open.
/// </summary>
public partial class CadDocumentViewModel
{
    private readonly DrawingDatumSlotCache drawingDatumSlots=new();

    /// <summary>The exact datum the line under <paramref name="page"/> draws on the sheet, for a size of <paramref name="kind"/>.</summary>
    public Task<DrawingSheetPick> PickDrawingDatumOnSheetAsync(Guid sheetId,Point2d page,DrawingMeasureKind kind,CancellationToken token)
    {
        var snapshot=Session.Snapshot;
        if(!snapshot.DrawingSheets.TryGetValue(sheetId,out var sheet))throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");
        return DrawingSheetPicks.PickAsync(snapshot,kernel,Session.Assets,sheet,page,kind,drawingDatumSlots,token);
    }
}
