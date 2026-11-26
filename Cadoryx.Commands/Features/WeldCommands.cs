using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Adds a fillet weld between two displayed bodies of one part. Both bodies stay in the document and become the weld
/// feature's dependencies; the bead is a new body, so moving either body recomputes the weld.
/// </summary>
public sealed class AddFilletWeldCommand(BodyId first,BodyId second,double leg,string name):ICadDocumentCommand
{
    public string Name=>name;
    /// <summary>Kernel report of the last preparation (runs, length and the weld symbol).</summary>
    public ImmutableArray<CadDiagnostic> Diagnostics {get;private set;}=[];

    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        CadGuard.Name(name);
        var doc=context.Snapshot;
        if(first==second)throw CadMessage.Failure("Commands.ChooseTwoDifferentBodies","Choose two different bodies to weld.");
        var bodies=new[]{first,second}.Select(id=>doc.Bodies.TryGetValue(id,out var body)?body:throw CadMessage.Failure("Commands.SelectedBodyLongerExists","A selected body no longer exists.")).ToArray();
        if(bodies[0].PartId!=bodies[1].PartId)throw CadMessage.Failure("Commands.WeldedBodiesBelongSame","Welded bodies must belong to the same part.");
        var producers=new List<FeatureId>();
        foreach(var body in bodies)
        {
            if(body.Producer is not {} producer||!doc.Features.TryGetValue(producer,out var feature)||feature.IsStale||feature.IsSuppressed||feature.Result!=body.Geometry)
                throw CadMessage.Failure("Commands.SelectCurrentExactOutputEach","Select the current exact output of each source feature.");
            if(body.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Commands.SolidBodiesWelded","Only solid bodies can be welded.");
            if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.SelectedBodyExternalPart","A selected body is in an external part.");
            producers.Add(producer);
        }
        var recipe=new FilletWeldRecipe([bodies[0].Geometry,bodies[1].Geometry],leg);recipe.Validate();
        var result=await context.Kernel.EvaluateForDocumentAsync(recipe,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();Diagnostics=result.Diagnostics;
            var part=(PartDefinition)doc.Definitions[bodies[0].PartId];var output=BodyId.New();var id=FeatureId.New();
            var body=bodies[0] with{Id=output,Name=name,Producer=id,Geometry=result.Geometry,Appearance=bodies[0].Appearance with{PreserveSourceStyles=false}};
            var feature=new FeatureDefinition(id,part.Id,name,recipe,[..producers],output,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(body));
            doc=doc with{Bodies=doc.Bodies.Add(output,body),Features=doc.Features.Add(id,feature),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Add(output),Features=part.Features.Add(id)})};
            return new(doc.WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}

/// <summary>Adds a pipe swept along a displayed wire body (for example a 3D sketch). The path stays and becomes the dependency.</summary>
public sealed class AddPipeCommand(BodyId path,double outerDiameter,double wall,string name):ICadDocumentCommand
{
    public string Name=>name;
    public ImmutableArray<CadDiagnostic> Diagnostics {get;private set;}=[];
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
    {
        CadGuard.Name(name);
        var doc=context.Snapshot;
        if(!doc.Bodies.TryGetValue(path,out var body))throw CadMessage.Failure("Commands.PathBodyLongerExists","The path body no longer exists.");
        if(body.Producer is not {} producer||!doc.Features.TryGetValue(producer,out var source)||source.IsStale||source.IsSuppressed||source.Result!=body.Geometry)
            throw CadMessage.Failure("Commands.SelectCurrentExactOutputPath","Select the current exact output of the path feature.");
        if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.PathExternalPart","The path is in an external part.");
        var recipe=new PipeRecipe(body.Geometry,outerDiameter,wall);recipe.Validate();
        var result=await context.Kernel.EvaluateForDocumentAsync(recipe,context.Assets,token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();Diagnostics=result.Diagnostics;
            var part=(PartDefinition)doc.Definitions[body.PartId];var output=BodyId.New();var id=FeatureId.New();
            var created=body with{Id=output,Name=name,Producer=id,Geometry=result.Geometry,Appearance=body.Appearance with{PreserveSourceStyles=false}};
            var feature=new FeatureDefinition(id,part.Id,name,recipe,[producer],output,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(created));
            doc=doc with{Bodies=doc.Bodies.Add(output,created),Features=doc.Features.Add(id,feature),
                Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Add(output),Features=part.Features.Add(id)})};
            return new(doc.WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
