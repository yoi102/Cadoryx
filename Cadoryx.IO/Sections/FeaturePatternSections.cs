using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// A pattern of features (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09). The recipe's sources are the body's result, the
/// seeds' results and then each seed recipe's own sources, in that order; each seed recipe is kept without its sources and with their count.
/// </summary>
[MessagePackObject]
public sealed record PackFeaturePattern([property:Key(0)] int Kind,[property:Key(1)] Guid[] Seeds,[property:Key(2)] PackRecipe[] Templates,
    [property:Key(3)] int[] TemplateSources,[property:Key(4)] PackRepetition? Layout,[property:Key(5)] PackTransform? LayoutFrame,
    [property:Key(6)] PackPatternSecond? Second,[property:Key(7)] PackPatternSketch? Sketch,[property:Key(8)] PackPatternTable? Table,
    [property:Key(9)] PackPatternFill? Fill,[property:Key(10)] int Reference,[property:Key(11)] double[]? ReferencePoint,[property:Key(12)] Guid[] Skipped);
[MessagePackObject]
public sealed record PackPatternSecond([property:Key(0)] double[] Direction,[property:Key(1)] int Count,[property:Key(2)] double Spacing,
    [property:Key(3)] Guid[] CopyIds,[property:Key(4)] bool Symmetric,[property:Key(5)] bool SeedOnly);
[MessagePackObject]
public sealed record PackPatternSketch([property:Key(0)] Guid Sketch,[property:Key(1)] Guid Revision,[property:Key(2)] int Use,[property:Key(3)] PackTransform Plane,
    [property:Key(4)] Guid[] SiteIds,[property:Key(5)] double[][] SitePositions);
[MessagePackObject]
public sealed record PackPatternTable([property:Key(0)] PackTransform Frame,[property:Key(1)] Guid[] RowIds,[property:Key(2)] double[][] Rows,
    [property:Key(3)] Guid? Datum,[property:Key(4)] Guid? DatumRevision,[property:Key(5)] Guid? Sketch,[property:Key(6)] Guid? SketchRevision);
[MessagePackObject]
public sealed record PackPatternFill([property:Key(0)] int Grid,[property:Key(1)] double Spacing,[property:Key(2)] double Margin,[property:Key(3)] double Angle,
    [property:Key(4)] int Shape,[property:Key(5)] double Size,[property:Key(6)] int Sides,[property:Key(7)] Guid IdBase,[property:Key(8)] PackTransform Plane,
    [property:Key(9)] double[] Inside,[property:Key(10)] PackSketchProfileReference? Region,[property:Key(11)] PackRecipe? Profile);

internal static partial class MessagePackSections
{
    private static InvalidDataException FeaturePatternCorrupt()=>new CadMessage("IO.MalformedFeaturePattern","Malformed feature pattern.").Corrupt();
    private static double[] PatternVector(Vector3d v)=>[v.X,v.Y,v.Z];
    private static Vector3d PatternVector(double[]? v)=>v is {Length:3}?new(v[0],v[1],v[2]):throw FeaturePatternCorrupt();

