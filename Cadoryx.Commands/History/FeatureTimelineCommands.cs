using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Db.History;

namespace Cadoryx.Commands.History;

public interface IFeatureCursorCommand:ICadDocumentCommand
{
    FeatureCursor? Cursor {get;}
    /// <summary>
    /// An edit of a feature above the cursor (P13, 2026-12-09), after which the history stays rolled back where it was; a command
    /// without it inserts new features at the cursor and returns to the end.
    /// </summary>
    bool KeepsCursor=>false;
}

/// <summary>
/// P13 of docs/CAD_WORKFLOW_COMPARISON.md (2026-12-09): an edit of a feature above the cursor while the history is rolled back (before, it
/// had to return to the end first). It is made on the whole document, the features below the cursor being rebuilt too, and the history
/// stays rolled back where it was.
/// </summary>
public sealed class EditFeatureBeforeCursorCommand(ICadDocumentCommand command,FeatureCursor cursor,FeatureId feature):IFeatureCursorCommand
{
    public FeatureCursor Cursor=>cursor;
    public bool KeepsCursor=>true;
    public string Name=>command.Name;
    /// <summary>Whether <paramref name="feature"/> is above the cursor: earlier in the rolled back part, or in another part.</summary>
    public static bool CanEdit(DocumentSnapshot snapshot,FeatureCursor cursor,FeatureId feature)
    {
        if(!snapshot.Features.TryGetValue(feature,out var definition))return false;
        if(definition.PartId!=cursor.Part)return true;
        int index=snapshot.Definitions.GetValueOrDefault(cursor.Part) is PartDefinition part?part.Features.IndexOf(feature):-1;
        return index>=0&&index<cursor.Position;
    }
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!CanEdit(context.Snapshot,cursor,feature))
            throw FeatureTimelineFailure.Create("HistoryEditRequiresEnd","Only a feature above the cursor can be edited while the history is rolled back.");
        var result=await command.PrepareAsync(context,token).ConfigureAwait(false);
        try{return new(FeatureTimeline.CompleteEdit(context.Snapshot,result.Snapshot,cursor),[result]);}
        catch{result.Dispose();throw;}
    }
}

/// <summary>Evaluate a new feature against explicitly visible intermediate outputs, then restore the complete graph.</summary>
public sealed class InsertFeatureAtCursorCommand(ICadDocumentCommand command,FeatureCursor cursor):IFeatureCursorCommand
{
    public FeatureCursor Cursor=>cursor;
    public string Name=>command.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var view=FeatureTimeline.Preview(context.Snapshot,cursor);
        var result=await command.PrepareAsync(context with{Snapshot=view},token).ConfigureAwait(false);
        try{return new(FeatureTimeline.CompleteInsertion(context.Snapshot,result.Snapshot,cursor),[result]);}
        catch{result.Dispose();throw;}
    }
}

/// <summary>Reorder chronology only; never reorder Boolean arguments, rewire dependencies or invent topology bindings.</summary>
public sealed class ReorderFeaturesCommand(DefinitionId part,ImmutableArray<FeatureId> order):ICadDocumentCommand
{
    public string Name=>Strings.ReorderFeatures;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();FeatureTimeline.ValidateOrder(context.Snapshot,part,order);
        var definition=(PartDefinition)context.Snapshot.Definitions[part];
        if(definition.Features.SequenceEqual(order))return Task.FromResult(new PreparedDocumentEdit(context.Snapshot));
        return Task.FromResult(new PreparedDocumentEdit((context.Snapshot with
            {Definitions=context.Snapshot.Definitions.SetItem(part,definition with{Features=order})}).WithNewState()));
    }
}
