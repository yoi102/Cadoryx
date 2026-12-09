using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): a pattern of features. Each seed is repeated on the body as its own add or
/// cut: a seed whose tool does not depend on the body (an extrusion to a distance, a revolution, a Boolean's tool bodies, a fill's standard
/// shape) has its tool moved to every copy and added or cut in one Boolean; a hole, or an extrusion that ends on the body (through all, up to
/// next, a plane, a face or a vertex), is made again at each copy, in the seed's own coordinates as the extrusion pattern does. The
/// result must stay one valid solid and change. No topology history is composed; the result says so.
/// </summary>
public sealed partial class OcctGeometryKernel:IFeaturePatternResolver
{
    private sealed class PatternSeed(GeometryRecipe template,bool fuse,Shape? tool,GeometryAssetRef input,GeometryAssetRef result) : IDisposable
    {
        public GeometryRecipe Template {get;}=template;
        public bool Fuse {get;}=fuse;
        /// <summary>The add or cut tool, when it does not depend on the body; null when the seed is made again at each copy.</summary>
        public Shape? Tool {get;}=tool;
        public GeometryAssetRef Input {get;}=input;
        public GeometryAssetRef Result {get;}=result;
        /// <summary>The material the seed added or cut: the difference of its result and its input.</summary>
        public Shape? Delta {get;set;}
        public void Dispose(){Tool?.Dispose();Delta?.Dispose();}
    }

