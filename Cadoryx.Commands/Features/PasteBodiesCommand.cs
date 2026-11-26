using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.Features;

/// <summary>A body on the application clipboard: how to rebuild it and what it was called.</summary>
public sealed record CopiedBody(GeometryRecipe Recipe,string Name,LayerId Layer,MaterialId? Material,DocumentId SourceDocument,DefinitionId SourcePart)
{
    /// <summary>
    /// The bytes of the geometry a copied solid refers to, taken at copy time, so pasting still works after the source
    /// document has closed or dropped that geometry from its history (and into a document with another asset store).
    /// </summary>
    public IReadOnlyDictionary<AssetId,byte[]> Assets {get;init;}=new Dictionary<AssetId,byte[]>();

    /// <summary>
    /// A primitive is copied as the same primitive, so the copy stays parametric and can be dragged; anything else is
    /// copied as its current solid (a transform feature of the source geometry, whose bytes are kept with the copy).
    /// </summary>
    public static CopiedBody From(DocumentSnapshot doc,BodyId id,IAssetStore? assets=null)
    {
        if(!doc.Bodies.TryGetValue(id,out var body))throw CadMessage.Failure("Commands.BodyLongerExists","Body no longer exists.");
        var recipe=body.Producer is {} producer&&doc.Features.TryGetValue(producer,out var feature)&&!feature.IsStale&&
            PrimitiveRecipes.IsPrimitive(feature.Recipe)?feature.Recipe:new TransformRecipe(body.Geometry,RigidTransform3d.Identity);
        var bytes=new Dictionary<AssetId,byte[]>();
        if(assets is not null)
            foreach(var asset in recipe.AssetInputs.SelectMany(g=>g.Source is {} s?g.BoundaryAssets().Append(s.ContextAssetId):g.BoundaryAssets()).Distinct())
            {using var lease=assets.Acquire(asset);bytes[asset]=lease.Content.ToArray();}
        return new(recipe,body.Name,body.LayerId,body.MaterialId,doc.Id,body.PartId){Assets=bytes};
    }
}

/// <summary>Pastes copied bodies into one part as new features, in place, as one undoable step.</summary>
public sealed class PasteBodiesCommand(IReadOnlyList<CopiedBody> bodies,DefinitionId? targetPart) : ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("PasteBodies",Strings.Culture)??"Paste bodies";
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        if(bodies.Count==0)throw CadMessage.Failure("Commands.CopyBodiesPasting","Copy bodies before pasting.");
        var steps=new List<PreparedDocumentEdit>();var staged=new List<IDisposable>();
        try
        {
            // The copied geometry goes back into this document's store (content addressed: the same IDs) until the
            // session takes its own references on commit.
            foreach(var (id,content) in bodies.SelectMany(b=>b.Assets).DistinctBy(p=>p.Key))
            {
                var lease=context.Assets.Stage(content);staged.Add(lease);
                if(lease.Id!=id)throw CadMessage.Failure("Commands.CopiedGeometryDamagedCopy","Copied geometry is damaged; copy the bodies again.");
            }
            var current=context;
            foreach(var copied in bodies)
            {
                var doc=current.Snapshot;
                // Into the same part within its own document; elsewhere into the chosen (or only) part.
                DefinitionId? part=copied.SourceDocument==doc.Id&&doc.Definitions.ContainsKey(copied.SourcePart)?copied.SourcePart:targetPart;
                var layer=doc.Layers.ContainsKey(copied.Layer)?copied.Layer:(LayerId?)null;
                var material=copied.Material is {} m&&doc.Materials.ContainsKey(m)?m:(MaterialId?)null;
                var name=string.Format(Strings.ResourceManager.GetString("CopyNameFormat",Strings.Culture)??"{0} (copy)",copied.Name);
                var step=await new AddBodyCommand(copied.Recipe,name,part,layer,material).PrepareAsync(current,cancellationToken).ConfigureAwait(false);
                steps.Add(step);current=context with{Snapshot=step.Snapshot};
            }
            steps.Add(new PreparedDocumentEdit(current.Snapshot,staged));
            return PreparedDocumentEdit.Combine(current.Snapshot,steps);
        }
        catch{foreach(var step in steps)step.Dispose();foreach(var lease in staged)lease.Dispose();throw;}
    }
}
