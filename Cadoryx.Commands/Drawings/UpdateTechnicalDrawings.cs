using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>Rebuilds drawing caches in the initiating edit; failures retain the previous lines and mark them stale.</summary>
public static class UpdateTechnicalDrawings
{
    /// <summary>
    /// 2026-12-14: the stale reason of a view whose update was deferred ("Defer 3D updates"), kept in the file as a language-neutral code (an
    /// error key) and shown in the interface language. Files written before carry the English <see cref="LegacyDeferredReason"/>, which still
    /// reads as deferred.
    /// </summary>
    public const string DeferredReason="Commands.DrawingUpdatesDeferred";
    public const string LegacyDeferredReason="Deferred (click Refresh projections)";
    public static bool IsDeferred(string? reason)=>reason is DeferredReason or LegacyDeferredReason;
    public static async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,
        DocumentSnapshot next,CancellationToken token)
    {
        if(next.DrawingSheets.Count==0||next.StateId==context.Snapshot.StateId)return new(next);
        // When deferred updates are enabled and this edit did not directly modify the drawings, mark views deferred instead of running HLR.
        if(context.DeferDrawingUpdates&&ReferenceEquals(next.DrawingSheets,context.Snapshot.DrawingSheets))
        {
            var deferred=next.DrawingSheets.ToBuilder();
            bool anyDeferred=false;
            foreach(var sheet in next.DrawingSheets.Values)
            {
                if(sheet.Views.IsEmpty)continue;
                var updatedViews=sheet.Views.Select(v=>v.StaleReason is null?v with{StaleReason=DeferredReason}:v).ToImmutableArray();
                deferred[sheet.Id]=sheet with{Views=updatedViews};
                anyDeferred=true;
            }
            return new(anyDeferred?next with{DrawingSheets=deferred.ToImmutable()}:next);
        }
        var kernel=context.Kernel as ITechnicalDrawingKernel??throw new NotSupportedException("Drawing kernel unavailable.");
        var sheets=next.DrawingSheets.ToBuilder();
        foreach(var sheet in next.DrawingSheets.Values)
        {
            token.ThrowIfCancellationRequested();
            var views=ImmutableArray.CreateBuilder<TechnicalDrawingView>(sheet.Views.Length);
            foreach(var view in sheet.Views.OrderBy(v=>v.Kind==DrawingViewKind.Detail?1:0))
            {
                if(view.Kind==DrawingViewKind.Detail)
                {
                    var parent=views.FirstOrDefault(v=>v.Id==view.ParentView);
                    if(parent is null||parent.StaleReason is not null)
                        views.Add(view with{StaleReason="Parent drawing projection is stale."});
                    else if(parent.Kind!=DrawingViewKind.Section)
                        views.Add(view with{Sources=parent.Sources,Strokes=parent.Strokes,StaleReason=null});
                    else
                    {
                        var oldSheet=context.Snapshot.DrawingSheets.GetValueOrDefault(sheet.Id);
                        var oldView=oldSheet?.Views.FirstOrDefault(v=>v.Id==view.Id);
                        var oldParent=oldSheet?.Views.FirstOrDefault(v=>v.Id==parent.Id);
                        bool rebuild=view.StaleReason is not null||oldView is null||oldView.Scale!=view.Scale||
                            oldParent is null||oldParent.Strokes!=parent.Strokes;
                        if(!rebuild)views.Add(view with{Sources=parent.Sources,StaleReason=null});
                        else try
                        {
                            var strokes=await DrawingInputs.DetailStrokesAsync(context,next,parent,view.Scale,token).ConfigureAwait(false);
                            views.Add(view with{Sources=parent.Sources,Strokes=strokes,StaleReason=null});
                        }
                        catch(Exception error) when(error is not OperationCanceledException)
                        {views.Add(view with{StaleReason="Detail section projection failed: "+error.Message});}
                    }
                    continue;
                }
                // 2026-12-10: a flat-pattern view develops its sheet-metal body again when it changed.
                if(view.Kind==DrawingViewKind.FlatPattern){views.Add(await SheetMetalFlatViewCommands.UpdateAsync(context,next,view,token).ConfigureAwait(false));continue;}
                var inputs=new List<GeometryInstance>();string? problem=null;
                foreach(var source in view.Sources)
                {
                    if(!DrawingInputs.Resolve(next,source,out var input)||input is null)
                    {problem="A drawing source is missing or stale; reselect it explicitly.";break;}
                    inputs.Add(input);
                }
                if(problem is not null)
                {views.Add(view with{StaleReason=problem});continue;}
                bool changed=view.StaleReason is not null||inputs.Where((input,index)=>
                    input.Geometry.AssetId!=view.Sources[index].Asset||
                    input.Geometry.Revision!=view.Sources[index].Revision||
                    input.WorldTransform!=view.Sources[index].WorldTransform||
                    view.Kind is DrawingViewKind.Section or DrawingViewKind.BrokenOut&&
                        context.Snapshot.Bodies.GetValueOrDefault(input.BodyId)?.MaterialId!=next.Bodies[input.BodyId].MaterialId).Any();
                if(!changed){views.Add(view);continue;}
                try
                {
                    var projection=await DrawingInputs.ProjectAsync(context,next,inputs,view,view.Scale,token).ConfigureAwait(false);
                    views.Add(view with{Sources=[..inputs.Select(i=>DrawingInputs.Source(next,i))],
                        Strokes=projection.Strokes,StaleReason=null});
                }
                catch(Exception error) when(error is not OperationCanceledException)
                {views.Add(view with{StaleReason="Projection failed: "+error.Message});}
            }
            var byId=views.ToImmutableDictionary(v=>v.Id);
            // 2026-12-09: a new projection may have a new extent, and so a new middle: aligned views are put back in line.
            var resolvedViews=DrawingViewAlignment.Align(sheet with{Views=sheet.Views.Select(v=>byId[v.Id]).ToImmutableArray()}).Views;
            var dimensions=ImmutableArray.CreateBuilder<TechnicalDrawingDimension>(sheet.Dimensions.Length);
            foreach(var dimension in sheet.Dimensions)
            {
                var view=resolvedViews.First(v=>v.Id==dimension.ViewId);
                if(view.StaleReason is not null)
                {dimensions.Add(dimension with{StaleReason="Drawing view is stale."});continue;}
                try
                {
                    var current=new DocumentCommandContext(next,context.Generation,context.Assets,context.Kernel);
                    await DrawingInputs.VerifyDatumAsync(current,dimension.First,view,token).ConfigureAwait(false);
                    if(dimension.Second is {} second)
                        await DrawingInputs.VerifyDatumAsync(current,second,view,token).ConfigureAwait(false);
                    var hole=dimension.Hole is {} callout?await DrawingInputs.VerifyHoleAsync(current,callout,token).ConfigureAwait(false):null;
                    var value=await DrawingInputs.ValueAsync(current,next,dimension,sheet with{Views=resolvedViews},token).ConfigureAwait(false);
                    dimensions.Add(dimension with{Value=value,StaleReason=null,Hole=hole});
                }
                catch(Exception error) when(error is not OperationCanceledException)
                {dimensions.Add(dimension with{StaleReason="Dimension reference is stale: "+error.Message});}
            }
            var annotated=await UpdateDrawingAnnotations.PrepareAsync(
                new(next,context.Generation,context.Assets,context.Kernel),
                sheet with{Views=resolvedViews,Dimensions=dimensions.ToImmutable(),
                    // 2026-12-09: model items take their values and places from the model as it now is.
                    ModelItems=DrawingModelItems.Refresh(next,sheet with{Views=resolvedViews})},token).ConfigureAwait(false);
            // 2026-12-10: the leaders of sheet notes follow the model, or are stale where their geometry went.
            annotated=await DrawingSheetNoteCommands.RefreshAsync(new(next,context.Generation,context.Assets,context.Kernel),DrawingSheetNotes.FollowViews(sheet,annotated),token).ConfigureAwait(false);
            sheets[sheet.Id]=SheetMetalFlatViews.Refresh(sheet,await DrawingHoleTableCommands.UpdateAsync(new(next,context.Generation,context.Assets,context.Kernel),annotated,token).ConfigureAwait(false));
        }
        // 2026-12-09: a parts list from the bill of materials follows the model (parts drawn or no longer drawn, renamed or counted
        // again), read once every sheet is up to date, as the bill of materials reads a whole valid document; an edit after which
        // the list cannot be made (more parts than it holds) is refused rather than leaving an old list on the sheet.
        var drawn=next with{DrawingSheets=sheets.ToImmutable()};
        foreach(var sheet in drawn.DrawingSheets.Values.Where(s=>!s.PartsList.IsEmpty))
            sheets[sheet.Id]=DrawingPartsLists.With(sheet,DrawingPartsLists.FromBom(drawn,sheet));
        return new(next with{DrawingSheets=sheets.ToImmutable()});
    }
}
