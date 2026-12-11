using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands.History;

/// <summary>
/// Removes a feature from its part's history. Only a feature nothing else builds on can go: its bodies' upstream
/// features become the part's result again, exactly as when it is suppressed, and the feature then leaves the history.
/// Anything still naming the feature or its body (another feature, a datum, a drawing, a topology reference ...)
/// blocks the deletion with a message saying so. Undo restores it.
/// </summary>
public sealed class DeleteFeatureCommand(FeatureId featureId) : ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("DeleteFeature",Strings.Culture)??"Delete feature";
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var doc=context.Snapshot;
        if(!doc.Features.TryGetValue(featureId,out var feature))throw CadMessage.Failure("Commands.FeatureLongerExists","Feature no longer exists.");
        var dependencies=DatumPlanes.FeatureDependencies(doc);
        var dependents=((PartDefinition)doc.Definitions[feature.PartId]).Features.Where(id=>id!=featureId&&dependencies[id].Contains(featureId))
            .Select(id=>$"\"{doc.Features[id].Name}\"").ToArray();
        if(dependents.Length>0)
            throw CadMessage.Failure("Commands.FeatureUsedBy",$"\"{feature.Name}\" is used by {string.Join(", ",dependents)}. Delete or edit those features first.",feature.Name,string.Join(", ",dependents));
        if(doc.AssociatedSections.ContainsKey(featureId))
            throw CadMessage.Failure("Commands.DetachAssociatedSectionDeleting","Detach the associated section before deleting its feature.");

        var staged=feature.IsSuppressed?new PreparedDocumentEdit(doc):await FeatureRecompute.PrepareAsync(
            context with{Snapshot=doc with{Features=doc.Features.SetItem(featureId,feature with{IsSuppressed=true})}},
            [featureId],null,cancellationToken,reconcileOutputs:true).ConfigureAwait(false);
        try
        {
            var next=staged.Snapshot;var part=(PartDefinition)next.Definitions[feature.PartId];
            next=next with
            {
                Features=next.Features.Remove(featureId),Bodies=next.Bodies.Remove(feature.OutputBodyId),
                Definitions=next.Definitions.SetItem(part.Id,part with{Features=part.Features.Remove(featureId),Bodies=part.Bodies.Remove(feature.OutputBodyId)})
            };
            next=Db.History.FeatureBranch.Prune(next);
            DocumentReferences.ThrowIfReferenced(next,feature.Name,featureId,feature.OutputBodyId);
            return staged.WithSnapshot(next.WithNewState());
        }
        catch{staged.Dispose();throw;}
    }
}

/// <summary>
/// Deletes a feature with every feature built on it (G2, 2026-12-09), as other CAD applications offer when a feature with
/// children is deleted: the features go from the last of the history to the first, each as <see cref="DeleteFeatureCommand"/>
/// does it, in one undoable step; anything else still naming one of them refuses the whole step.
/// </summary>
public sealed class DeleteFeatureWithDependentsCommand(FeatureId featureId) : ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("DeleteFeature",Strings.Culture)??"Delete feature";
    /// <summary>The features of the same part built on <paramref name="feature"/>, directly or through others, in history order.</summary>
    public static IReadOnlyList<FeatureId> Dependents(DocumentSnapshot doc,FeatureId feature)
    {
        if(!doc.Features.TryGetValue(feature,out var definition))return [];
        var dependencies=DatumPlanes.FeatureDependencies(doc);var found=new HashSet<FeatureId>{feature};
        var history=((PartDefinition)doc.Definitions[definition.PartId]).Features;
        bool added;
        do{added=false;foreach(var id in history)if(!found.Contains(id)&&dependencies[id].Any(found.Contains))added|=found.Add(id);}while(added);
        return [..history.Where(id=>id!=feature&&found.Contains(id))];
    }
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        var doc=context.Snapshot;
        if(!doc.Features.ContainsKey(featureId))throw CadMessage.Failure("Commands.FeatureLongerExists","Feature no longer exists.");
        var order=Dependents(doc,featureId).Reverse().Append(featureId).ToArray();
        var steps=new List<PreparedDocumentEdit>();
        try
        {
            var current=context;
            foreach(var id in order)
            {
                var step=await new DeleteFeatureCommand(id).PrepareAsync(current,cancellationToken).ConfigureAwait(false);
                steps.Add(step);current=context with{Snapshot=step.Snapshot};
            }
            return PreparedDocumentEdit.Combine(current.Snapshot,steps);
        }
        catch{foreach(var step in steps)step.Dispose();throw;}
    }
}

