using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Lang.Strings;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Commands.Sketches;

namespace Cadoryx.Commands;

public sealed record DocumentCommandContext(DocumentSnapshot Snapshot,long Generation,IAssetStore Assets,IGeometryKernel Kernel,bool DeferDrawingUpdates=false,bool AutoRematchTopology=false);
public interface ICadDocumentCommand
{
    string Name { get; }
    Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken);
}
public sealed class PreparedDocumentEdit(DocumentSnapshot snapshot,IEnumerable<IDisposable>? temporary=null) : IDisposable
{
    private readonly IDisposable[] resources=temporary?.ToArray()??[];
    public DocumentSnapshot Snapshot { get; }=snapshot;
    /// <summary>The same temporary resources, now owned by an edit of a further changed snapshot.</summary>
    internal PreparedDocumentEdit WithSnapshot(DocumentSnapshot changed)=>new(changed,resources);
    /// <summary>One edit owning the temporary resources of several prepared steps that led to <paramref name="result"/>.</summary>
    internal static PreparedDocumentEdit Combine(DocumentSnapshot result,IEnumerable<PreparedDocumentEdit> steps)=>
        new(result,steps.SelectMany(step=>step.resources));
    public void Dispose(){foreach(var resource in resources)resource.Dispose();}
}
public sealed record DocumentChangeSet(DocumentId DocumentId,DocumentStateId Before,DocumentStateId After,long Generation,
    ImmutableArray<BodyId> Added,ImmutableArray<BodyId> Removed,ImmutableArray<BodyId> Changed,bool StructureChanged,
    ImmutableArray<SketchId> ChangedSketches=default,ImmutableArray<TopologyReferenceId> ChangedTopologyReferences=default)
{
    public static DocumentChangeSet Between(DocumentSnapshot a,DocumentSnapshot b,long generation) => new(
        b.Id,a.StateId,b.StateId,generation,b.Bodies.Keys.Except(a.Bodies.Keys).ToImmutableArray(),
        a.Bodies.Keys.Except(b.Bodies.Keys).ToImmutableArray(),
        b.Bodies.Keys.Intersect(a.Bodies.Keys).Where(id=>a.Bodies[id]!=b.Bodies[id]).ToImmutableArray(),!ReferenceEquals(a.Definitions,b.Definitions)||!ReferenceEquals(a.FeatureBranches,b.FeatureBranches),
        a.Sketches.Keys.Union(b.Sketches.Keys).Where(id=>a.Sketches.GetValueOrDefault(id)!=b.Sketches.GetValueOrDefault(id)).ToImmutableArray(),
        a.TopologyReferences.Keys.Union(b.TopologyReferences.Keys).Where(id=>a.TopologyReferences.GetValueOrDefault(id)!=b.TopologyReferences.GetValueOrDefault(id)).ToImmutableArray());
}
public sealed class AddBodyCommand(GeometryRecipe recipe,string name,DefinitionId? targetPart=null,LayerId? targetLayer=null,MaterialId? material=null,SketchProfileReference? sketchSource=null) : ICadDocumentCommand
{
    public string Name=>string.Format(Strings.CreateBodyFormat,name);
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        CadGuard.Name(name);recipe.Validate();
        var initial=context.Snapshot;
        var parts=initial.Definitions.Values.OfType<PartDefinition>().ToArray();
        if(targetPart is null&&parts.Length>1)throw new CadValidationException(Strings.SelectTargetPart);
        var target=targetPart is {} selected?initial.Definitions.GetValueOrDefault(selected) as PartDefinition:parts.SingleOrDefault();
        if(targetPart is not null&&target is null)throw new CadValidationException(Strings.SelectTargetPart);
        if(target is not null&&initial.ExternalParts.ContainsKey(target.Id))
            throw CadMessage.Failure("Commands.DetachExternalPartEditing","Detach the external part before editing its geometry.");
        var layer=targetLayer??initial.Layers.Values.OrderBy(l=>l.IsLocked).ThenBy(l=>l.Id.Value).First().Id;
        if(!initial.Layers.TryGetValue(layer,out var destination))throw new CadValidationException(Strings.SelectLayer);
        if(destination.IsLocked)throw new CadValidationException(Strings.LayerLocked);
        if(material is {} m&&!initial.Materials.ContainsKey(m))throw new CadValidationException(Strings.SelectMaterial);
        if(recipe is ExtrudeRecipe {Options.FromSurface:not null} spanRecipe)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if(!context.Kernel.Supports(spanRecipe))
                throw CadMessage.Failure("Commands.CurrentKernelSupportFinite","The current kernel does not support a finite FromUntil author.");
            if(target is null||spanRecipe.Options!.SurfaceSpan is not {} span)
                throw CadMessage.Failure("Commands.FiniteFromUntilAuthoringRequires","Finite FromUntil authoring requires an existing owning part and both limits.");
            span.ValidateApplied(initial,target.Id);
        }
        var effective=sketchSource is null?recipe:sketchSource.Resolve(initial,target?.Id??throw CadMessage.Failure("Commands.SelectSketchPart","Select the sketch's part."),recipe);
        foreach(var id in GuidedAuthoringSources.Sketches(effective).Concat(sketchSource is {} selectedProfile?[selectedProfile.SketchId]:[]).Distinct())
            await SketchNativeProjectionCommands.ConfirmAsync(context,initial.Sketches[id],cancellationToken).ConfigureAwait(false);
        if(effective is RevolveRecipe {Axis:{Datum:not null}} revolve)
        {
            await DatumRecompute.ConfirmAsync(context,initial,cancellationToken).ConfigureAwait(false);
            effective=revolve.Refresh(initial,target?.Id??throw CadMessage.Failure("Commands.SelectAxisPart","Select the axis's part."));
        }
        var result=await context.Kernel.EvaluateForDocumentAsync(effective,context.Assets,cancellationToken).ConfigureAwait(false);
        try
        {
            var doc=context.Snapshot;
            var part=target;
            if(part is null)
            {
                // The first part takes its name in the interface language, like the documents and sketches.
                part=new(DefinitionId.New(),string.Format(Strings.DefaultPartNameFormat,1),[],[]);
                var root=(AssemblyDefinition)doc.Definitions[doc.RootAssemblyId];
                doc=doc with {Definitions=doc.Definitions.Add(part.Id,part).SetItem(root.Id,root with {Children=root.Children.Add(new(ComponentSlotId.New(),part.Id,part.Name,RigidTransform3d.Identity))})};
            }
            var body=BodyId.New();var feature=FeatureId.New();
            var b=new CadBody(body,part.Id,name,result.Geometry,feature,layer,new(ByLayer:true),MaterialId:material);
            var f=new FeatureDefinition(feature,part.Id,name,effective,[],body,result.Geometry,OutputMetadata:BodyOutputMetadata.FromBody(b)){SketchSource=sketchSource,GuidedModelingReport=result.GuidedModelingReport};
            doc=doc with {Bodies=doc.Bodies.Add(body,b),Features=doc.Features.Add(feature,f),
                Definitions=doc.Definitions.SetItem(part.Id,part with {Bodies=part.Bodies.Add(body),Features=part.Features.Add(feature)})};
            return new(doc.WithNewState(),[result]);
        }
        catch {result.Dispose();throw;}
    }
}
public sealed class BooleanCommand(BooleanOperation operation,IEnumerable<BodyId> inputBodies) : ICadDocumentCommand
{
    private readonly BodyId[] ids=inputBodies.Distinct().ToArray();
    public string Name=>operation switch
    {
        BooleanOperation.Fuse=>Strings.Union,
        BooleanOperation.Cut=>Strings.Difference,
        BooleanOperation.Common=>Strings.Intersection,
        _=>operation.ToString()
    };
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        if(ids.Length<2)throw CadMessage.Failure("Commands.SelectLeastTwoBodies","Select at least two bodies.");
        var doc=context.Snapshot;var inputs=ids.Select(id=>doc.Bodies[id]).ToArray();
        if(inputs.Any(b=>b.Producer is {} producer&&doc.Features[producer].IsStale))
            throw CadMessage.Failure("Commands.StaleFeatureExplicitlyReselected","A stale feature must be explicitly reselected before modeling.");
        if(inputs.Select(x=>x.PartId).Distinct().Count()!=1)throw CadMessage.Failure("Commands.BooleanOperandsBelongSame","Boolean operands must belong to the same part; edit the part definition first.");
        if(inputs.Any(x=>doc.Layers[x.LayerId].IsLocked))throw CadMessage.Failure("Commands.SelectedBodyLockedLayer","A selected body is on a locked layer.");
        var recipe=new BooleanRecipe(operation,inputs.Select(x=>x.Geometry).ToImmutableArray());
        var result=await context.Kernel.EvaluateForDocumentAsync(recipe,context.Assets,cancellationToken).ConfigureAwait(false);
        try
        {
            var part=(PartDefinition)doc.Definitions[inputs[0].PartId];var body=BodyId.New();var fid=FeatureId.New();
            var feature=new FeatureDefinition(fid,part.Id,Name,recipe,inputs.Where(x=>x.Producer.HasValue).Select(x=>x.Producer!.Value).ToImmutableArray(),body,result.Geometry);
            var b=new CadBody(body,part.Id,Name,result.Geometry,fid,inputs[0].LayerId,inputs[0].Appearance,MaterialId:inputs[0].MaterialId);
            foreach(var input in inputs)
                if(input.Producer is {} source)doc=doc with{Features=doc.Features.SetItem(source,doc.Features[source] with{OutputMetadata=BodyOutputMetadata.FromBody(input)})};
            feature=feature with{OutputMetadata=BodyOutputMetadata.FromBody(b),TopologyHistory=result.TopologyHistory};
            bool empty=result.Geometry.Kind==BodyKind.Empty;
            doc=doc with {Bodies=empty?doc.Bodies.RemoveRange(ids):doc.Bodies.RemoveRange(ids).Add(body,b),Features=doc.Features.Add(fid,feature),
                Definitions=doc.Definitions.SetItem(part.Id,part with {Bodies=empty?part.Bodies.RemoveRange(ids):part.Bodies.RemoveRange(ids).Add(body),Features=part.Features.Add(fid)})};
            return new(doc.WithNewState(),[result]);
        }
        catch{result.Dispose();throw;}
    }
}
public sealed class EditDocumentCommand(string name,Func<DocumentSnapshot,DocumentSnapshot> edit) : ICadDocumentCommand
{
    public string Name=>name;
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();var result=edit(context.Snapshot);
        return Task.FromResult(new PreparedDocumentEdit(ReferenceEquals(result,context.Snapshot)?result:result.WithNewState()));
    }
}
public static class DocumentEdits
{
    public static ICadDocumentCommand SetSettings(DocumentSettings settings) => new EditDocumentCommand(CommandText.Of("DocumentSettingsTitle","Set document settings"), doc =>
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        return doc.Settings == settings ? doc : doc with { Settings = settings };
    });
    public static ICadDocumentCommand SetGrid(DocumentGridSettings grid) => new EditDocumentCommand(CommandText.Of("SetDocumentGrid","Set document grid"), doc =>
    {
        ArgumentNullException.ThrowIfNull(grid);
        grid.Validate();
        return doc.Settings.Grid == grid ? doc : doc with { Settings = doc.Settings with { Grid = grid } };
    });
    public static ICadDocumentCommand RenameBody(BodyId id,string name)=>new EditDocumentCommand(Strings.Rename,doc=>
    {
        CadGuard.Name(name);var b=EditableBody(doc,id);return WithBody(doc,b with{Name=name});
    });
    /// <summary>Renames a feature's history entry; its recipe, results and bodies are unchanged.</summary>
    public static ICadDocumentCommand RenameFeature(FeatureId id,string name)=>new EditDocumentCommand(Strings.Rename,doc=>
    {
        CadGuard.Name(name);
        if(!doc.Features.TryGetValue(id,out var feature))throw CadMessage.Failure("Commands.FeatureLongerExists","Feature no longer exists.");
        return feature.Name==name?doc:doc with{Features=doc.Features.SetItem(id,feature with{Name=name})};
    });
    public static ICadDocumentCommand RenameSketch(SketchId id,string name)=>new EditDocumentCommand(Strings.Rename,doc=>
    {
        CadGuard.Name(name);
        if(!doc.Sketches.TryGetValue(id,out var sketch))throw CadMessage.Failure("Commands.SketchLongerExists","Sketch no longer exists.");
        return sketch.Name==name?doc:doc with{Sketches=doc.Sketches.SetItem(id,sketch with{Name=name})};
    });
    public static ICadDocumentCommand SetAppearance(BodyId id,CadAppearance appearance)=>new EditDocumentCommand(Strings.SetAppearance,doc=>
    {
        var b=EditableBody(doc,id);return WithBody(doc,b with{Appearance=appearance});
    });
    public static ICadDocumentCommand SetVisibility(BodyId id,bool visible)=>new EditDocumentCommand(Strings.SetVisibility,doc=>
    {
        var b=EditableBody(doc,id);return WithBody(doc,b with{IsVisible=visible});
    });
    public static ICadDocumentCommand SetBodyProperties(BodyId id,string name,CadAppearance appearance,bool visible,LayerId layer,MaterialId? material)=>new EditDocumentCommand(Strings.EditEntityProperties,doc=>
    {
        CadGuard.Name(name);var b=EditableBody(doc,id);
        if(!doc.Layers.TryGetValue(layer,out var destination))throw new CadValidationException(Strings.SelectLayer);
        if(destination.IsLocked)throw new CadValidationException(Strings.LayerLocked);
        if(material is {} m&&!doc.Materials.ContainsKey(m))throw new CadValidationException(Strings.SelectMaterial);
        return WithBody(doc,b with{Name=name,Appearance=appearance,IsVisible=visible,LayerId=layer,MaterialId=material});
    });
    /// <summary>
    /// One change made to several bodies at once, in one undo step: what is given replaces each body's own value, what is
    /// null (and the material unless <paramref name="setMaterial"/>) stays as each body has it, and the names never change.
    /// </summary>
    public static ICadDocumentCommand SetBodiesProperties(IReadOnlyCollection<BodyId> ids,uint? argb,bool? byLayer,bool? visible,LayerId? layer,
        bool setMaterial,MaterialId? material)=>new EditDocumentCommand(Strings.EditEntityProperties,doc=>
    {
        ArgumentNullException.ThrowIfNull(ids);
        if(layer is {} l)
        {
            if(!doc.Layers.TryGetValue(l,out var destination))throw new CadValidationException(Strings.SelectLayer);
            if(destination.IsLocked)throw new CadValidationException(Strings.LayerLocked);
        }
        if(setMaterial&&material is {} m&&!doc.Materials.ContainsKey(m))throw new CadValidationException(Strings.SelectMaterial);
        foreach(var id in ids.Distinct())
        {
            var b=EditableBody(doc,id);
            // A colour set here replaces the imported source styles, as it does for one body.
            var appearance=argb is null&&byLayer is null?b.Appearance:new CadAppearance(argb??b.Appearance.Argb,byLayer??b.Appearance.ByLayer);
            doc=WithBody(doc,b with{Appearance=appearance,IsVisible=visible??b.IsVisible,LayerId=layer??b.LayerId,
                MaterialId=setMaterial?material:b.MaterialId});
        }
        return doc;
    });
    private static DocumentSnapshot WithBody(DocumentSnapshot doc,CadBody body)
    {
        if(doc.Bodies[body.Id]==body)return doc;
        var features=body.Producer is {} id?doc.Features.SetItem(id,doc.Features[id] with{OutputMetadata=BodyOutputMetadata.FromBody(body)}):doc.Features;
        return doc with{Bodies=doc.Bodies.SetItem(body.Id,body),Features=features};
    }
    public static ICadDocumentCommand MoveOccurrence(OccurrencePath path,RigidTransform3d placement)=>new EditDocumentCommand(Strings.MoveInstance,doc=>
    {
        placement.Validate();var resolved=OccurrencePlacement.Resolve(doc,path);
        if(!resolved.CanMoveIndependently)throw new CadValidationException(Strings.SharedParentMoveBlocked);
        if(resolved.Slot.LocalTransform==placement)return doc;
        var owner=(AssemblyDefinition)doc.Definitions[resolved.OwnerId];var index=owner.Children.FindIndex(s=>s.Id==resolved.Slot.Id);
        return doc with{Definitions=doc.Definitions.SetItem(owner.Id,owner with{Children=owner.Children.SetItem(index,resolved.Slot with{LocalTransform=placement})})};
    });
    public static ICadDocumentCommand MoveSlot(DefinitionId owner,ComponentSlotId id,RigidTransform3d placement)=>new EditDocumentCommand(Strings.MoveInstance,doc=>
    {
        placement.Validate();var a=(AssemblyDefinition)doc.Definitions[owner];var index=a.Children.FindIndex(x=>x.Id==id);
        if(index<0)throw CadMessage.Failure("Commands.SlotNotInAssembly","Slot not in this assembly.");
        if(a.Children[index].LocalTransform==placement)return doc;
        return doc with {Definitions=doc.Definitions.SetItem(owner,a with {Children=a.Children.SetItem(index,a.Children[index] with {LocalTransform=placement})})};
    });
    private static CadBody EditableBody(DocumentSnapshot doc,BodyId id)
    {
        var b=doc.Bodies[id];if(doc.Layers[b.LayerId].IsLocked)throw CadMessage.Failure("Commands.LayerLocked","Layer is locked.");return b;
    }
}
internal static class ArrayExtensions
{
    public static int FindIndex<T>(this ImmutableArray<T> array,Func<T,bool> predicate)
    {for(int i=0;i<array.Length;i++)if(predicate(array[i]))return i;return -1;}
}