    private static PackRecipe PackFeaturePatternRecipe(FeaturePatternRecipe recipe)
    {
        var templates=recipe.Templates.Select(R).ToArray();
        for(int i=0;i<templates.Length;i++)
            if(templates[i].Sources.Length!=recipe.Templates[i].AssetInputs.Count())throw new NotSupportedException("A seed recipe's sources cannot be persisted in order.");
        PackRepetition? layout=null;PackTransform? frame=null;
        if(recipe.Layout is {} l){var packed=R(l);layout=packed.Repetition;frame=packed.Placement;}
        var pattern=new PackFeaturePattern((int)recipe.Kind,recipe.Seeds.Select(s=>s.Value).ToArray(),templates.Select(t=>t with{Sources=[]}).ToArray(),
            templates.Select(t=>t.Sources.Length).ToArray(),layout,frame,
            recipe.Second is {} s?new(PatternVector(s.Direction),s.Count,s.Spacing,s.CopyIds.ToArray(),s.Symmetric,s.SeedOnly):null,
            recipe.Sketch is {} k?new(k.Sketch.Value,k.Revision,(int)k.Use,T(k.Plane),k.Sites.Select(x=>x.Id).ToArray(),k.Sites.Select(x=>PatternVector(x.Position)).ToArray()):null,
            recipe.Table is {} t?new(T(t.Frame),t.Rows.Select(r=>r.Id).ToArray(),t.Rows.Select(r=>new[]{r.X,r.Y,r.AngleRadians}).ToArray(),t.Datum,t.DatumRevision,t.Sketch?.Value,t.SketchRevision):null,
            recipe.Fill is {} f?new((int)f.Grid,f.Spacing,f.Margin,f.AngleRadians,(int)f.Shape,f.Size,f.Sides,f.IdBase,T(f.Plane),PatternVector(f.Inside),
                f.Region is {} region?GuidedSource(region):null,f.Profile is {} profile?GuidedProfile(profile):null):null,
            (int)recipe.Reference,recipe.ReferencePoint is {} point?PatternVector(point):null,recipe.Skipped.ToArray());
        return new("feature-pattern",[],null,recipe.AssetInputs.Select(G).ToArray(),[],0,FeaturePattern:pattern);
    }

    private static FeaturePatternRecipe ReadFeaturePatternRecipe(PackRecipe recipe)
    {
        var p=recipe.FeaturePattern!;
        if(p.Seeds is null||p.Templates is null||p.TemplateSources is null||p.Skipped is null||p.Seeds.Length!=p.Templates.Length||
            p.Templates.Length!=p.TemplateSources.Length||p.Seeds.Length>FeaturePatternRecipe.MaximumSeeds||p.TemplateSources.Any(n=>n<0||n>256)||
            recipe.Placement is not null||recipe.Numbers is not {Length:0}||recipe.Profile is not {Length:0}||recipe.Operation!=0||recipe.Sources is null||
            recipe.Sources.Length!=1+p.Seeds.Length+p.TemplateSources.Sum()||
            recipe.Repetition is not null||recipe.Hole is not null||recipe.HolePattern is not null||recipe.ExtrusionPattern is not null||recipe.Extrusion is not null||
            recipe.Guided is not null||recipe.FaceFeature is not null||recipe.RevolveAxis is not null||recipe.Holes is not null||recipe.PolygonHoles is not null||
            recipe.MixedCurves is not null||recipe.MixedHoles is not null||recipe.Islands is not null||recipe.SplineControls is not null||recipe.SplineHoles is not null||
            recipe.ContourLocal is not null||recipe.FaceEdit is not null||recipe.PathSource is not null||
            p.Templates.Any(t=>t is null||t.Sources is not {Length:0}||t.FeaturePattern is not null||t.ExtrusionPattern is not null||t.HolePattern is not null||t.Repetition is not null)||
            (p.Layout is null)!=(p.LayoutFrame is null)||!Enum.IsDefined((FeaturePatternKind)p.Kind)||!Enum.IsDefined((PatternReferenceKind)p.Reference))
            throw FeaturePatternCorrupt();
        var source=G(recipe.Sources[0]);
        var results=recipe.Sources.Skip(1).Take(p.Seeds.Length).Select(G).ToImmutableArray();
        var templates=ImmutableArray.CreateBuilder<GeometryRecipe>();int at=1+p.Seeds.Length;
        for(int i=0;i<p.Templates.Length;i++)
        {
            templates.Add(R(p.Templates[i] with{Sources=recipe.Sources.Skip(at).Take(p.TemplateSources[i]).ToArray()}));
            at+=p.TemplateSources[i];
        }
        var layout=p.Layout is null?null:ReadRepetition(new("repetition",[],p.LayoutFrame,[recipe.Sources[0]],[],0,Repetition:p.Layout)) with{Source=source};
        PatternSecondDirection? second=null;
        if(p.Second is {} s)
        {
            if(s.CopyIds is null)throw FeaturePatternCorrupt();
            second=new(PatternVector(s.Direction),s.Count,s.Spacing,s.CopyIds.ToImmutableArray(),s.Symmetric,s.SeedOnly);
        }
        PatternSketchSource? sketch=null;
        if(p.Sketch is {} k)
        {
            if(k.Plane is null||k.SiteIds is null||k.SitePositions is null||k.SiteIds.Length!=k.SitePositions.Length||k.SiteIds.Length>PatternSketchSource.MaximumSites)
                throw FeaturePatternCorrupt();
            sketch=new(new(k.Sketch),k.Revision,(PatternSketchSites)k.Use,T(k.Plane),k.SiteIds.Zip(k.SitePositions).Select(x=>new PatternSite(x.First,PatternVector(x.Second))).ToImmutableArray());
        }
        PatternTable? table=null;
        if(p.Table is {} t)
        {
            if(t.Frame is null||t.RowIds is null||t.Rows is null||t.RowIds.Length!=t.Rows.Length||t.Rows.Length>FeaturePatternRecipe.MaximumInstances||t.Rows.Any(r=>r is not {Length:3}))
                throw FeaturePatternCorrupt();
            table=new(T(t.Frame),t.RowIds.Zip(t.Rows).Select(x=>new PatternTableRow(x.First,x.Second[0],x.Second[1],x.Second[2])).ToImmutableArray(),
                t.Datum,t.DatumRevision,t.Sketch is {} id?new SketchId(id):null,t.SketchRevision);
        }
        PatternFill? fill=null;
        if(p.Fill is {} f)
        {
            if(f.Plane is null||(f.Region is null)!=(f.Profile is null))throw FeaturePatternCorrupt();
            fill=new((PatternFillGrid)f.Grid,f.Spacing,f.Margin,f.Angle,(PatternFillShape)f.Shape,f.Size,f.Sides,f.IdBase,T(f.Plane),PatternVector(f.Inside),
                f.Region is {} region?GuidedSource(region):null,f.Profile is {} profile?GuidedProfile(profile):null);
        }
        var result=new FeaturePatternRecipe(source,(FeaturePatternKind)p.Kind,p.Seeds.Select(id=>new FeatureId(id)).ToImmutableArray(),templates.ToImmutable(),results)
        {
            Layout=layout,Second=second,Sketch=sketch,Table=table,Fill=fill,Reference=(PatternReferenceKind)p.Reference,
            ReferencePoint=p.ReferencePoint is null?null:PatternVector(p.ReferencePoint),Skipped=p.Skipped.ToImmutableArray()
        };
        result.Validate();return result;
    }