/// <summary>
/// Deletes a body. A body made by a feature with no upstream input goes with that feature; a body built from earlier
/// features is history, so the user deletes its features from the tree instead. A body without a producer (an imported
/// or frozen result) is removed when nothing else names it.
/// </summary>
public sealed class DeleteBodyCommand(BodyId bodyId) : ICadDocumentCommand
{
    public string Name=>Strings.ResourceManager.GetString("DeleteBody",Strings.Culture)??"Delete body";
    public Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var doc=context.Snapshot;
        if(!doc.Bodies.TryGetValue(bodyId,out var body))throw CadMessage.Failure("Commands.BodyLongerExists","Body no longer exists.");
        if(doc.Layers[body.LayerId].IsLocked)throw new CadValidationException(Strings.LayerLocked);
        if(doc.ExternalParts.ContainsKey(body.PartId))throw CadMessage.Failure("Commands.DetachExternalPartEditing","Detach the external part before editing its geometry.");
        if(body.Producer is {} producer)
        {
            var feature=doc.Features[producer];
            if(feature.Inputs.Length>0)
                throw CadMessage.Failure("Commands.BodyIsFeatureResult",$"\"{body.Name}\" is the result of \"{feature.Name}\" and earlier features. Delete features from the history instead.",body.Name,feature.Name);
            return new DeleteFeatureCommand(producer).PrepareAsync(context,cancellationToken);
        }
        var part=(PartDefinition)doc.Definitions[body.PartId];
        var next=doc with{Bodies=doc.Bodies.Remove(bodyId),Definitions=doc.Definitions.SetItem(part.Id,part with{Bodies=part.Bodies.Remove(bodyId)})};
        DocumentReferences.ThrowIfReferenced(next,body.Name,null,bodyId);
        return Task.FromResult(new PreparedDocumentEdit(next.WithNewState()));
    }
}

/// <summary>Deletes several bodies (a viewport selection) as one step: all of them go, or none if any is refused.</summary>
public sealed class DeleteBodiesCommand(IEnumerable<BodyId> bodies) : ICadDocumentCommand
{
    private readonly BodyId[] ids=bodies.Distinct().ToArray();
    public string Name=>Strings.ResourceManager.GetString("DeleteBody",Strings.Culture)??"Delete body";
    public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken cancellationToken)
    {
        if(ids.Length==0)throw CadMessage.Failure("Commands.SelectBodiesDelete","Select the bodies to delete.");
        var steps=new List<PreparedDocumentEdit>();
        try
        {
            var current=context;
            foreach(var id in ids)
            {
                var step=await new DeleteBodyCommand(id).PrepareAsync(current,cancellationToken).ConfigureAwait(false);
                steps.Add(step);current=context with{Snapshot=step.Snapshot};
            }
            return PreparedDocumentEdit.Combine(current.Snapshot,steps);
        }
        catch{foreach(var step in steps)step.Dispose();throw;}
    }
}

/// <summary>Finds what in a document still names a feature or body, by walking the snapshot's immutable data.</summary>
internal static class DocumentReferences
{
    private static readonly ConcurrentDictionary<Type,FieldInfo[]> Fields=new();

    internal static void ThrowIfReferenced(DocumentSnapshot doc,string name,FeatureId? feature,BodyId? body)
    {
        if(Find(doc,feature,body) is {} where)
            throw CadMessage.Failure("Commands.StillReferencedBy",$"\"{name}\" is still referenced by {where}. Remove that reference first.",name,where);
    }

