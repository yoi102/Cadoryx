using System.Collections.Immutable;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Db.Features;

public sealed record SketchPathEdge(SketchEntityId Entity,bool Reverse=false);
public sealed record SketchPathReference(SketchId Sketch,Guid Revision,ImmutableArray<SketchPathEdge> Edges)
{
    public SweepPath Resolve(DocumentSnapshot doc,DefinitionId part,bool refresh=false)
    {
        CadGuard.Id(Sketch);
        if(Revision==Guid.Empty||Edges.IsDefaultOrEmpty||Edges.Length>256||Edges.Any(e=>e is null)||
            Edges.Select(e=>e.Entity).Distinct().Count()!=Edges.Length||
            !doc.Sketches.TryGetValue(Sketch,out var sketch)||sketch.PartId!=part||!refresh&&sketch.Revision!=Revision)
            throw CadMessage.Failure("Db.SweepPathIdentityRevisionDirected","Sweep path identity, revision or directed edge selection is invalid.");
        sketch.Validate();var points=sketch.Points.ToDictionary(p=>p.Id);
        if(SketchNativeProjectionGeometry.HasStaleInputs(doc,Sketch))throw CadMessage.Failure("Db.SweepPathStaleNativeProjection","The sweep path has a stale native projection source.");
        Point2d P(SketchEntityId id)=>points[id].Position;
        var curves=Edges.Select(e=>
        {
            CadGuard.Id(e.Entity);SketchBoundaryCurve curve;
            if(sketch.Lines.FirstOrDefault(l=>l.Id==e.Entity) is {} line&&!line.IsConstruction)curve=new(P(line.Start),P(line.End));
            else if(sketch.Arcs.FirstOrDefault(a=>a.Id==e.Entity) is {} arc&&!arc.IsConstruction)curve=new(P(arc.Start),P(arc.End),P(arc.Middle));
            else if(sketch.Beziers.FirstOrDefault(b=>b.Id==e.Entity) is {} bezier&&!bezier.IsConstruction)
                curve=new(P(bezier.Start),P(bezier.End)){BezierControl=P(bezier.Control)};
            else if(sketch.Splines.FirstOrDefault(s=>s.Id==e.Entity) is {} spline&&!spline.IsConstruction)
                curve=new(P(spline.Controls[0]),P(spline.Controls[^1])){SplineControls=spline.Controls.Select(P).ToImmutableArray(),SplineKnots=spline.Knots};
            else if(sketch.Freeforms.FirstOrDefault(c=>c.Id==e.Entity) is {} freeform&&!freeform.IsConstruction)
                curve=new(freeform.Geometry.At(0),freeform.Geometry.At(1)){Freeform=freeform.Geometry};
            else if(sketch.Ellipses.FirstOrDefault(c=>c.Id==e.Entity) is {} ellipse&&!ellipse.IsConstruction)
                curve=new(ellipse.Geometry.At(0),ellipse.Geometry.At(1)){Ellipse=ellipse.Geometry};
            else if(sketch.ExpressionCurves.FirstOrDefault(c=>c.Id==e.Entity) is {} expression&&!expression.IsConstruction)
            {
                SketchAssociativeEndpoints.RequireSolved(sketch,curve:e.Entity);
                curve=new(expression.Geometry.At(0),expression.Geometry.At(1)){Expression=expression.Geometry};
            }
            else throw CadMessage.Failure("Db.ExplicitlySelectedPathCurveMissing","An explicitly selected path curve is missing, construction-only or unsupported.");
            return e.Reverse?curve.Reversed():curve;
        }).ToImmutableArray();
        var result=new SweepPath(curves,sketch.Plane){Source=this with{Revision=sketch.Revision}};result.Validate();return result;
    }
}

