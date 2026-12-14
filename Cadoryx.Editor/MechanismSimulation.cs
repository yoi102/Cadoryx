using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Editor;

public sealed record MechanismCollision(int Frame,double DriverValue,BodyPairFinding Finding);
public sealed record MechanismStudy(ImmutableArray<MechanismFrame> Frames,ImmutableArray<MechanismCollision> Collisions)
{
    public MechanismCollision? First=>Collisions.IsEmpty?null:Collisions[0];
}

/// <summary>Kinematic sweep plus exact interference at every frame. Only pairs involving a moving instance are tested,
/// and pairs already interfering at the home pose are reported once rather than as motion collisions.</summary>
public static class MechanismSimulation
{
    public static IReadOnlyList<GeometryInstance> Instances(DocumentSnapshot snapshot,MechanismFrame? frame=null)
    {
        var result=new List<GeometryInstance>();
        foreach(var occurrence in snapshot.EnumerateOccurrences())
        {
            // A suppressed instance is out of the model and collides with nothing.
            if(occurrence.IsSuppressed||snapshot.Definitions[occurrence.DefinitionId] is not PartDefinition part)continue;
            var world=frame is not null&&frame.Motions.TryGetValue(occurrence.Path,out var motion)?motion*occurrence.WorldTransform:occurrence.WorldTransform;
            foreach(var id in part.Bodies)
            {
                var body=snapshot.Bodies[id];
                if(body.Geometry.Kind is BodyKind.Solid or BodyKind.Compound)result.Add(new(occurrence.Path,id,body.Geometry,world));
            }
        }
        return result;
    }

    public static async Task<MechanismStudy> RunAsync(DocumentSnapshot snapshot,IGeometryReviewKernel review,IAssetStore assets,
        Guid driver,double from,double to,int steps,bool checkCollisions,CancellationToken token=default,IProgress<int>? progress=null)
    {
        var frames=snapshot.Mechanisms.Sweep(snapshot,driver,from,to,steps);
        if(!checkCollisions)return new(frames,[]);
        double tolerance=snapshot.Settings.LinearToleranceMm;
        static string Key(BodyPairFinding f)=>string.Join("|",new[]{f.First.Path+"/"+f.First.BodyId,f.Second.Path+"/"+f.Second.BodyId}.Order(StringComparer.Ordinal));
        var home=await review.CheckInterferenceCandidatesAsync(Instances(snapshot),tolerance,assets,token).ConfigureAwait(false);
        var initial=home.Pairs.Where(p=>p.Relation is BodyPairRelation.Interfering or BodyPairRelation.Contained).Select(Key).ToHashSet();
        var collisions=ImmutableArray.CreateBuilder<MechanismCollision>();
        for(int i=0;i<frames.Length;i++)
        {
            token.ThrowIfCancellationRequested();progress?.Report(i);
            var moving=frames[i].Motions.Keys.ToHashSet();
            if(moving.Count==0)continue;
            var report=await review.CheckInterferenceCandidatesAsync(Instances(snapshot,frames[i]),tolerance,assets,token).ConfigureAwait(false);
            foreach(var pair in report.Pairs.Where(p=>p.Relation is BodyPairRelation.Interfering or BodyPairRelation.Contained&&
                (moving.Contains(p.First.Path)||moving.Contains(p.Second.Path))&&!initial.Contains(Key(p))))
                collisions.Add(new(i,frames[i].DriverValue,pair));
        }
        return new(frames,collisions.ToImmutable());
    }
}
