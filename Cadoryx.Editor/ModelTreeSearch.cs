using Cadoryx.Db;

namespace Cadoryx.Editor;

public sealed record ModelSearchHit(string Name,string Breadcrumb,OccurrencePath Path,SelectionTarget? Body)
{
    /// <summary>A feature of the part found by its name (G3, 2026-12-09: the search found only instances, definitions and bodies).</summary>
    public FeatureId? Feature {get;init;}
    /// <summary>A sketch of the part found by its name.</summary>
    public SketchId? Sketch {get;init;}
}
public sealed record ModelSearchResult(IReadOnlyList<ModelSearchHit> Hits,bool Truncated);

/// <summary>Search immutable definitions/instances without creating UI tree rows or loading geometry.</summary>
public static class ModelTreeSearch
{
    public static ModelSearchResult Find(DocumentSnapshot snapshot,string query,int limit=200,CancellationToken token=default)
    {
        if(limit is < 1 or > 10000)throw new ArgumentOutOfRangeException(nameof(limit));
        query=query.Trim();if(query.Length==0)return new([],false);
        var hits=new List<ModelSearchHit>();var crumbs=new Dictionary<OccurrencePath,string>();
        foreach(var occurrence in snapshot.EnumerateOccurrences())
        {
            token.ThrowIfCancellationRequested();
            var path=occurrence.Path;var parent=new OccurrencePath(snapshot.Id,path.Slots.RemoveAt(path.Slots.Length-1));
            var definition=snapshot.Definitions[occurrence.DefinitionId];
            var breadcrumb=(crumbs.TryGetValue(parent,out var prefix)?prefix+" / ":"")+occurrence.Name;
            crumbs[path]=breadcrumb;
            if(Matches(occurrence.Name)||Matches(definition.Name))
            {
                if(hits.Count==limit)return new(hits,true);
                hits.Add(new(occurrence.Name+" ["+definition.Name+"]",breadcrumb,path,null));
            }
            var bodiesFound=new HashSet<FeatureId>();
            if(definition is PartDefinition part)foreach(var id in part.Bodies)
            {
                var body=snapshot.Bodies[id];if(!Matches(body.Name))continue;
                if(hits.Count==limit)return new(hits,true);
                hits.Add(new(body.Name,breadcrumb+" / "+body.Name,path,new(path,id,body.Geometry.Revision)));
                if(body.Producer is {} producer&&snapshot.Features.TryGetValue(producer,out var made)&&made.Inputs.IsEmpty&&made.Name==body.Name)bodiesFound.Add(producer);
            }
            if(definition is PartDefinition features)
            {
                foreach(var id in features.Features)
                {
                    // A body added whole and the feature that made it share a name: the body's hit stands for both, and the list does not show
                    // the name twice (the window tests of 12-06 count the hits of "bolt"). A feature that changed a body, such as a shell whose
                    // body took its name, is a step of its own and is listed.
                    var feature=snapshot.Features[id];if(!Matches(feature.Name)||bodiesFound.Contains(id))continue;
                    if(hits.Count==limit)return new(hits,true);
                    hits.Add(new(feature.Name,breadcrumb+" / "+feature.Name,path,null){Feature=id});
                }
                foreach(var sketch in snapshot.Sketches.Values.Where(s=>s.PartId==features.Id).OrderBy(s=>s.Name,StringComparer.CurrentCultureIgnoreCase))
                {
                    if(!Matches(sketch.Name))continue;
                    if(hits.Count==limit)return new(hits,true);
                    hits.Add(new(sketch.Name,breadcrumb+" / "+sketch.Name,path,null){Sketch=sketch.Id});
                }
            }
        }
        return new(hits,false);
        bool Matches(string text)=>text.Contains(query,StringComparison.OrdinalIgnoreCase);
    }

    public static DefinitionId ResolveDefinition(DocumentSnapshot snapshot,OccurrencePath path)
    {
        if(path.DocumentId!=snapshot.Id)throw CadMessage.Failure("Commands.ForeignInstancePath","Foreign instance path.");
        var id=snapshot.RootAssemblyId;
        foreach(var slotId in path.Slots)
        {
            if(snapshot.Definitions[id] is not AssemblyDefinition assembly)
                throw CadMessage.Failure("Commands.PathCrossesPart","Path crosses a part.");
            id=(assembly.Children.SingleOrDefault(s=>s.Id==slotId)
                ??throw CadMessage.Failure("Commands.InstanceLongerExists","Instance no longer exists.")).DefinitionId;
        }
        return id;
    }
}
