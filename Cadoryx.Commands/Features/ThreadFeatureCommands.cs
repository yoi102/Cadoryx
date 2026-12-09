using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Puts a thread on a cylindrical face of the displayed exact current result of a feature (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md
/// 5.5 step 2): a new feature after it whose output body takes the source body's place, as a hole's does.
/// </summary>
public sealed class AddThreadFeatureCommand(BodyId bodyId,ThreadFeatureRecipe recipe,string name):ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var doc=context.Snapshot;CadGuard.Name(name);
        if(!doc.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} sourceId||
            !doc.Features.TryGetValue(sourceId,out var source)||source.IsStale||source.IsSuppressed||source.Result!=recipe.Source)
            throw CadMessage.Failure("Commands.SelectCurrentExactOutputSource","Select the current exact output of a source feature.");
        if(doc.Layers[body.LayerId].IsLocked)throw CadMessage.Failure("Commands.SourceLayerLocked","Source layer is locked.");
        if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.DetachExternalPartModeling","Detach the external part before modeling.");
        recipe.Validate();
        var id=FeatureId.New();var output=BodyId.New();var part=(PartDefinition)doc.Definitions[body.PartId];
        var staged=new FeatureDefinition(id,body.PartId,name,recipe,[sourceId],output,source.Result);
        var result=await context.Kernel.EvaluateAsync(recipe,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();var nextBody=body with{Id=output,Name=name,Producer=id,Geometry=result.Geometry};
            staged=staged with{Result=result.Geometry,TopologyHistory=null,OutputMetadata=BodyOutputMetadata.FromBody(nextBody)};
            return new((doc with{Bodies=doc.Bodies.Remove(bodyId).Add(output,nextBody),
                Features=doc.Features.SetItem(sourceId,source with{OutputMetadata=BodyOutputMetadata.FromBody(body)}).Add(id,staged),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Remove(bodyId).Add(output),Features=part.Features.Add(id)})}).WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
