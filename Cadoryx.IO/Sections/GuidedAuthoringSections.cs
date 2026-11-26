using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.IO.Sections;

internal static partial class MessagePackSections
{
    private static PackSketchProfileReference GuidedSource(SketchProfileReference s)=>new(s.SketchId.Value,s.Revision,s.Lines.Select(id=>id.Value).ToArray(),
        s.CircleId?.Value,s.HoleCircleIds.Select(id=>id.Value).ToArray(),s.PolygonHoleLines.Select(h=>h.Select(id=>id.Value).ToArray()).ToArray(),
        s.ArcId?.Value,s.MixedBoundaryIds.Select(id=>id.Value).ToArray(),s.MixedHoleIds.Select(h=>h.Select(id=>id.Value).ToArray()).ToArray(),
        s.IslandCircleIds.Select(id=>id.Value).ToArray(),s.IslandPolygonLines.Select(h=>h.Select(id=>id.Value).ToArray()).ToArray(),
        s.IslandMixedIds.Select(h=>h.Select(id=>id.Value).ToArray()).ToArray(),s.BezierId?.Value,s.SplineId?.Value,
        s.HoleSplineIds.Select(id=>id.Value).ToArray(),s.Regions.Select(PackRegion).ToArray());
    private static SketchProfileReference GuidedSource(PackSketchProfileReference s)
    {
        if(s.Lines is null||s.PolygonHoles?.Any(h=>h is null)==true||s.MixedHoles?.Any(h=>h is null)==true||
            s.IslandPolygons?.Any(h=>h is null)==true||s.IslandMixed?.Any(h=>h is null)==true)
            throw new CadMessage("IO.MalformedGuidedProfileSelection","Malformed guided profile selection.").Corrupt();
        ImmutableArray<SketchEntityId> Ids(Guid[]? values)=>(values??[]).Select(id=>new SketchEntityId(id)).ToImmutableArray();
        ImmutableArray<ImmutableArray<SketchEntityId>> Groups(Guid[][]? values)=>(values??[]).Select(Ids).ToImmutableArray();
        return new(new(s.Sketch),s.Revision,Ids(s.Lines),s.Circle is {} c?new SketchEntityId(c):null,Ids(s.Holes),Groups(s.PolygonHoles))
        {ArcId=s.Arc is {} a?new SketchEntityId(a):null,BezierId=s.Bezier is {} b?new SketchEntityId(b):null,
            SplineId=s.Spline is {} spline?new SketchEntityId(spline):null,MixedBoundaryIds=Ids(s.MixedBoundary),MixedHoleIds=Groups(s.MixedHoles),
            IslandCircleIds=Ids(s.IslandCircles),IslandPolygonLines=Groups(s.IslandPolygons),IslandMixedIds=Groups(s.IslandMixed),
            HoleSplineIds=Ids(s.HoleSplines),Regions=(s.Regions??[]).Select(region=>UnpackRegion(region)).ToImmutableArray()};
    }
    private static PackRecipe GuidedProfile(SketchProfile profile)=>R(new ExtrudeRecipe(profile,1,RigidTransform3d.Identity));
    private static SketchProfile GuidedProfile(PackRecipe payload)
    {
        if(payload is null||!payload.Kind.StartsWith("extrude",StringComparison.Ordinal)||payload.Guided is not null||
            payload.Extrusion is not null||payload.Repetition is not null||payload.Hole is not null||payload.Sources.Length!=0)
            throw new CadMessage("IO.GuidedSectionPayloadPlainProfile","A guided section payload must be a plain profile.").Corrupt();
        if(R(payload) is not ExtrudeRecipe {Distance:1,Placement:var frame} recipe||frame!=RigidTransform3d.Identity)
            throw new CadMessage("IO.UnexpectedSectionWrapperParameters","Unexpected section wrapper parameters.").Corrupt();
        recipe.Profile.Validate();return recipe.Profile;
    }
    private static PackRecipe PackGuided(SweepRecipe recipe)
    {
        recipe.Validate();return new("sweep",[],null,[],[],0,Guided:new(new(GuidedProfile(recipe.Section.Profile),T(recipe.Section.Placement),
            recipe.Path.Curves.Select(PackCurve).ToArray(),T(recipe.Path.Placement),(int)recipe.Output,(int)recipe.Corner,
            recipe.Section.Source is {} source?GuidedSource(source):null,PathSource(recipe.Path),
            recipe.Options is {IsDefault:false} o?new((int)o.Orientation,o.EndScale,o.TwistAngle,o.Guide?.Curves.Select(PackCurve).ToArray(),o.Guide is {} guide?T(guide.Placement):null,
                o.Guide is null?null:PathSource(o.Guide),o.GuideScales,o.Stations.Select(s=>new PackSweepStation(s.AfterEdge,GuidedProfile(s.Section.Profile),T(s.Section.Placement),
                    s.Section.Source is {} at?GuidedSource(at):null)).ToArray(),
                o.Support is {} support?PackSupport(support):null):null)));
    }
    private static PackSketchPathReference? PathSource(SweepPath path)=>path.Source is {} s?
        new(s.Sketch.Value,s.Revision,s.Edges.Select(e=>e.Entity.Value).ToArray(),s.Edges.Select(e=>e.Reverse).ToArray()):null;
    private static SketchPathReference? PathSource(PackSketchPathReference? p)
    {
        if(p is null)return null;
        if(p.Entities is not {Length:>=1 and <=256}||p.Reverse is null||p.Reverse.Length!=p.Entities.Length)
            throw new CadMessage("IO.InvalidDirectedPathSourcePayload","Invalid directed path source payload.").Corrupt();
        return new(new(p.Sketch),p.Revision,p.Entities.Select((id,i)=>new SketchPathEdge(new(id),p.Reverse[i])).ToImmutableArray());
    }
    private static PackSweepSupport PackSupport(SweepSupport support)=>new((int)support.Kind,T(support.Frame),support.Radius,support.HalfAngle,
        support.Surface is {} s?new(s.UDegree,s.VDegree,s.UKnots.ToArray(),s.UMultiplicities.ToArray(),s.VKnots.ToArray(),s.VMultiplicities.ToArray(),s.UCount,
            s.Poles.SelectMany(p=>new[]{p.X,p.Y,p.Z}).ToArray(),s.Weights.IsEmpty?null:s.Weights.ToArray()):null);
    private static SweepSupport ReadSupport(PackSweepSupport support)
    {
        if(support.Surface is not {} s)return new((SweepSupportKind)support.Kind,T(support.Frame),support.Radius,support.HalfAngle);
        if(s.UKnots is null||s.VKnots is null||s.UMultiplicities is null||s.VMultiplicities is null||s.Poles is not {Length:>0}||s.Poles.Length%3!=0||
           s.Poles.Length>3*SweepSupportSurface.MaximumPoles||s.Weights is {Length:0})throw new CadMessage("IO.MalformedSweepSupportSurface","Malformed sweep support surface.").Corrupt();
        return new((SweepSupportKind)support.Kind,T(support.Frame),support.Radius,support.HalfAngle)
        {
            Surface=new(s.UDegree,s.VDegree,[..s.UKnots],[..s.UMultiplicities],[..s.VKnots],[..s.VMultiplicities],s.UCount,
                Enumerable.Range(0,s.Poles.Length/3).Select(i=>new Vector3d(s.Poles[3*i],s.Poles[3*i+1],s.Poles[3*i+2])).ToImmutableArray()){Weights=s.Weights is null?[]:[..s.Weights]}
        };
    }
    private static SweepOptions? ReadSweepOptions(PackSweepOptions? o)
    {
        if(o is null)return null;
        if((o.Guide is null)!=(o.GuideFrame is null)||o.Guide is null&&o.GuideSource is not null||o.Guide is {Length:<1 or >256}||o.Stations is not {Length:<=64}||o.Stations.Any(s=>s is null))
            throw new CadMessage("IO.MalformedSweepOptions","Malformed sweep options.").Corrupt();
        var options=new SweepOptions{Orientation=(SweepOrientation)o.Orientation,EndScale=o.EndScale,TwistAngle=o.TwistAngle,GuideScales=o.GuideScales,
            Guide=o.Guide is null?null:new SweepPath(o.Guide.Select(ReadCurve).ToImmutableArray(),T(o.GuideFrame!)){Source=PathSource(o.GuideSource)},
            Stations=o.Stations.Select(s=>new SweepStation(s.AfterEdge,new(GuidedProfile(s.Section),T(s.Frame)){Source=s.Source is {} at?GuidedSource(at):null})).ToImmutableArray(),
            Support=o.Support is {} support?ReadSupport(support):null};
        return options.IsDefault?throw new CadMessage("IO.EmptySweepOptions","Empty sweep options.").Corrupt():options;
    }
    private static LoftOptions? ReadLoftOptions(PackLoftOptions? o)
    {
        if(o is null)return null;
        if(o.Start is {Length:not 3}||o.End is {Length:not 3}||o.StartTangent is {Length:not 3}||o.EndTangent is {Length:not 3}||o.Guides is {Length:<1 or >64}||
            o.Guides?.Any(g=>g is null||g.Curves is not {Length:>=1 and <=256}||g.Frame is null)==true)throw new CadMessage("IO.MalformedLoftOptions","Malformed loft options.").Corrupt();
        var options=new LoftOptions(o.Start is {} a?new(a[0],a[1],a[2]):null,o.End is {} b?new(b[0],b[1],b[2]):null,(LoftSpacing)o.Spacing)
        {
            StartTangent=o.StartTangent is {} s?new(s[0],s[1],s[2]):null,EndTangent=o.EndTangent is {} e?new(e[0],e[1],e[2]):null,Continuity=(LoftContinuity)o.Continuity,
            Guides=(o.Guides??[]).Select(g=>new SweepPath(g.Curves.Select(ReadCurve).ToImmutableArray(),T(g.Frame)){Source=PathSource(g.Source)}).ToImmutableArray()
        };
        return options.IsDefault?throw new CadMessage("IO.EmptyLoftOptions","Empty loft options.").Corrupt():options;
    }
    private static PackRecipe PackGuided(LoftRecipe recipe)
    {
        recipe.Validate();return new("loft",[],null,[],[],0,Guided:new(Loft:new(recipe.Stations.Select(T).ToArray(),
            recipe.Channels.Select(c=>new PackLoftChannel(c.Id,c.Parent,c.Profiles.Select(GuidedProfile).ToArray(),
                c.Sources.IsEmpty?null:c.Sources.Select(s=>s is null?null:GuidedSource(s)).ToArray())).ToArray(),(int)recipe.Output,recipe.Ruled,
            recipe.Options is {IsDefault:false} o?new(o.StartPoint is {} a?[a.X,a.Y,a.Z]:null,o.EndPoint is {} b?[b.X,b.Y,b.Z]:null,(int)o.Spacing,
                o.StartTangent is {} s?[s.X,s.Y,s.Z]:null,o.EndTangent is {} e?[e.X,e.Y,e.Z]:null,(int)o.Continuity,
                o.Guides.IsEmpty?null:o.Guides.Select(g=>new PackLoftGuide(g.Curves.Select(PackCurve).ToArray(),T(g.Placement),PathSource(g))).ToArray()):null)));
    }
    private static GeometryRecipe ReadGuided(PackRecipe payload)
    {
        if(payload.Numbers.Length!=0||payload.Placement is not null||payload.Sources.Length!=0||payload.Profile.Length!=0||payload.Operation!=0||
            payload.Holes is not null||payload.PolygonHoles is not null||payload.MixedCurves is not null||payload.MixedHoles is not null||
            payload.Islands is not null||payload.SplineControls is not null||payload.SplineHoles is not null||payload.Repetition is not null||payload.Hole is not null||payload.Extrusion is not null)
            throw new CadMessage("IO.UnexpectedGuidedAuthoringCompanionPayload","Unexpected guided authoring companion payload.").Corrupt();
        var guided=payload.Guided!;GeometryRecipe recipe;
        if(payload.Kind=="sweep"&&guided.Sweep is {} s&&guided.Loft is null)
        {
            if(s.Path is not {Length:>=1 and <=256})throw new CadMessage("IO.InvalidDirectedSweepPathCount","Invalid directed sweep path count.").Corrupt();
            recipe=new SweepRecipe(new(GuidedProfile(s.Section),T(s.Frame)){Source=s.SectionSource is {} source?GuidedSource(source):null},
                new(s.Path.Select(ReadCurve).ToImmutableArray(),T(s.PathFrame)){Source=PathSource(s.PathSource)},(GuidedOutput)s.Output,(SweepCorner)s.Corner){Options=ReadSweepOptions(s.Options)};
        }
        else if(payload.Kind=="loft"&&guided.Loft is {} l&&guided.Sweep is null)
        {
            if(l.Stations is not {Length:>=1 and <=128}||l.Channels is not {Length:>=1 and <=64}||
                l.Channels.Any(c=>c is null||c.Profiles is null||c.Profiles.Length!=l.Stations.Length))
                throw new CadMessage("IO.InvalidLoftStationCorrespondenceCount","Invalid loft station/correspondence count.").Corrupt();
            recipe=new LoftRecipe(l.Stations.Select(T).ToImmutableArray(),l.Channels.Select(c=>new LoftChannel(c.Id,c.Parent,
                c.Profiles.Select(GuidedProfile).ToImmutableArray())
                {Sources=(c.Sources??[]).Select(s=>s is null?null:GuidedSource(s)).ToImmutableArray()}).ToImmutableArray(),(GuidedOutput)l.Output,l.Ruled){Options=ReadLoftOptions(l.Options)};
        }
        else throw new CadMessage("IO.GuidedRecipeKindBodyDisagree","Guided recipe kind and body disagree.").Corrupt();
        recipe.Validate();return recipe;
    }
    internal static ReadOnlyMemory<byte> UpgradeGuidedAuthoring(ReadOnlyMemory<byte> bytes)
    {
        if(Read<PackFeaturesV3>(bytes).Features.Any(f=>f.Recipe.Guided is not null||f.Recipe.Kind is "sweep" or "loft"))
            throw new CadMessage("IO.GuidedAuthoringLegacySchema","Guided authoring in legacy schema.").Corrupt();
        return bytes;
    }
}