    /// <summary>The top-level part of the document (e.g. "Datums", "DrawingSheets") that names the feature or body, or null.</summary>
    internal static string? Find(DocumentSnapshot doc,FeatureId? feature,BodyId? body)
    {
        var visited=new HashSet<object>(ReferenceEqualityComparer.Instance);
        bool Visit(object? value,int depth)
        {
            switch(value)
            {
                case null:return false;
                case FeatureId id:return id==feature;
                case BodyId id:return id==body;
                case string or Guid or decimal or DateTime or DateTimeOffset or TimeSpan:return false;
            }
            var type=value.GetType();
            if(type.IsPrimitive||type.IsEnum||depth>256)return false;
            if(!type.IsValueType&&!visited.Add(value))return false;
            // A dictionary's keys and values, through the non-generic interface every immutable dictionary has: no reflection on KeyValuePair's
            // fields, which a NativeAOT build (the Avalonia interface) does not keep.
            if(value is IDictionary dictionary)
            {
                foreach(DictionaryEntry entry in dictionary)if(Visit(entry.Key,depth+1)||Visit(entry.Value,depth+1))return true;
                return false;
            }
            if(value is IEnumerable items)
            {
                if(ElementIsScalar(type))return false;
                // A default (never initialised) ImmutableArray holds nothing but throws when enumerated (asked without reflecting on its
                // IsDefault, which a NativeAOT build cannot do on every instantiation).
                IEnumerator enumerator;
                try{enumerator=items.GetEnumerator();}
                catch(Exception error) when(error is InvalidOperationException or NullReferenceException&&IsImmutableArray(type)){return false;}
                try
                {
                    while(enumerator.MoveNext())if(Visit(enumerator.Current,depth+1))return true;
                    return false;
                }
                finally{(enumerator as IDisposable)?.Dispose();}
            }
            if(type.Namespace?.StartsWith("Cadoryx",StringComparison.Ordinal)!=true&&
                !(type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(KeyValuePair<,>))&&
                !typeof(System.Runtime.CompilerServices.ITuple).IsAssignableFrom(type))
                return false;
            if(value is System.Runtime.CompilerServices.ITuple tuple)
            {
                for(int i=0;i<tuple.Length;i++)if(Visit(tuple[i],depth+1))return true;
                return false;
            }
            foreach(var field in Fields.GetOrAdd(type,FieldsOf))
                if(Visit(field.GetValue(value),depth+1))return true;
            return false;
        }
        foreach(var field in Fields.GetOrAdd(typeof(DocumentSnapshot),FieldsOf))
            if(Visit(field.GetValue(doc),1))return Describe(field);
        return null;
    }

    // The walk reaches only the document model (types of Cadoryx namespaces and the KeyValuePairs between them), whose fields the
    // NativeAOT publish keeps through Cadoryx.Avalonia/TrimmerRoots.xml (every field of Cadoryx.Db); the published self-check's
    // "delete-referenced" step shows a referenced body is still found and refused there. With the JIT every field is there anyway.
    [UnconditionalSuppressMessage("Trimming","IL2070",Justification="Fields of the document model, kept for NativeAOT by Cadoryx.Avalonia/TrimmerRoots.xml.")]
    private static FieldInfo[] FieldsOf(Type type)
    {
        var all=new List<FieldInfo>();
        for(var t=type;t is not null&&t!=typeof(object);t=t.BaseType)
            all.AddRange(t.GetFields(BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly)
                .Where(f=>!typeof(Delegate).IsAssignableFrom(f.FieldType)));
        return all.ToArray();
    }

    private static bool IsImmutableArray(Type type)=>type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(ImmutableArray<>);

    // Only a shortcut: a collection whose IEnumerable<T> interface a trimmed build no longer lists is enumerated instead, and scalar
    // elements (primitive, enum, string, Guid, decimal) never name a feature or body, so the answer is the same.
    [UnconditionalSuppressMessage("Trimming","IL2070",Justification="Skipping scalar collections is only a shortcut; without the interface their elements are visited and never match.")]
    private static bool ElementIsScalar(Type type)
    {
        var element=type.IsArray?type.GetElementType():type.GetInterfaces().Append(type)
            .FirstOrDefault(i=>i.IsGenericType&&i.GetGenericTypeDefinition()==typeof(IEnumerable<>))?.GetGenericArguments()[0];
        return element is not null&&(element.IsPrimitive||element.IsEnum||element==typeof(string)||element==typeof(Guid)||element==typeof(decimal));
    }

    // "<Datums>k__BackingField" -> "Datums"
    private static string Describe(FieldInfo field)
    {
        if(field.Name.StartsWith('<'))
        {
            int end=field.Name.IndexOf('>');
            if(end>1)return field.Name[1..end];
        }
        return field.Name;
    }
}
