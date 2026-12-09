using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Adds a pattern of features (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09) to the body: the body's current feature becomes its
/// first input and each seed, taken in the order the part's history holds them, one of the others. A seed must be a feature the body was
/// made with. The body takes the pattern's result.
/// </summary>
public sealed class AddFeaturePatternCommand(BodyId bodyId,FeaturePatternRecipe recipe,string name):ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        var document=context.Snapshot;CadGuard.Name(name);
        if(!document.Bodies.TryGetValue(bodyId,out var body)||body.Producer is not {} producer||!document.Features.TryGetValue(producer,out var target)||
            body.Geometry!=target.Result||target.IsStale||target.IsSuppressed)
            throw CadMessage.Failure("Commands.FeaturePatternSelectBody","Select the body the features are on, as it is now.");
        if(document.Layers[body.LayerId].IsLocked||document.ExternalParts.ContainsKey(body.PartId))
            throw CadMessage.Failure("Commands.FeaturePatternTargetLocked","The body is on a locked layer or in a linked part; it cannot take a pattern.");
        var ancestors=Ancestors(document,producer);
        foreach(var seed in recipe.Seeds)
            if(!ancestors.Contains(seed))throw CadMessage.Failure("Commands.FeaturePatternSeedNotOnBody","Each feature to repeat must be one the body was made with.");
        var part=(PartDefinition)document.Definitions[body.PartId];
        var order=part.Features.Select((id,index)=>(id,index)).ToDictionary(p=>p.id,p=>p.index);
        var seeds=recipe.Seeds.OrderBy(s=>order.GetValueOrDefault(s,int.MaxValue)).ToImmutableArray();
        var id=FeatureId.New();var output=BodyId.New();
        var feature=new FeatureDefinition(id,body.PartId,name,recipe with{Seeds=seeds},FeaturePatternRecipe.InputsFor(producer,seeds),output,target.Result);
        var current=(recipe with{Seeds=seeds}).Refresh(document,feature);current.Validate();
        feature=feature with{Recipe=current};
        DatumPlanes.Order(document with{Features=document.Features.Add(id,feature)});
        var result=await context.Kernel.EvaluateAsync(current,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();var nextBody=body with{Id=output,Name=name,Producer=id,Geometry=result.Geometry};
            feature=feature with{Result=result.Geometry,OutputMetadata=BodyOutputMetadata.FromBody(nextBody)};
            return new((document with{Bodies=document.Bodies.Remove(bodyId).Add(output,nextBody),
                Features=document.Features.SetItem(target.Id,target with{OutputMetadata=BodyOutputMetadata.FromBody(body)}).Add(id,feature),
                Definitions=document.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Remove(bodyId).Add(output),Features=part.Features.Add(id)})}).WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
    /// <summary>The feature and every feature it was made from, through its inputs.</summary>
    public static HashSet<FeatureId> Ancestors(DocumentSnapshot document,FeatureId last)
    {
        var seen=new HashSet<FeatureId>();var stack=new Stack<FeatureId>();stack.Push(last);
        while(stack.Count>0)
        {
            var id=stack.Pop();
            if(!seen.Add(id)||!document.Features.TryGetValue(id,out var feature))continue;
            foreach(var input in feature.Inputs)stack.Push(input);
        }
        return seen;
    }
}