    /// <summary>The pattern with the exact geometry records of the file's geometry table, in the order the recipe lists its sources.</summary>
    internal static FeaturePatternRecipe RestoreFeaturePatternGeometry(FeaturePatternRecipe recipe,GeometryAssetRef[] inputs)
    {
        int at=1+recipe.Seeds.Length;var templates=ImmutableArray.CreateBuilder<GeometryRecipe>();
        foreach(var template in recipe.Templates)
        {
            int count=template.AssetInputs.Count();var slice=inputs.Skip(at).Take(count).ToArray();at+=count;
            templates.Add(template switch
            {
                HoleRecipe hole=>hole with{Source=slice[0]},
                BooleanRecipe boolean=>boolean with{Inputs=slice.ToImmutableArray()},
                RevolveRecipe revolve=>revolve with{Source=revolve.Source is null?null:slice[0]},
                ExtrudeRecipe {Options:{} options} extrusion=>extrusion with{Options=options with
                    {Source=options.Source is null?null:slice[0],
                     LimitGeometry=options.LimitGeometry is null?null:slice[options.Source is null?0:1],
                     FromSurface=options.FromSurface is {} fromSurface?fromSurface with{Geometry=slice[^1]}:null}},
                _=>template
            });
        }
        return recipe with{Source=inputs[0],SeedResults=inputs.Skip(1).Take(recipe.Seeds.Length).ToImmutableArray(),Templates=templates.ToImmutable(),
            Layout=recipe.Layout is {} layout?layout with{Source=inputs[0]}:null};
    }
}