    private GeometryResult EvaluateFeaturePattern(FeaturePatternRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        if(recipe.Templates.Any(t=>t is HoleRecipe {Thread.Representation:ThreadHoleRepresentation.Modeled}))
            throw CadMessage.Failure("Kernel.FeaturePatternModeledThread","A hole with modeled threads cannot be repeated by a feature pattern; repeat it with the hole's own pattern, or show its thread as cosmetic.");
        var seeds=new List<PatternSeed>();Shape? current=null;
        try
        {
            foreach(var (template,index) in recipe.Templates.Select((t,i)=>(t,i)))seeds.Add(PrepareSeed(template,recipe.SeedResults[index],assets,token));
            using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
            using(var map=TopologySnapshot.Create(source))
                if(map.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
                    throw CadMessage.Failure("Kernel.FeaturePatternNeedsOneSolid","A feature pattern is applied to a body of one solid.");
            Shape? shapeTool=null;
            try
            {
                var (_,instances)=LayOut(recipe,source,seeds,assets,token,out shapeTool);
                var skipped=recipe.Skipped.ToHashSet();
                var kept=instances.Where(i=>!skipped.Contains(i.Id)).ToList();
                if(kept.Count==0)throw CadMessage.Failure("Kernel.FeaturePatternNoCopies","The pattern makes no copy: every position is the seed's own, lies outside the region or was left out.");
                if(kept.Count>FeaturePatternRecipe.MaximumInstances)
                    throw CadMessage.Failure("Db.FeaturePatternTooManyCopies","The pattern would make more than 1024 copies, or its fill grid more than 20000 positions; make the spacing larger or the region smaller.");
                current=source.Clone();
                if(shapeTool is not null)current=Replace(current,ApplyTools(current,shapeTool,false,kept,recipe,token));
                else foreach(var seed in seeds)
                {
                    token.ThrowIfCancellationRequested();
                    current=Replace(current,seed.Tool is {} tool?ApplyTools(current,tool,seed.Fuse,kept,recipe,token):Replay(current,seed,kept,recipe,assets,token));
                }
            }
            finally{shapeTool?.Dispose();}
            token.ThrowIfCancellationRequested();
            using(var check=TopologySnapshot.Create(current))
            {
                int solids=check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                if(solids!=1)throw CadMessage.Failure("Kernel.FeaturePatternMustLeaveOneSolid","The copies must leave the body one solid; a copy added beside the body, or cuts that split it, are not allowed.");
            }
            if(!current.GetValidationReport(geometryChecks:true,exact:true).IsValid)
                throw CadMessage.Failure("Kernel.FeaturePatternInvalidResult","The copies do not give a valid exact solid; change the spacing or leave out the copies that touch.");
            double before=source.InspectVolumeProperties().Mass,after=current.InspectVolumeProperties().Mass;
            if(Math.Abs(after-before)<=Math.Max(1e-9,before*1e-12))
                throw CadMessage.Failure("Kernel.FeaturePatternDidNotChange","No copy reaches the body: the pattern does not change it.");
            using var stored=OcctGeometryBridge.StoreShape(current,assets);
            if(stored.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound))
                throw CadMessage.Failure("Kernel.FeaturePatternInvalidResult","The copies do not give a valid exact solid; change the spacing or leave out the copies that touch.");
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[new("HISTORY.UNSUPPORTED",
                "Feature pattern copies are added or cut as tools and replays; no original-to-final topology map is composed. Select final topology explicitly.")]);
        }
        finally
        {
            current?.Dispose();
            foreach(var seed in seeds)seed.Dispose();
        }
    }

    /// <summary>
    /// The reference point of the seeds and every copy the layout makes (those left out by hand included), a fill's fitted to its region;
    /// <paramref name="shapeTool"/> is a fill's standard shape, placed at the grid's origin, for the caller to dispose.
    /// </summary>
    private (Vector3d Anchor,IReadOnlyList<PatternInstance> Instances) LayOut(FeaturePatternRecipe recipe,Shape source,List<PatternSeed> seeds,
        IAssetStore assets,CancellationToken token,out Shape? shapeTool)
    {
        shapeTool=null;
        bool needsCentroid=recipe.ReferenceWorld is null&&recipe.Kind is FeaturePatternKind.Sketch or FeaturePatternKind.Table or FeaturePatternKind.Fill&&recipe.UsesSeeds;
        var anchor=recipe.ReferenceWorld??(needsCentroid?Centroid(seeds,assets,token):recipe.ApproximateAnchor()??Vector3d.Zero);
        if(recipe.Kind!=FeaturePatternKind.Fill)return (anchor,recipe.Instances(anchor));
        var (instances,tool,origin)=FillInstances(recipe,source,seeds,anchor,assets,token);shapeTool=tool;
        // A fill of standard shapes has no seed: its copies sit where the grid's origin is moved to.
        return (recipe.UsesSeeds?anchor:origin,instances);
    }

    /// <summary>
    /// The copies of a pattern for an editor (<see cref="IFeaturePatternResolver"/>): the reference point and every copy the layout makes,
    /// a fill's fitted to its region, those left out by hand included.
    /// </summary>
    public Task<FeaturePatternLayout> ResolveFeaturePatternAsync(FeaturePatternRecipe recipe,IAssetStore assets,CancellationToken token=default)
        =>Run(()=>
        {
            recipe.Validate();
            var seeds=new List<PatternSeed>();Shape? shapeTool=null;
            try
            {
                foreach(var (template,index) in recipe.Templates.Select((t,i)=>(t,i)))seeds.Add(PrepareSeed(template,recipe.SeedResults[index],assets,token));
                using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
                var (anchor,instances)=LayOut(recipe,source,seeds,assets,token,out shapeTool);
                return new FeaturePatternLayout(anchor,instances);
            }
            finally{shapeTool?.Dispose();foreach(var seed in seeds)seed.Dispose();}
        },token);

    private static Shape Replace(Shape old,Shape next){if(!ReferenceEquals(old,next))old.Dispose();return next;}

    private PatternSeed PrepareSeed(GeometryRecipe template,GeometryAssetRef result,IAssetStore assets,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch(template)
        {
            case ExtrudeRecipe {Options:{} options} extrusion:
            {
                bool fuse=options.Operation==ExtrusionOperation.Fuse;
                Shape? tool=null;
                if(options.Termination==ExtrusionTermination.Distance&&(options.Side!=ExtrusionSide.TwoSides||options.BackwardTermination==ExtrusionTermination.Distance))
                {
                    // The same tool the extrusion makes to a distance: it does not depend on the body.
                    double start=0,length=extrusion.Distance;
                    if(options.Side==ExtrusionSide.Negative)start=-length;
                    if(options.Side==ExtrusionSide.Symmetric)start=-length/2;
                    if(options.Side==ExtrusionSide.TwoSides){start=-options.Backward;length+=options.Backward;}
                    tool=Create(new ExtrudeRecipe(extrusion.Profile,length,extrusion.Placement*RigidTransform3d.Translate(0,0,start)),assets,token);
                }
                return new(template,fuse,tool,options.Source!,result);
            }
            case RevolveRecipe revolve:
            {
                var tool=BuildRevolve(revolve.Tool,token);
                if(!tool.GetValidationReport(geometryChecks:true,exact:true).IsValid||!tool.GetSelfInterferenceReport().IsClear)
                {tool.Dispose();throw CadMessage.Failure("Kernel.RevolutionInvalidGeometry","Revolution produced invalid or self-interfering exact geometry.");}
                return new(template,revolve.Operation==ExtrusionOperation.Fuse,tool,revolve.Source!,result);
            }
            case HoleRecipe hole:return new(template,false,null,hole.Source,result);
            case BooleanRecipe boolean:
            {
                var tools=boolean.Inputs.Skip(1).Select(g=>OcctGeometryBridge.ReadShape(g,assets)).ToList();
                Shape tool;
                if(tools.Count==1)tool=tools[0];
                else
                {
                    using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();builder.MakeCompound(compound);
                    foreach(var t in tools){builder.Add(compound,t);t.Dispose();}
                    tool=compound;
                }
                return new(template,boolean.Operation==BooleanOperation.Fuse,tool,boolean.Inputs[0],result);
            }
            default:FeaturePatternRecipe.RequireRepeatable(template);throw new InvalidOperationException();
        }
    }

    private static global::OCCT.gp_Trsf Motion(PatternInstance instance,FeaturePatternRecipe recipe,bool inverse=false)
    {
        if(instance.Mirror)
        {
            var frame=recipe.Layout!.Frame;var p=frame.Translation;var n=frame.Rotation.Rotate(Vector3d.UnitZ);
            return NativePlacement.PlaneMirror(p.X,p.Y,p.Z,n.X,n.Y,n.Z);
        }
        return OcctGeometryBridge.ToNative(inverse?instance.Motion.Inverse():instance.Motion);
    }

    /// <summary>The tool moved to every copy, added to or cut from the body in one Boolean.</summary>
    private static Shape ApplyTools(Shape current,Shape tool,bool fuse,IReadOnlyList<PatternInstance> kept,FeaturePatternRecipe recipe,CancellationToken token)
    {
        var tools=new List<Shape>(kept.Count);
        try
        {
            foreach(var instance in kept)
            {
                token.ThrowIfCancellationRequested();
                using var motion=Motion(instance,recipe);tools.Add(tool.Transformed(motion));
            }
            using var operation=NativeFeatureModeling.Boolean(fuse?FeatureBooleanOperation.Fuse:FeatureBooleanOperation.Cut,[current],tools,
                new FeatureModelingOptions{NonDestructive=true,RunParallel=false});
            token.ThrowIfCancellationRequested();
            return operation.RequireShape().Clone();
        }
        finally{foreach(var t in tools)t.Dispose();}
    }

    /// <summary>A hole or a body-dependent extrusion made again at each copy, one after the other.</summary>
    private Shape Replay(Shape current,PatternSeed seed,IReadOnlyList<PatternInstance> kept,FeaturePatternRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        var shape=current.Clone();
        try
        {
            foreach(var instance in kept)
            {
                token.ThrowIfCancellationRequested();
                Shape next;
                if(seed.Template is HoleRecipe hole)
                {
                    using var stored=OcctGeometryBridge.StoreShape(shape,assets);
                    using var drilled=EvaluateHole(HoleAt(hole,instance,recipe) with{Source=stored.Geometry},assets,token);
                    next=OcctGeometryBridge.ReadShape(drilled.Geometry,assets);
                }
                else
                {
                    var extrusion=(ExtrudeRecipe)seed.Template;
                    using var inverse=Motion(instance,recipe,true);using var localTarget=shape.Transformed(inverse);
                    using var operation=EvaluateExtrusion(extrusion,assets,token,localTarget);
                    using var localResult=OcctGeometryBridge.ReadShape(operation.Geometry,assets);
                    using var motion=Motion(instance,recipe);next=localResult.Transformed(motion);
                }
                shape.Dispose();shape=next;
            }
            return shape;
        }
        catch{shape.Dispose();throw;}
    }

    /// <summary>The seed hole at a copy: its frame moved, or reflected as the hole pattern reflects it (a proper frame, U and its coordinate flipped).</summary>
    private static HoleRecipe HoleAt(HoleRecipe hole,PatternInstance instance,FeaturePatternRecipe recipe)
    {
        if(!instance.Mirror)return hole with{Frame=instance.Motion*hole.Frame,Datum=null,DatumRevision=null};
        var frame=recipe.Layout!.Frame;var normal=frame.Rotation.Rotate(Vector3d.UnitZ);
        Vector3d Reflect(Vector3d v)=>v-normal*(2*v.Dot(normal));
        var point=frame.Translation+Reflect(hole.Frame.Translation-frame.Translation);
        var placement=DatumConstructions.Frame(point,Reflect(hole.Frame.Rotation.Rotate(Vector3d.UnitZ)),Reflect(hole.Frame.Rotation.Rotate(new(1,0,0)))*-1);
        return hole with{Frame=placement,Position=hole.Position with{X=-hole.Position.X},Datum=null,DatumRevision=null};
    }

    /// <summary>The material a seed added or cut, as the difference of its result and its input.</summary>
    private static Shape DeltaOf(PatternSeed seed,IAssetStore assets,CancellationToken token)
    {
        if(seed.Delta is {} known)return known;
        using var input=OcctGeometryBridge.ReadShape(seed.Input,assets);using var result=OcctGeometryBridge.ReadShape(seed.Result,assets);
        token.ThrowIfCancellationRequested();
        var delta=seed.Fuse?result.Cut(input):input.Cut(result);
        if(delta.InspectVolumeProperties().Mass<=1e-9)
        {delta.Dispose();throw CadMessage.Failure("Kernel.FeaturePatternSeedEmpty","A seed feature adds or cuts no material, so it has no centroid or footprint to repeat.");}
        seed.Delta=delta;return delta;
    }

    /// <summary>The centroid of all the material the seeds add or cut.</summary>
    private static Vector3d Centroid(IReadOnlyList<PatternSeed> seeds,IAssetStore assets,CancellationToken token)
    {
        double mass=0;var moment=Vector3d.Zero;
        foreach(var seed in seeds)
        {
            var properties=DeltaOf(seed,assets,token).InspectVolumeProperties();
            mass+=properties.Mass;moment+=new Vector3d(properties.CenterOfMass.X,properties.CenterOfMass.Y,properties.CenterOfMass.Z)*properties.Mass;
        }
        return moment/mass;
    }

    /// <summary>
    /// The copies of a fill pattern: the grid's positions over the region whose footprint, seen along the plane's normal, lies inside the
    /// region and no nearer to its boundary than the margin. The footprint is the material the seeds add or cut, or the standard shape's
    /// cut. A footprint is tested exactly: its distance to the walls standing on the boundary (equal to the distance seen in the plane),
    /// then one of its points against the region.
    /// </summary>
    private (IReadOnlyList<PatternInstance> Instances,Shape? ShapeTool,Vector3d Origin) FillInstances(FeaturePatternRecipe recipe,Shape source,IReadOnlyList<PatternSeed> seeds,
        Vector3d anchor,IAssetStore assets,CancellationToken token)
    {
        var fill=recipe.Fill!;var normal=fill.Plane.Rotation.Rotate(Vector3d.UnitZ).Normalized();
        var box=source.GetBoundingBox();
        double size=new Vector3d(box.Maximum.X-box.Minimum.X,box.Maximum.Y-box.Minimum.Y,box.Maximum.Z-box.Minimum.Z).Length;
        double reachOut=2*size+10;
        using var region=fill.Region is null?FindRegionFace(source,fill.Inside,normal,size,token):RegionFace(fill);
        var regionBox=region.GetBoundingBox();
        Vector3d origin;
        if(recipe.UsesSeeds)origin=anchor-normal*(anchor-fill.Plane.Translation).Dot(normal);
        else
        {
            var centre=region.InspectProperties(MassPropertyKind.Area).CenterOfMass;
            var c=new Vector3d(centre.X,centre.Y,centre.Z);origin=c-normal*(c-fill.Plane.Translation).Dot(normal);
        }
        double reach=0;
        foreach(var x in new[]{regionBox.Minimum.X,regionBox.Maximum.X})foreach(var y in new[]{regionBox.Minimum.Y,regionBox.Maximum.Y})foreach(var z in new[]{regionBox.Minimum.Z,regionBox.Maximum.Z})
            reach=Math.Max(reach,(new Vector3d(x,y,z)-origin).Length);
        var axes=fill.Plane.Rotation*Quaterniond.FromAxisAngle(Vector3d.UnitZ,fill.AngleRadians);
        Shape? shapeTool=null;var footprints=new List<Shape>();
        try
        {
            if(!recipe.UsesSeeds)
            {
                double r=fill.Size/2;
                var profile=fill.Shape switch
                {
                    PatternFillShape.Circle=>SketchProfile.FromCircle(new(0,0),r),
                    PatternFillShape.Square=>new SketchProfile([new(-r,-r),new(r,-r),new(r,r),new(-r,r)]),
                    _=>new SketchProfile(Enumerable.Range(0,fill.Sides).Select(k=>new Point2d(r*Math.Cos(Math.Tau*k/fill.Sides),r*Math.Sin(Math.Tau*k/fill.Sides))).ToImmutableArray())
                };
                shapeTool=Create(new ExtrudeRecipe(profile,reachOut,new RigidTransform3d(origin,axes)*RigidTransform3d.Translate(0,0,-reachOut)),assets,token);
                footprints.Add(shapeTool);
            }
            else foreach(var seed in seeds)footprints.Add(DeltaOf(seed,assets,token));
            using var walls=Walls(region,normal,reachOut);
            var list=new List<PatternInstance>();
            foreach(var (id,u,v) in fill.Lattice(reach))
            {
                token.ThrowIfCancellationRequested();
                var offset=axes.Rotate(new(u,v,0));
                if(recipe.UsesSeeds&&offset.Length<1e-9)continue;
                var instance=new PatternInstance(id,new(offset,Quaterniond.Identity));
                if(FitsRegion(footprints,instance,recipe,region,regionBox,normal,walls,fill.Margin,reachOut))list.Add(instance);
                if(list.Count>FeaturePatternRecipe.MaximumInstances)
                    throw CadMessage.Failure("Db.FeaturePatternTooManyCopies","The pattern would make more than 1024 copies, or its fill grid more than 20000 positions; make the spacing larger or the region smaller.");
            }
            return (list,shapeTool,origin);
        }
        catch{shapeTool?.Dispose();throw;}
    }

    private static bool FitsRegion(IReadOnlyList<Shape> footprints,PatternInstance instance,FeaturePatternRecipe recipe,Shape region,ModelBounds regionBox,
        Vector3d normal,Shape walls,double margin,double reach)
    {
        using var motion=Motion(instance,recipe);
        // Seen along a normal on a world axis, a footprint whose box is clear of the region's box across that axis is outside it.
        int axis=Math.Abs(normal.X)>1-1e-12?0:Math.Abs(normal.Y)>1-1e-12?1:Math.Abs(normal.Z)>1-1e-12?2:-1;
        foreach(var footprint in footprints)
        {
            using var moved=footprint.Transformed(motion);
            if(axis>=0)
            {
                var box=moved.GetBoundingBox();
                if(axis!=0&&(box.Maximum.X<regionBox.Minimum.X||box.Minimum.X>regionBox.Maximum.X)||
                    axis!=1&&(box.Maximum.Y<regionBox.Minimum.Y||box.Minimum.Y>regionBox.Maximum.Y)||
                    axis!=2&&(box.Maximum.Z<regionBox.Minimum.Z||box.Minimum.Z>regionBox.Maximum.Z))return false;
            }
            if(moved.DistanceTo(walls).Distance<margin+1e-6)return false;
            var vertices=moved.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
            try
            {
                if(vertices.Length==0)return false;
                using var vertex=global::OCCT.TopoDSFunctions.Vertex(vertices[0]);using var p=global::OCCT.BRep_Tool.Pnt(vertex);
                if(OnFace(region,new(p.X(),p.Y(),p.Z()),2*reach) is null)return false;
            }
            finally{foreach(var v in vertices)v?.Dispose();}
        }
        return true;
    }

    /// <summary>The walls standing on the region's boundary, reaching past the body on both sides of its plane.</summary>
    private static Shape Walls(Shape region,Vector3d normal,double reach)
    {
        var edges=region.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try
        {
            using var builder=new global::OCCT.BRep_Builder();using var compound=new global::OCCT.TopoDS_Compound();builder.MakeCompound(compound);
            foreach(var edge in edges)builder.Add(compound,edge);
            using var lowered=compound.Translated(-normal.X*reach,-normal.Y*reach,-normal.Z*reach);
            using var direction=new global::OCCT.gp_Vec(normal.X*2*reach,normal.Y*2*reach,normal.Z*2*reach);
            return lowered.Extrude(direction);
        }
        finally{foreach(var e in edges)e?.Dispose();}
    }

    private static Shape RegionFace(PatternFill fill)
    {
        using var profile=OcctSketchProfileGeometry.CreateFace(fill.Profile!,false);
        using var placement=OcctGeometryBridge.ToNative(fill.Plane);
        return profile.Transformed(placement);
    }

    /// <summary>The planar face of the body through the picked point, facing the picked way; found again at every recompute.</summary>
    private static Shape FindRegionFace(Shape source,Vector3d inside,Vector3d normal,double size,CancellationToken token)
    {
        var faces=source.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);Shape? found=null;
        try
        {
            double tolerance=Math.Max(1e-6,size*1e-7);
            foreach(var face in faces)
            {
                token.ThrowIfCancellationRequested();
                if(face.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)continue;
                if(OnFace(face,inside,tolerance) is not {} hit||hit.Normal.Dot(normal)<1-1e-9)continue;
                if(found is not null)throw CadMessage.Failure("Kernel.FeaturePatternFillFaceMissing","The face the fill pattern fills is no longer on the body; pick the face again.");
                found=face.Clone();
            }
            return found??throw CadMessage.Failure("Kernel.FeaturePatternFillFaceMissing","The face the fill pattern fills is no longer on the body; pick the face again.");
        }
        catch{found?.Dispose();throw;}
        finally{foreach(var face in faces)face?.Dispose();}
    }
}