public static class GuidedAuthoringSources
{
    public static bool HasUnavailableEntities(DocumentSnapshot doc,GeometryRecipe recipe)
    {
        if(recipe is SweepRecipe sweep)
        {
            if(sweep.Section.Source?.HasUnavailableEntities(doc)==true||sweep.Options?.Stations.Any(s=>s.Section.Source?.HasUnavailableEntities(doc)==true)==true)return true;
            foreach(var source in new[]{sweep.Path.Source,sweep.Options?.Guide?.Source}.OfType<SketchPathReference>())if(Unavailable(doc,source))return true;
        }
        return recipe is LoftRecipe loft&&(loft.Channels.SelectMany(c=>c.Sources).OfType<SketchProfileReference>()
            .Any(s=>s.HasUnavailableEntities(doc))||LoftGuides(loft).Any(s=>Unavailable(doc,s)));
    }
    private static IEnumerable<SketchPathReference> LoftGuides(LoftRecipe loft)=>(loft.Options?.Guides??[]).Select(g=>g.Source).OfType<SketchPathReference>();
    private static bool Unavailable(DocumentSnapshot doc,SketchPathReference source)
    {
        if(!doc.Sketches.TryGetValue(source.Sketch,out var sketch))
            throw CadMessage.Failure("Db.SweepPathSketchMissing","The sweep path sketch is missing.");
        if(SketchNativeProjectionGeometry.HasStaleInputs(doc,source.Sketch))return true;
        var curves=sketch.Lines.Where(c=>!c.IsConstruction).Select(c=>c.Id)
            .Concat(sketch.Arcs.Where(c=>!c.IsConstruction).Select(c=>c.Id))
            .Concat(sketch.Beziers.Where(c=>!c.IsConstruction).Select(c=>c.Id))
            .Concat(sketch.Splines.Where(c=>!c.IsConstruction).Select(c=>c.Id)).Concat(sketch.Ellipses.Where(c=>!c.IsConstruction).Select(c=>c.Id)).Concat(sketch.Freeforms.Where(c=>!c.IsConstruction).Select(c=>c.Id))
            .Concat(sketch.ExpressionCurves.Where(c=>!c.IsConstruction).Select(c=>c.Id)).ToHashSet();
        return source.Edges.Any(e=>!curves.Contains(e.Entity));
    }
    public static IEnumerable<SketchId> Sketches(GeometryRecipe recipe)=>recipe switch
    {
        SweepRecipe r=>new[]{r.Section.Source?.SketchId,r.Path.Source?.Sketch,r.Options?.Guide?.Source?.Sketch}.Concat(r.Options?.Stations.Select(s=>s.Section.Source?.SketchId)??[]).OfType<SketchId>(),
        CurvePatternRecipe r=>new[]{r.Path.Source?.Sketch}.OfType<SketchId>(),
        RibRecipe r=>new[]{r.Path.Source?.Sketch}.OfType<SketchId>(),
        SheetMetalSketchedBendRecipe r=>[r.Sketch],
        FeaturePatternRecipe r=>r.Sketches(),
        LoftRecipe r=>r.Channels.SelectMany(c=>c.Sources).OfType<SketchProfileReference>().Select(s=>s.SketchId).Concat(LoftGuides(r).Select(s=>s.Sketch)),
        _=>[]
    };
    public static IEnumerable<SketchId> Sketches(FeatureDefinition feature)=>
        Sketches(feature.Recipe).Concat(feature.SketchSource is {} s?[s.SketchId]:[]).Distinct();
    private static AuthoringSection Resolve(DocumentSnapshot doc,DefinitionId part,AuthoringSection section)
    {
        if(section.Source is not {} source)return section;
        var resolved=(ExtrudeRecipe)source.Resolve(doc,part,new ExtrudeRecipe(section.Profile,1,section.Placement),refresh:true);
        return new(resolved.Profile,resolved.Placement){Source=source with{Revision=doc.Sketches[source.SketchId].Revision}};
    }
    public static GeometryRecipe Refresh(DocumentSnapshot doc,DefinitionId part,GeometryRecipe recipe)
    {
        GeometryRecipe result=recipe;
        if(recipe is SweepRecipe sweep)
            result=sweep with{Section=Resolve(doc,part,sweep.Section),Path=sweep.Path.Source?.Resolve(doc,part,refresh:true)??sweep.Path,
                Options=sweep.Options is {} options?options with{Guide=options.Guide?.Source?.Resolve(doc,part,refresh:true)??options.Guide,
                    Stations=options.Stations.Select(s=>s with{Section=Resolve(doc,part,s.Section)}).ToImmutableArray()}:null};
        else if(recipe is LoftRecipe loft)
        {
            var stations=loft.Stations.ToArray();var frames=new Dictionary<int,RigidTransform3d>();
            var channels=loft.Channels.Select(channel=>
            {
                if(channel.Sources.IsEmpty)return channel;
                var profiles=channel.Profiles.ToArray();var sources=channel.Sources.ToArray();
                for(int i=0;i<sources.Length;i++)if(sources[i] is {} source)
                {
                    var section=Resolve(doc,part,new(profiles[i],stations[i]){Source=source});
                    if(frames.TryGetValue(i,out var earlier)&&!DatumPlanes.SameFrame(earlier,section.Placement))
                        throw CadMessage.Failure("Db.LinkedBoundariesLoftStationDifferent","Linked boundaries at one loft station have different sketch planes.");
                    frames[i]=section.Placement;profiles[i]=section.Profile;sources[i]=section.Source;
                }
                return channel with{Profiles=profiles.ToImmutableArray(),Sources=sources.ToImmutableArray()};
            }).ToImmutableArray();
            foreach(var (i,frame) in frames)stations[i]=frame;
            result=loft with{Stations=stations.ToImmutableArray(),Channels=channels,
                Options=loft.Options is {Guides.IsEmpty:false} guided?guided with{Guides=guided.Guides.Select(g=>g.Source?.Resolve(doc,part,refresh:true)??g).ToImmutableArray()}:loft.Options};
        }
        result.Validate();return result;
    }
    public static void ValidateApplied(DocumentSnapshot doc,FeatureDefinition feature)
    {
        if(feature.Recipe is not (SweepRecipe or LoftRecipe))return;
        if(!feature.Inputs.IsEmpty||feature.SketchSource is not null)
            throw CadMessage.Failure("Db.GuidedSourceReferencesBelongRecipe","Guided source references belong to the recipe; feature body inputs must be empty.");
        // Even stale features retain valid source identities. Cache checks are required only for current outputs.
        foreach(var id in Sketches(feature.Recipe))if(!doc.Sketches.TryGetValue(id,out var s)||s.PartId!=feature.PartId)
            throw CadMessage.Failure("Db.GuidedSourceSketchMissingBelongs","A guided source sketch is missing or belongs to another part.");
        if(feature.IsStale)return;
        void Section(SketchProfile profile,RigidTransform3d placement,SketchProfileReference? source)
        {source?.ValidateCache(doc,feature with{Recipe=new ExtrudeRecipe(profile,1,placement),SketchSource=null});}
        if(feature.Recipe is SweepRecipe sweep)
        {
            Section(sweep.Section.Profile,sweep.Section.Placement,sweep.Section.Source);
            foreach(var s in sweep.Options?.Stations??[])Section(s.Section.Profile,s.Section.Placement,s.Section.Source);
            CheckPath(sweep.Path);CheckPath(sweep.Options?.Guide);
        }
        void CheckPath(SweepPath? path)
        {
            if(path?.Source is not {} source)return;
            var resolved=source.Resolve(doc,feature.PartId);
            if(!DatumPlanes.SameFrame(path.Placement,resolved.Placement)||!SketchMixedProfile.SameLoop(path.Curves,resolved.Curves))
                throw CadMessage.Failure("Db.CachedSweepPathDiffersSelected","Cached sweep path differs from its selected sketch entities.");
        }
        if(feature.Recipe is not LoftRecipe loft)return;
        foreach(var guide in loft.Options?.Guides??[])CheckPath(guide);
        foreach(var channel in loft.Channels)
            for(int i=0;i<channel.Sources.Length;i++)Section(channel.Profiles[i],loft.Stations[i],channel.Sources[i]);
    }
}
