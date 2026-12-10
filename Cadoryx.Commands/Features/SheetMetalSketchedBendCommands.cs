using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Bends a sheet-metal body along the lines of a sketch on one of its flat faces (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md
/// 5.5): a new feature after the body's feature whose output body takes the source body's place, keeping its name, as a hole's does.
/// The plane and the lines are read from the sketch as it is now.
/// </summary>
public sealed class AddSheetMetalSketchedBendCommand(BodyId bodyId,SheetMetalSketchedBendRecipe recipe,string name):ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var doc=context.Snapshot;CadGuard.Name(name);
        if(!doc.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} sourceId||
            !doc.Features.TryGetValue(sourceId,out var source)||source.IsStale||source.IsSuppressed||source.Result!=recipe.Source)
            throw CadMessage.Failure("Commands.SelectCurrentExactOutputSource","Select the current exact output of a source feature.");
        if(!SheetMetalFlatViewCommands.IsSheetMetal(doc,bodyId))
            throw CadMessage.Failure("Commands.SketchedBendNotSheetMetal","A sketched bend bends a sheet-metal body: one made by a sheet-metal feature or by Unfold.");
        if(!doc.Sketches.TryGetValue(recipe.Sketch,out var sketch)||sketch.PartId!=body.PartId)
            throw CadMessage.Failure("Commands.SketchedBendSketchInPart","Choose a sketch of the body's part, drawn on one of its flat faces.");
        if(doc.Layers[body.LayerId].IsLocked)throw CadMessage.Failure("Commands.SourceLayerLocked","Source layer is locked.");
        if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.DetachExternalPartModeling","Detach the external part before modeling.");
        // Edges of the model projected into the sketch (to draw the lines on) are confirmed as for any feature made from a sketch.
        await Cadoryx.Commands.Sketches.SketchNativeProjectionCommands.ConfirmAsync(context,sketch,token).ConfigureAwait(false);
        var made=recipe.Refresh(doc);made.Validate();
        var id=FeatureId.New();var output=BodyId.New();var part=(PartDefinition)doc.Definitions[body.PartId];
        var staged=new FeatureDefinition(id,body.PartId,name,made,[sourceId],output,source.Result);
        var result=await context.Kernel.EvaluateAsync(made,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();var nextBody=body with{Id=output,Producer=id,Geometry=result.Geometry};
            staged=staged with{Result=result.Geometry,TopologyHistory=null,OutputMetadata=BodyOutputMetadata.FromBody(nextBody)};
            return new((doc with{Bodies=doc.Bodies.Remove(bodyId).Add(output,nextBody),
                Features=doc.Features.SetItem(sourceId,source with{OutputMetadata=BodyOutputMetadata.FromBody(body)}).Add(id,staged),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Remove(bodyId).Add(output),Features=part.Features.Add(id)})}).WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
