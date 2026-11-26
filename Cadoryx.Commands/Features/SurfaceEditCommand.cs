using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Db.Features;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Sew/trim/extend/fill/repair on displayed bodies. The edited bodies are replaced by one output body;
/// a trimming tool stays in the document as a dependency. Every operation is previewable and undoable.
/// </summary>
public sealed class SurfaceEditCommand(SurfaceEditOperation operation,IEnumerable<BodyId> inputBodies,double value,int option,string name):ICadDocumentCommand
{
    private readonly BodyId[] ids=inputBodies.ToArray();
    public string Name=>name;
    /// <summary>Kernel report of the last preparation (sewing gaps, filled boundary, repair changes).</summary>
    public ImmutableArray<CadDiagnostic> Diagnostics {get;private set;}=[];

    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        CadGuard.Name(name);
        var doc=context.Snapshot;
        if(ids.Length==0||ids.Distinct().Count()!=ids.Length)throw CadMessage.Failure("Commands.SelectDistinctInputBodies","Select distinct input bodies.");
        if(ids.Length!=SurfaceEditRecipe.InputCount(operation,ids.Length))
            throw operation==SurfaceEditOperation.Trim?CadMessage.Failure("Commands.SelectSheetThenTrimmingTool","Select the sheet first and then one solid trimming tool."):
                operation==SurfaceEditOperation.ReplaceFace?CadMessage.Failure("Commands.SelectSolidThenReplacementSheet","Select the solid first and then the replacement sheet."):CadMessage.Failure("Commands.SelectExactlyOneBody","Select exactly one body.");
        var bodies=ids.Select(id=>doc.Bodies.TryGetValue(id,out var body)?body:throw CadMessage.Failure("Commands.SelectedBodyLongerExists","A selected body no longer exists.")).ToArray();
        if(bodies.Select(b=>b.PartId).Distinct().Count()!=1)throw CadMessage.Failure("Commands.SurfaceOperationInputsBelong","Surface operation inputs must belong to the same part.");
        var producers=new List<FeatureId>();
        foreach(var body in bodies)
        {
            if(body.Producer is not {} producer||!doc.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed||feature.Result!=body.Geometry)
                throw CadMessage.Failure("Commands.SelectCurrentExactOutputEach","Select the current exact output of each source feature.");
            if(doc.Layers[body.LayerId].IsLocked||doc.ExternalParts.ContainsKey(body.PartId))
                throw CadMessage.Failure("Commands.SelectedBodyLockedLayerExternal","A selected body is on a locked layer or in an external part.");
            producers.Add(producer);
        }
        var recipe=new SurfaceEditRecipe(operation,bodies.Select(b=>b.Geometry).ToImmutableArray(),value,option);recipe.Validate();
        var consumed=operation is SurfaceEditOperation.Trim or SurfaceEditOperation.ReplaceFace?bodies.Take(1).ToArray():bodies;
        var result=await context.Kernel.EvaluateForDocumentAsync(recipe,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();Diagnostics=result.Diagnostics;
            var first=bodies[0];var part=(PartDefinition)doc.Definitions[first.PartId];var output=BodyId.New();var id=FeatureId.New();
            var body=first with{Id=output,Name=name,Producer=id,Geometry=result.Geometry,Appearance=first.Appearance with{PreserveSourceStyles=false}};
            var feature=new FeatureDefinition(id,part.Id,name,recipe,[..producers],output,result.Geometry,
                OutputMetadata:BodyOutputMetadata.FromBody(body)){GuidedModelingReport=result.GuidedModelingReport,
                TopologyHistory=Cadoryx.Db.History.TopologyHistory.For(result.TopologyHistory,[..producers])};
            var features=doc.Features;
            foreach(var input in bodies)features=features.SetItem(input.Producer!.Value,features[input.Producer.Value] with{OutputMetadata=BodyOutputMetadata.FromBody(input)});
            var removed=consumed.Select(b=>b.Id).ToArray();
            doc=doc with{Bodies=doc.Bodies.RemoveRange(removed).Add(output,body),Features=features.Add(id,feature),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.RemoveRange(removed).Add(output),Features=part.Features.Add(id)})};
            return new(doc.WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
