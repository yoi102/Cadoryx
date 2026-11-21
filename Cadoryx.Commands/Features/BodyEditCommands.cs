using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.Features;

/// <summary>
/// Whole-body features of other CAD applications: move/copy, scale and split. Each is a history feature on the body's
/// part; move, scale and split consume the body (it comes back if the feature is deleted or suppressed), copy keeps it.
/// </summary>
public static class BodyEditCommands
{
    // Menu labels end with an ellipsis; the history and undo names do not.
    private static string Text(string key,string fallback)=>(Strings.ResourceManager.GetString(key,Strings.Culture)??fallback).TrimEnd('…');

    /// <summary>Moves (or copies) a body by a rigid transform in its part's coordinates.</summary>
    public static ICadDocumentCommand Move(BodyId body,RigidTransform3d delta,bool copy)=>
        new BodyFeatureCommand(copy?Text("CopyBody","Copy body"):Text("MoveBody","Move body"),body,!copy,
            b=>[new TransformRecipe(b.Geometry,delta)],copy?b=>string.Format(Text("CopyNameFormat","{0} (copy)"),b.Name):null);
    /// <summary>Scales a body uniformly about a point of its part.</summary>
    public static ICadDocumentCommand Scale(BodyId body,double factor,Vector3d center)=>
        new BodyFeatureCommand(Text("ScaleBody","Scale body"),body,true,b=>[new ScaleRecipe(b.Geometry,factor,center)],null);
    /// <summary>Splits a body by a plane into two bodies, one for each side.</summary>
    public static ICadDocumentCommand Split(BodyId body,RigidTransform3d plane)=>
        new BodyFeatureCommand(Text("SplitBody","Split body"),body,true,
            b=>[new SplitRecipe(b.Geometry,plane,true),new SplitRecipe(b.Geometry,plane,false)],null);
}

/// <summary>Adds one or more features made from a body, consuming it like a boolean when <paramref name="consume"/>.</summary>
internal sealed class BodyFeatureCommand(string name,BodyId bodyId,bool consume,Func<CadBody,GeometryRecipe[]> recipes,Func<CadBody,string>? naming) : ICadDocumentCommand
{
    public string Name=>name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        var doc=context.Snapshot;
        if(!doc.Bodies.TryGetValue(bodyId,out var body))throw new CadValidationException("Body no longer exists.");
        if(doc.Layers[body.LayerId].IsLocked)throw new CadValidationException(Strings.LayerLocked);
        if(doc.ExternalParts.ContainsKey(body.PartId))throw new CadValidationException("Detach the external part before editing its geometry.");
        if(body.Producer is {} producer&&doc.Features[producer].IsStale)throw new CadValidationException("A stale feature must be explicitly reselected before modeling.");
        var made=recipes(body);foreach(var recipe in made)recipe.Validate();
        var results=new List<IDisposable>();
        try
        {
            var part=(PartDefinition)doc.Definitions[body.PartId];
            if(consume&&body.Producer is {} source)
                doc=doc with{Features=doc.Features.SetItem(source,doc.Features[source] with{OutputMetadata=BodyOutputMetadata.FromBody(body)})};
            var bodies=consume?doc.Bodies.Remove(bodyId):doc.Bodies;var partBodies=consume?part.Bodies.Remove(bodyId):part.Bodies;
            var features=doc.Features;var partFeatures=part.Features;
            for(int i=0;i<made.Length;i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result=await context.Kernel.EvaluateForDocumentAsync(made[i],context.Assets,cancellationToken).ConfigureAwait(false);results.Add(result);
                var id=BodyId.New();var fid=FeatureId.New();
                var label=naming?.Invoke(body)??(made.Length>1?$"{body.Name} {i+1}":body.Name);
                var b=new CadBody(id,part.Id,label,result.Geometry,fid,body.LayerId,body.Appearance,body.IsVisible,body.MaterialId);
                var feature=new FeatureDefinition(fid,part.Id,made.Length>1?$"{name} {i+1}":name,made[i],
                    consume&&body.Producer is {} input?[input]:ImmutableArray<FeatureId>.Empty,id,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(b));
                bodies=bodies.Add(id,b);partBodies=partBodies.Add(id);features=features.Add(fid,feature);partFeatures=partFeatures.Add(fid);
            }
            doc=doc with{Bodies=bodies,Features=features,Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=partBodies,Features=partFeatures})};
            return new PreparedDocumentEdit(doc.WithNewState(),results);
        }
        catch{foreach(var r in results)r.Dispose();throw;}
    }
}

/// <summary>
/// A sketch feature (extrude, revolve ...) that adds to or cuts from an existing body, as the boss/cut variants of other
/// CAD applications: the feature is created, then united with or subtracted from the target, as one undoable step.
/// </summary>
public sealed class SketchFeatureBooleanCommand(AddBodyCommand create,BooleanOperation operation,BodyId target) : ICadDocumentCommand
{
    public string Name=>create.Name;
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        if(operation==BooleanOperation.Common)throw new CadValidationException("Choose add or cut.");
        if(!context.Snapshot.Bodies.ContainsKey(target))throw new CadValidationException("Select the body to add to or cut from.");
        var created=await create.PrepareAsync(context,cancellationToken).ConfigureAwait(false);
        try
        {
            var tool=created.Snapshot.Bodies.Keys.Except(context.Snapshot.Bodies.Keys).Single();
            if(created.Snapshot.Bodies[tool].PartId!=created.Snapshot.Bodies[target].PartId)
                throw new CadValidationException("The sketch feature and the target body must be in the same part.");
            var combined=await new BooleanCommand(operation,[target,tool]).PrepareAsync(context with{Snapshot=created.Snapshot},cancellationToken).ConfigureAwait(false);
            return PreparedDocumentEdit.Combine(combined.Snapshot,[created,combined]);
        }
        catch{created.Dispose();throw;}
    }
}
