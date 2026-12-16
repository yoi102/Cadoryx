using Cadoryx.Db;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>
/// 2026-12-09: the model's own driving dimensions brought into drawing views, as SOLIDWORKS's Model Items brings them (comparison D2):
/// the dimensional constraints of the sketches the part's features use, in views that see a sketch face-on, and the extrusion depths,
/// revolution angles and hole sizes that a view can draw exactly (see <see cref="DrawingModelItems"/>). They follow the model as it
/// changes; one already on a view is not added again.
/// </summary>
public static class DrawingModelItemCommands
{
    /// <summary>Adds what <paramref name="sources"/> chooses to the view <paramref name="viewId"/>, or to every view of the sheet when it is null.</summary>
    public static ICadDocumentCommand Insert(Guid sheetId,Guid? viewId,DrawingModelItemSources sources)=>
        new EditDocumentCommand(CommandText.Of("DrawingInsertModelItems","Insert model items"),document=>
        {
            if(!Enum.IsDefined(sources))throw new ArgumentOutOfRangeException(nameof(sources));
            var sheet=document.DrawingSheets[sheetId];
            TechnicalDrawingView[] views=viewId is {} id?[sheet.Views.Single(v=>v.Id==id)]:[..sheet.Views];
            var added=new List<DrawingModelItem>();bool shown=false;
            foreach(var view in views)
                foreach(var item in DrawingModelItems.Available(document,view,sources))
                {
                    shown=true;
                    if(!sheet.ModelItems.Any(m=>m.SameSource(item)))added.Add(item);
                }
            if(!shown)throw CadMessage.Failure("Commands.ModelItemsNone",
                "Nothing of the model can be shown exactly here: no sketch its features use is seen face-on, and no extrusion depth, revolution angle or hole size is seen as it can be drawn.");
            if(added.Count==0)throw CadMessage.Failure("Commands.ModelItemsAlreadyShown","Every model item these views can show is already on the sheet.");
            var updated=sheet with{ModelItems=sheet.ModelItems.AddRange(added)};updated.Validate(document.Id);
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,updated)};
        });

    /// <summary>Takes the model items off the view <paramref name="viewId"/>, or off every view of the sheet when it is null.</summary>
    public static ICadDocumentCommand Remove(Guid sheetId,Guid? viewId)=>
        new EditDocumentCommand(CommandText.Of("DrawingRemoveModelItems","Remove model items"),document=>
        {
            var sheet=document.DrawingSheets[sheetId];
            var kept=sheet.ModelItems.RemoveAll(m=>viewId is null||m.ViewId==viewId);
            if(kept.Length==sheet.ModelItems.Length)throw CadMessage.Failure("Commands.ModelItemsNoneToRemove","There are no model items to remove here.");
            return document with{DrawingSheets=document.DrawingSheets.SetItem(sheetId,sheet with{ModelItems=kept})};
        });
}
