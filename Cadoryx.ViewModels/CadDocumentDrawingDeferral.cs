using Cadoryx.Commands.Drawings;
using Cadoryx.Editor;

namespace Cadoryx.ViewModels;

public partial class CadDocumentViewModel
{
    /// <summary>Whether a view of the document's drawings waits for an update deferred by "Defer 3D updates".</summary>
    internal bool HasDeferredDrawingViews()=>Session.Snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>UpdateTechnicalDrawings.IsDeferred(v.StaleReason)));

    /// <summary>
    /// 2026-12-14: "Defer 3D updates" belongs to the drawing window that offers it. It was a switch of the whole session that stayed on after
    /// the window closed, with no sign of it in the main window; now, when the window closes, 3D edits update the drawings again and the views
    /// whose update was put off are projected now (one undo step, "Refresh projections").
    /// </summary>
    public async Task EndDrawingUpdateDeferralAsync()
    {
        Session.DeferDrawingUpdates=false;
        if(IsDetached||IsReadOnly||Session.IsClosing||!HasDeferredDrawingViews())return;
        try{await Session.ExecuteAsync(TechnicalDrawingCommands.RefreshStale(),detachCancellation.Token).ConfigureAwait(true);}
        // Closing the document or another edit in the meantime: the deferred views are projected with the next edit or refresh.
        catch(OperationCanceledException){}
        catch(StaleDocumentException){}
        catch(Exception error){Report(error);}
    }
}
