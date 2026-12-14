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
    /// <summary>True when the command already ran cursor merge and downstream recomputation itself (e.g. serial mid-history insertion).</summary>
    bool HandlesCompletion=>false;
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

/// <summary>Allows editing a sketch while rolled back when it does not depend on a feature below the rollback cursor.</summary>
public static class EditSketchBeforeCursor
{
    public static bool CanEdit(DocumentSnapshot snapshot,FeatureCursor cursor,SketchId sketchId)
    {
        if(!snapshot.Sketches.TryGetValue(sketchId,out var sketch))return false;
        if(sketch.PartId!=cursor.Part)return true;
        if(snapshot.Definitions.GetValueOrDefault(cursor.Part) is not PartDefinition part)return false;
        if(snapshot.Datums.SketchBindings.TryGetValue(sketchId,out var binding)&&snapshot.Datums.Planes.TryGetValue(binding.Datum,out var plane))
        {
            foreach(var dep in DatumPlanes.DatumFeatureDependencies(snapshot,plane.Id))
            {
                int idx=part.Features.IndexOf(dep);
                if(idx>=cursor.Position)return false;
            }
        }
        foreach(var proj in sketch.NativeProjections)
        {
            int idx=part.Features.IndexOf(proj.Selection.FeatureId);
            if(idx>=cursor.Position)return false;
        }
        return true;
    }
}

/// <summary>Evaluate a new feature against explicitly visible intermediate outputs, then restore the complete graph (as a branch by default, or serially rewiring immediate downstream consumers when <paramref name="serial"/> is true).</summary>
public sealed class InsertFeatureAtCursorCommand(ICadDocumentCommand command,FeatureCursor cursor,bool serial=false):IFeatureCursorCommand
{
    public FeatureCursor Cursor=>cursor;
    public bool HandlesCompletion=>serial;
    public string Name=>command.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();var view=FeatureTimeline.Preview(context.Snapshot,cursor);
        var result=await command.PrepareAsync(context with{Snapshot=view},token).ConfigureAwait(false);
        try
        {
            var merged=FeatureTimeline.CompleteInsertion(context.Snapshot,result.Snapshot,cursor);
            if(!serial)return new(merged,[result]);
            var added=merged.Features.Keys.Except(context.Snapshot.Features.Keys).ToArray();
            if(added.Length!=1)return new(merged,[result]);
            var inserted=merged.Features[added[0]];
            if(inserted.Inputs.Length!=1)return new(merged,[result]);
            var predecessor=inserted.Inputs[0];
            var part=(PartDefinition)merged.Definitions[cursor.Part];
            int insertedAt=part.Features.IndexOf(inserted.Id);
            var downstream=part.Features.Skip(insertedAt+1)
                .Where(id=>merged.Features[id].Inputs.Contains(predecessor))
                .ToArray();
            if(downstream.Length==0)return new(merged,[result]);
            // A hole or extrusion replay is bound to the feature it repeats, which must stay its input: it cannot follow the new one.
            // The features matched on their input again (contour and face features, extrusions from a face, bound fillets) are rematched
            // on the new feature by the recompute, or frozen for an explicit reselection (2026-12-14 audit: they threw).
            if(downstream.Select(id=>merged.Features[id]).FirstOrDefault(f=>f.Recipe is Cadoryx.Db.Features.HolePatternRecipe or Cadoryx.Db.Features.ExtrusionPatternRecipe) is {} replay)
                throw CadMessage.Failure("Commands.SerialInsertReplay",
                    $"\"{replay.Name}\" repeats the feature before the cursor, so it cannot be moved onto the new feature. Turn off Insert in series to add the new feature as a branch.",replay.Name);
            var rewired=merged;
            foreach(var downId in downstream)
            {
                var df=rewired.Features[downId];
                var nextInputs=df.Inputs.Select(i=>i==predecessor?inserted.Id:i).ToImmutableArray();
                rewired=rewired with{Features=rewired.Features.SetItem(downId,df with{Inputs=nextInputs})};
            }
            var recomputed=await FeatureRecompute.PrepareAsync(context with{Snapshot=rewired},downstream,null,token,reconcileOutputs:true,geometryBaseline:merged).ConfigureAwait(false);
            return new(recomputed.Snapshot,[result,recomputed]);
        }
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
