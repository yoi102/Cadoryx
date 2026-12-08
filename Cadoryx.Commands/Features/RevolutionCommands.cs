using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Sketches;

namespace Cadoryx.Commands.Features;

/// <summary>
/// A revolution added to or cut from a body as one feature (P11 of docs/CAD_WORKFLOW_COMPARISON.md, 2026-12-09), where it was a revolution
/// and a Boolean: the feature that made the body becomes its input, and its result takes the body's place, as an extrusion added or cut
/// (<see cref="AddExtrusionCommand"/>) does. <paramref name="tool"/> is the revolution alone; the operation and the body's result are set here.
/// </summary>
public sealed class AddRevolutionCommand(RevolveRecipe tool,ExtrusionOperation operation,string name,BodyId targetBody,
    SketchProfileReference? sketchSource=null):ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var doc=context.Snapshot;CadGuard.Name(name);
        if(operation is not (ExtrusionOperation.Fuse or ExtrusionOperation.Cut))
            throw CadMessage.Failure("Db.RevolutionOperationNeedsSource","A revolution is added to or cut from the result of its one input, and only then has a source.");
        if(!doc.Bodies.TryGetValue(targetBody,out var body)||body.Producer is not {} sourceId||
            !doc.Features.TryGetValue(sourceId,out var source)||source.IsStale||source.IsSuppressed||source.Result!=body.Geometry)
            throw CadMessage.Failure("Commands.SelectCurrentExactOutput","Select the current exact output of the extrusion target.");
        if(doc.Layers[body.LayerId].IsLocked||doc.ExternalParts.ContainsKey(body.PartId))
            throw CadMessage.Failure("Commands.ExtrusionTargetLockedExternally","Extrusion target is locked or externally linked.");
        var effective=tool.Tool with{Operation=operation,Source=source.Result};
        if(sketchSource is not null)
        {
            effective=(RevolveRecipe)sketchSource.Resolve(doc,body.PartId,effective);
            await SketchNativeProjectionCommands.ConfirmAsync(context,doc.Sketches[sketchSource.SketchId],token).ConfigureAwait(false);
        }
        if(effective.Axis is {Datum:not null})await DatumRecompute.ConfirmAsync(context,doc,token).ConfigureAwait(false);
        effective=effective.Refresh(doc,body.PartId);effective.Validate();
        var id=FeatureId.New();var output=BodyId.New();var part=(PartDefinition)doc.Definitions[body.PartId];
        var staged=new FeatureDefinition(id,body.PartId,name,effective,[sourceId],output,source.Result){SketchSource=sketchSource};
        DatumPlanes.Order(doc with{Features=doc.Features.Add(id,staged)});
        var result=await context.Kernel.EvaluateForDocumentAsync(effective,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();var nextBody=body with{Id=output,Name=name,Producer=id,Geometry=result.Geometry};
            staged=staged with{Result=result.Geometry,TopologyHistory=result.TopologyHistory,OutputMetadata=BodyOutputMetadata.FromBody(nextBody)};
            return new((doc with{Bodies=doc.Bodies.Remove(targetBody).Add(output,nextBody),
                Features=doc.Features.SetItem(sourceId,source with{OutputMetadata=BodyOutputMetadata.FromBody(body)}).Add(id,staged),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Remove(targetBody).Add(output),Features=part.Features.Add(id)})}).WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
