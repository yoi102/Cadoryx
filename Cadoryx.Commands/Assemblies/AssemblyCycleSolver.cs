using System.Collections.Immutable;
using System.Diagnostics;
using Cadoryx.Db;
using Strings=Cadoryx.Lang.Strings.Strings;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Commands.Assemblies;

/// <summary>
/// Bounded simultaneous rigid-pose solve on an isolated document candidate. Instances that cannot influence each other (no chain of
/// relations between them that avoids a fixed or pinned instance) are solved as separate blocks with their own budgets.
/// </summary>
internal static class AssemblyCycleSolver
{
    private sealed record Block(OccurrencePath[] Movable,AssemblyConstraint[] Relations,double[] X,double[,]? Jacobian);
    private sealed record BlockFailure(ImmutableArray<AssemblyConstraintId> Ids,string Message,AssemblySolveFailureReason Reason,ImmutableArray<AssemblyRelationResidual> Residuals=default);

    public static AssemblySolvePlan Plan(DocumentSnapshot document,CancellationToken cancellationToken=default,AssemblySolveOptions? options=null)
    {
        options??=new();options.Validate();cancellationToken.ThrowIfCancellationRequested();var budget=Stopwatch.StartNew();int iterations=0;
        var relations=document.AssemblyConstraints.Values.Where(c=>c.IsEnabled).OrderBy(c=>c.Id.Value).ToArray();
        var occurrences=document.EnumerateOccurrences().ToDictionary(o=>o.Path);
        var invalid=relations.Where(c=>c.Evaluate(document,occurrences).Status is AssemblyConstraintStatus.MissingInstance or
            AssemblyConstraintStatus.DefinitionChanged or AssemblyConstraintStatus.TopologyStale or
            AssemblyConstraintStatus.TopologyAnchorUnsupported).Select(c=>c.Id).ToImmutableArray();
        if(!invalid.IsEmpty)return Fail(invalid,AssemblySolveStatus.StaleOrUnsupported,Strings.AssemblySolveInvalidReference,AssemblySolveFailureReason.InvalidReference);
        var paths=relations.SelectMany(c=>c.SecondaryPath is {} b?new[]{c.PrimaryPath,b}:new[]{c.PrimaryPath})
            .Distinct().OrderBy(p=>p.ToString()).ToArray();
        if(paths.Length>options.MaxTotalInstances||relations.Length>options.MaxTotalRelations)return LimitFailure(relations);
        var fixedPaths=relations.Where(c=>c.Kind==AssemblyConstraintKind.Fixed).Select(c=>c.PrimaryPath).ToHashSet();
        var secondaries=relations.Where(c=>c.SecondaryPath is not null).Select(c=>c.SecondaryPath!).ToHashSet();
        var groups=Groups(paths,relations,_=>true);
        var roots=groups.Where(g=>!g.Any(fixedPaths.Contains)).Select(g=>g.FirstOrDefault(p=>!secondaries.Contains(p))??g[0]).ToImmutableArray();
        var pinned=fixedPaths.Concat(roots).ToHashSet();
        // Moving an ancestor would also move a supposedly fixed or gauge-pinned descendant.
        foreach(var path in pinned.ToArray())
            for(int length=1;length<path.Slots.Length;length++)
                pinned.Add(new OccurrencePath(path.DocumentId,path.Slots.Take(length)));
        var movable=paths.Where(p=>!pinned.Contains(p)).OrderBy(p=>p.Slots.Length).ThenBy(p=>p.ToString()).ToArray();
        foreach(var path in movable)
            if(!OccurrencePlacement.Resolve(document,path).CanMoveIndependently)
                return Fail(relations.Select(c=>c.Id).ToImmutableArray(),AssemblySolveStatus.Conflict,
                    Strings.AssemblySolveSharedParent,AssemblySolveFailureReason.SharedParent);
        // Every path of a relation is pinned or movable, and a pinned path never sits below a movable one, so the pose of each
        // relation path is either its initial world pose or its own variables: a pinned instance separates what it carries.
        var movableSet=movable.ToHashSet();
        var blockPaths=Groups(movable,relations.Where(c=>c.SecondaryPath is not null).ToArray(),p=>movableSet.Contains(p));
        var blockOf=new Dictionary<OccurrencePath,int>();
        for(int i=0;i<blockPaths.Count;i++)foreach(var p in blockPaths[i])blockOf[p]=i;
        int BlockOf(AssemblyConstraint c)=>blockOf.TryGetValue(c.PrimaryPath,out int a)?a:c.SecondaryPath is {} s&&blockOf.TryGetValue(s,out int b)?b:-1;
        var rigid=relations.Where(c=>BlockOf(c)<0).ToArray();
        var members=relations.Where(c=>BlockOf(c)>=0).ToLookup(BlockOf);
        foreach(var (block,index) in blockPaths.Select((b,i)=>(b,i)))
            if(block.Length>options.MaxInstances||members[index].Count()>options.MaxRelations)return LimitFailure(members[index]);
        var solved=new List<Block>();var target=new Dictionary<OccurrencePath,RigidTransform3d>();
        for(int index=0;index<blockPaths.Count;index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if(budget.Elapsed>options.TotalBudget)return TimeFailure(relations);
            var ordered=blockPaths[index].OrderBy(p=>p.Slots.Length).ThenBy(p=>p.ToString()).ToArray();
            var (block,failure)=Solve(document,occurrences,ordered,members[index].ToArray(),options,cancellationToken,ref iterations);
            if(failure is not null)
            {
                var failed=Fail(failure.Ids,AssemblySolveStatus.Conflict,failure.Message,failure.Reason);
                return failure.Residuals.IsDefault?failed:failed with{Report=failed.Report with{Residuals=failure.Residuals}};
            }
            solved.Add(block!);
            for(int i=0;i<ordered.Length;i++)target[ordered[i]]=Pose(occurrences[ordered[i]].WorldTransform,block!.X,i);
        }
        if(budget.Elapsed>options.TotalBudget)return TimeFailure(relations);
        var candidate=Place(document,movable,target);
        var placed=candidate.EnumerateOccurrences().ToDictionary(o=>o.Path);
        var checks=relations.Select(c=>(Constraint:c,Evaluation:c.Evaluate(candidate,placed))).ToArray();
        var details=checks.Select(v=>new AssemblyRelationResidual(v.Constraint.Id,v.Evaluation.ErrorMm,
            v.Evaluation.AngleErrorRad,v.Evaluation.Status)).ToImmutableArray();
        var failing=checks.Where(v=>v.Evaluation.Status!=AssemblyConstraintStatus.Satisfied)
            .Select(v=>v.Constraint.Id).ToImmutableArray();
        if(!failing.IsEmpty)
        {
            var failure=Fail(failing,AssemblySolveStatus.Conflict,Strings.AssemblySolveNoConvergence,AssemblySolveFailureReason.NoConvergence);
            return failure with{Report=failure.Report with{Residuals=details}};
        }
        try {candidate.Validate(validateReviewCache:false);}
        catch(CadValidationException error)
        {return Fail(relations.Select(c=>c.Id).ToImmutableArray(),AssemblySolveStatus.Conflict,error.Message,AssemblySolveFailureReason.InvalidCandidate);}
        // Freedom of each block, gathered per connected group of relations.
        var ranks=new int[solved.Count];var uncertain=new bool[solved.Count];var modes=new ImmutableArray<ImmutableArray<AssemblyInstanceMotion>>[solved.Count];
        var redundant=new HashSet<AssemblyConstraintId>();
        for(int index=0;index<solved.Count;index++)
        {
            var block=solved[index];var clock=Stopwatch.StartNew();var jacobian=block.Jacobian!;int columns=jacobian.GetLength(1);
            var analysis=AssemblyNumerics.Analyze(jacobian);ranks[index]=analysis.Rank;
            modes[index]=Modes(analysis.Nullspace,block.Movable);
            uncertain[index]=analysis.Uncertain||modes[index].Length!=columns-analysis.Rank;
            foreach(var relation in RelationRows(block.Relations))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if(budget.Elapsed>options.TotalBudget||clock.Elapsed>options.Budget)return TimeFailure(block.Relations);
                int rows=jacobian.GetLength(0);var reduced=new double[rows-relation.Count,columns];
                for(int row=0,to=0;row<rows;row++)
                {
                    if(row>=relation.Start&&row<relation.Start+relation.Count)continue;
                    for(int col=0;col<columns;col++)reduced[to,col]=jacobian[row,col];
                    to++;
                }
                if(AssemblyNumerics.Analyze(reduced,includeNullspace:false).Rank==analysis.Rank)redundant.Add(relation.Id);
            }
        }
        foreach(var relation in RelationRows(rigid))redundant.Add(relation.Id);
        var components=ImmutableArray.CreateBuilder<AssemblyComponentFreedom>();
        var relationGroups=relations.ToLookup(c=>c.PrimaryPath);
        foreach(var group in groups)
        {
            var inside=group.Where(blockOf.ContainsKey).Select(p=>blockOf[p]).Distinct().Order().ToArray();var members2=group.SelectMany(p=>relationGroups[p]).ToArray();
            int rank=inside.Sum(i=>ranks[i]),columns=inside.Sum(i=>solved[i].Movable.Length*6),rows=RelationRows(members2).Sum(r=>r.Count);
            bool degenerateDistance=members2.Any(c=>c.Kind==AssemblyConstraintKind.Distance&&c.TargetDistanceMm<1e-10&&c.Evaluate(candidate,placed).ErrorMm<1e-10);
            components.Add(new(group.ToImmutableArray(),rank,columns-rank,Math.Max(0,rows-rank),group.Any(fixedPaths.Contains))
                {RankUncertain=degenerateDistance||inside.Any(i=>uncertain[i]),NullspaceModes=[..inside.SelectMany(i=>modes[i])]});
        }
        var changed=relations.Where(c=>c.Evaluate(document,occurrences).Status!=AssemblyConstraintStatus.Satisfied)
            .Select(c=>c.Id).ToImmutableArray();
        var status=roots.IsEmpty&&components.All(c=>c.LocalFreedom==0&&!c.RankUncertain)?AssemblySolveStatus.Solved:
            AssemblySolveStatus.UnderConstrained;
        cancellationToken.ThrowIfCancellationRequested();
        if(budget.Elapsed>options.TotalBudget)return TimeFailure(relations);
        return new(candidate,new(status,changed,[],roots,status==AssemblySolveStatus.Solved?
            Strings.AssemblySolveLocallySatisfied:Strings.AssemblySolveLocalFreedom)
            {Iterations=iterations,ElapsedMs=budget.Elapsed.TotalMilliseconds,Residuals=details,Components=components.ToImmutable(),
                RedundantRelations=[..relations.Select(c=>c.Id).Where(redundant.Contains)]});

        AssemblySolvePlan Fail(ImmutableArray<AssemblyConstraintId> ids,AssemblySolveStatus status,string message,AssemblySolveFailureReason reason)=>
            new(document,new(status,[],ids,[],message){FailureReason=reason,Iterations=iterations,ElapsedMs=budget.Elapsed.TotalMilliseconds});
        AssemblySolvePlan TimeFailure(IEnumerable<AssemblyConstraint> of)=>Fail(of.Select(c=>c.Id).ToImmutableArray(),AssemblySolveStatus.Conflict,
            Strings.AssemblySolveTimeBudget,AssemblySolveFailureReason.TimeBudget);
        AssemblySolvePlan LimitFailure(IEnumerable<AssemblyConstraint> of)=>Fail(of.Select(c=>c.Id).ToImmutableArray(),AssemblySolveStatus.Conflict,
            Strings.AssemblySolveLimitExceeded,AssemblySolveFailureReason.LimitExceeded);
    }

    private static (Block? Block,BlockFailure? Failure) Solve(DocumentSnapshot document,IReadOnlyDictionary<OccurrencePath,CadOccurrence> occurrences,
        OccurrencePath[] movable,AssemblyConstraint[] relations,AssemblySolveOptions options,CancellationToken token,ref int iterations)
    {
        var budget=Stopwatch.StartNew();var index=movable.Select((p,i)=>(p,i)).ToDictionary(v=>v.p,v=>v.i);
        var initial=movable.Select(p=>occurrences[p].WorldTransform).ToArray();
        var ids=relations.Select(c=>c.Id).ToImmutableArray();
        BlockFailure Time()=>new(ids,Strings.AssemblySolveTimeBudget,AssemblySolveFailureReason.TimeBudget);
        RigidTransform3d World(OccurrencePath path,double[] x)=>index.TryGetValue(path,out int i)?Pose(initial[i],x,i):occurrences[path].WorldTransform;
        var rowsOf=RelationRows(relations).ToDictionary(r=>r.Id,r=>(r.Start,r.Count));int rows=rowsOf.Values.Sum(r=>r.Count);
        var active=relations.Where(c=>rowsOf.ContainsKey(c.Id)).ToArray();
        var touching=movable.Select(p=>active.Where(c=>c.PrimaryPath.Equals(p)||c.SecondaryPath!.Equals(p)).ToArray()).ToArray();
        void Write(double[] to,AssemblyConstraint c,double[] x)
        {
            var (start,count)=rowsOf[c.Id];var values=Residual(c,World(c.PrimaryPath,x),World(c.SecondaryPath!,x));
            if(values.Count!=count)throw new InvalidOperationException("Assembly residual row count mismatch.");
            for(int i=0;i<count;i++)to[start+i]=values[i];
        }
        double[] All(double[] x){var r=new double[rows];foreach(var c in active)Write(r,c,x);return r;}
        var angular=active.Where(c=>c is {Kind:AssemblyConstraintKind.AngleAxes,TargetAngleRad:>1e-8 and <3.141592643589793}).Select(c=>rowsOf[c.Id].Start).ToHashSet();
        double[,]? Jacobian(double[] x,double[] baseline)
        {
            var result=new double[rows,x.Length];var forward=new double[rows];var backward=new double[rows];
            for(int col=0;col<x.Length;col++)
            {
                token.ThrowIfCancellationRequested();
                if(budget.Elapsed>options.Budget)return null;
                double step=col%6<3?1e-5:1e-6,old=x[col];
                foreach(var c in touching[col/6])
                {
                    x[col]=old+step;Write(forward,c,x);x[col]=old-step;Write(backward,c,x);
                    var (start,count)=rowsOf[c.Id];
                    for(int row=start;row<start+count;row++)
                    {
                        double derivative=(forward[row]-backward[row])/(2*step);
                        // Aligned axes at a nonzero angle target have an unsigned-angle cusp.
                        // One directional seed selects a local branch; the report never claims uniqueness.
                        if(angular.Contains(row)&&Math.Abs(derivative)<1e-9&&Math.Abs(forward[row]-baseline[row])>step*1e-8)
                            derivative=(forward[row]-baseline[row])/step;
                        result[row,col]=derivative;
                    }
                }
                x[col]=old;
            }
            token.ThrowIfCancellationRequested();
            return budget.Elapsed>options.Budget?null:result;
        }
        var x=new double[movable.Length*6];var residual=All(x);double cost=Cost(residual),damping=0.001;bool singular=false;int used=0;
        try
        {
            for(int iteration=0;iteration<options.MaxIterations&&cost>1e-16;iteration++)
            {
                used=iteration+1;token.ThrowIfCancellationRequested();
                if(budget.Elapsed>options.Budget)return(null,Time());
                if(Jacobian(x,residual) is not {} j)return(null,Time());
                singular=!j.Cast<double>().Any(value=>Math.Abs(value)>1e-10);
                if(singular)break;
                bool advanced=false;
                for(int trial=0;trial<10;trial++)
                {
                    token.ThrowIfCancellationRequested();
                    if(budget.Elapsed>options.Budget)return(null,Time());
                    var step=AssemblyNumerics.Step(j,residual,damping);
                    if(step.Any(value=>!double.IsFinite(value)))break;
                    var next=x.Select((value,i)=>value+Math.Clamp(step[i],i%6<3?-20:-.35,i%6<3?20:.35)).ToArray();
                    var testResidual=All(next);var testCost=Cost(testResidual);
                    if(testCost<cost-1e-20){x=next;residual=testResidual;cost=testCost;damping=Math.Max(damping/3,1e-12);advanced=true;break;}
                    damping*=10;
                }
                if(!advanced)break;
            }
        }
        finally{iterations=Math.Max(iterations,used);}
        token.ThrowIfCancellationRequested();
        if(budget.Elapsed>options.Budget)return(null,Time());
        // The document decides what satisfied means; only this block's poses are placed for it.
        var target=movable.Select((p,i)=>(p,Pose(initial[i],x,i))).ToDictionary(v=>v.p,v=>v.Item2);
        var placed=new Dictionary<OccurrencePath,CadOccurrence>(relations.Length*2);
        foreach(var path in relations.SelectMany(c=>new[]{c.PrimaryPath,c.SecondaryPath!}))
            placed[path]=target.TryGetValue(path,out var world)?occurrences[path] with{WorldTransform=world}:occurrences[path];
        var checks=relations.Select(c=>(Constraint:c,Evaluation:c.Evaluate(document,placed))).ToArray();
        var failing=checks.Where(v=>v.Evaluation.Status!=AssemblyConstraintStatus.Satisfied).Select(v=>v.Constraint.Id).ToImmutableArray();
        if(!failing.IsEmpty)
        {
            var reason=singular?AssemblySolveFailureReason.SingularJacobian:
                used==options.MaxIterations?AssemblySolveFailureReason.IterationLimit:AssemblySolveFailureReason.NoConvergence;
            return(null,new(failing,singular?Strings.AssemblySolveSingular:reason==AssemblySolveFailureReason.IterationLimit?Strings.AssemblySolveIterationLimit:Strings.AssemblySolveNoConvergence,reason,
                checks.Select(v=>new AssemblyRelationResidual(v.Constraint.Id,v.Evaluation.ErrorMm,v.Evaluation.AngleErrorRad,v.Evaluation.Status)).ToImmutableArray()));
        }
        return Jacobian(x,residual) is {} final?(new(movable,relations,x,final),null):(null,Time());
    }

    /// <summary>
    /// 2026-12-09 (A4, a mated part dragged): the relations of a drag solved from the world poses the drag gives its
    /// <paramref name="movable"/> instances in <paramref name="occurrences"/>; where they settle and the Jacobian there (six columns an
    /// instance, a move in millimetres and a turn in radians, as <see cref="Pose"/> applies them), or why they cannot be satisfied.
    /// </summary>
    internal static (RigidTransform3d[]? Poses,double[,]? Jacobian,string? Failure) Settle(DocumentSnapshot document,
        IReadOnlyDictionary<OccurrencePath,CadOccurrence> occurrences,OccurrencePath[] movable,AssemblyConstraint[] relations,
        AssemblySolveOptions options,CancellationToken token)
    {
        int iterations=0;var (block,failure)=Solve(document,occurrences,movable,relations,options,token,ref iterations);
        if(block is null)return (null,null,failure!.Message);
        return ([..movable.Select((p,i)=>Pose(occurrences[p].WorldTransform,block.X,i))],block.Jacobian,null);
    }
    /// <summary>The document with the instances at the given world poses, outer ones first (A4: a drag kept).</summary>
    internal static DocumentSnapshot PlaceAt(DocumentSnapshot document,OccurrencePath[] movable,IReadOnlyDictionary<OccurrencePath,RigidTransform3d> target)=>
        Place(document,movable,target);

    private static RigidTransform3d Pose(RigidTransform3d old,double[] x,int instance)
    {
        int k=instance*6;var rv=new Vector3d(x[k+3],x[k+4],x[k+5]);
        var rotation=rv.Length>1e-14?Quaterniond.FromAxisAngle(rv/rv.Length,rv.Length)*old.Rotation:old.Rotation;
        return new(old.Translation+new Vector3d(x[k],x[k+1],x[k+2]),rotation);
    }

    /// <summary>The document with every movable instance at its world pose; outer instances first, as they carry the others.</summary>
    private static DocumentSnapshot Place(DocumentSnapshot document,OccurrencePath[] movable,IReadOnlyDictionary<OccurrencePath,RigidTransform3d> target)
    {
        var result=document;Dictionary<OccurrencePath,RigidTransform3d>? worlds=null;int depth=0;
        foreach(var path in movable)
        {
            if(path.Slots.Length!=depth){worlds=null;depth=path.Slots.Length;}
            var parent=new OccurrencePath(path.DocumentId,path.Slots.RemoveAt(path.Slots.Length-1));
            // Instances of one depth do not carry each other, so one listing serves the whole depth.
            worlds??=result.EnumerateOccurrences().ToDictionary(o=>o.Path,o=>o.WorldTransform);
            var parentWorld=parent.Slots.IsEmpty?RigidTransform3d.Identity:worlds[parent];
            var placement=OccurrencePlacement.Resolve(result,path);
            var owner=(AssemblyDefinition)result.Definitions[placement.OwnerId];
            var index=owner.Children.FindIndex(s=>s.Id==placement.Slot.Id);
            result=result with{Definitions=result.Definitions.SetItem(owner.Id,owner with
                {Children=owner.Children.SetItem(index,placement.Slot with{LocalTransform=parentWorld.Inverse()*target[path]})})};
        }
        return result;
    }

    private static List<double> Residual(AssemblyConstraint c,RigidTransform3d a,RigidTransform3d b)
    {
        var values=new List<double>(6);
        static void Add(List<double> v,Vector3d p){v.Add(p.X);v.Add(p.Y);v.Add(p.Z);}
        var delta=b.Apply(c.SecondaryLocalPoint)-a.Apply(c.PrimaryLocalPoint);
        if(c.Kind==AssemblyConstraintKind.Coincident){Add(values,delta);return values;}
        if(c.Kind==AssemblyConstraintKind.Distance){values.Add(delta.Length-c.TargetDistanceMm);return values;}
        var u=a.Rotation.Rotate(c.PrimaryLocalAxis);var v=b.Rotation.Rotate(c.SecondaryLocalAxis);
        if(c.Kind==AssemblyConstraintKind.AngleAxes)
        {
            if(c.TargetAngleRad<1e-8)Add(values,u-v);
            else if(c.TargetAngleRad>Math.PI-1e-8)Add(values,u+v);
            else values.Add(Math.Acos(Math.Clamp(u.Dot(v),-1,1))-c.TargetAngleRad);
            return values;
        }
        if(c.Contact is not null)
        {
            values.AddRange(c.TangentResidual(a.Apply(c.PrimaryLocalPoint),u,b.Apply(c.SecondaryLocalPoint),v));
            return values;
        }
        // A plane mate keeps its offset along the reference normal; a flipped mate (2026-12-09) points the moving face or axis the
        // way its alignment says, in as many rows as before.
        if(c.Kind==AssemblyConstraintKind.PlanarMate)
        {Add(values,c.Alignment==AssemblyMateAlignment.Aligned?u-v:u+v);values.Add(delta.Dot(u)-c.OffsetMm);return values;}
        Add(values,c.Alignment switch{AssemblyMateAlignment.Aligned=>u-v,AssemblyMateAlignment.Opposed=>u+v,_=>u.Cross(v)});
        if(c.Kind==AssemblyConstraintKind.Coaxial)Add(values,delta-u*delta.Dot(u));
        return values;
    }
    private static IEnumerable<(AssemblyConstraintId Id,OccurrencePath Path,int Start,int Count)> RelationRows(AssemblyConstraint[] relations)
    {
        int start=0;
        foreach(var c in relations)
        {
            int count=c.Kind switch
            {
                AssemblyConstraintKind.Fixed=>0,AssemblyConstraintKind.Coincident=>3,
                AssemblyConstraintKind.Distance=>1,
                AssemblyConstraintKind.AngleAxes=>c.TargetAngleRad<1e-8||c.TargetAngleRad>Math.PI-1e-8?3:1,
                AssemblyConstraintKind.Coaxial=>6,AssemblyConstraintKind.PlanarMate=>4,AssemblyConstraintKind.Tangent=>c.Contact is not null?c.TangentRowCount:2,_=>3
            };
            if(count>0)yield return(c.Id,c.PrimaryPath,start,count);
            start+=count;
        }
    }
    /// <summary>Paths joined by relations whose both ends take part, in stable order.</summary>
    private static List<OccurrencePath[]> Groups(OccurrencePath[] paths,AssemblyConstraint[] relations,Func<OccurrencePath,bool> takesPart)
    {
        var neighbours=paths.ToDictionary(p=>p,_=>new List<OccurrencePath>());
        foreach(var c in relations)
            if(c.SecondaryPath is {} second&&takesPart(c.PrimaryPath)&&takesPart(second)&&neighbours.ContainsKey(c.PrimaryPath)&&neighbours.ContainsKey(second))
            {neighbours[c.PrimaryPath].Add(second);neighbours[second].Add(c.PrimaryPath);}
        var seen=new HashSet<OccurrencePath>();var result=new List<OccurrencePath[]>();
        foreach(var path in paths)
        {
            if(!seen.Add(path))continue;
            var queue=new Queue<OccurrencePath>();queue.Enqueue(path);var group=new List<OccurrencePath>();
            while(queue.Count>0)
            {
                var current=queue.Dequeue();group.Add(current);
                foreach(var next in neighbours[current])if(seen.Add(next))queue.Enqueue(next);
            }
            result.Add(group.OrderBy(p=>p.ToString()).ToArray());
        }
        return result;
    }
    private static double Cost(double[] residual)=>residual.Sum(v=>v*v);
    private static ImmutableArray<ImmutableArray<AssemblyInstanceMotion>> Modes(double[][] vectors,OccurrencePath[] movable)=>
        [..vectors.Select(vector=>movable.Select((p,i)=>new AssemblyInstanceMotion(p,new(vector[i*6],vector[i*6+1],vector[i*6+2]),
            new(vector[i*6+3],vector[i*6+4],vector[i*6+5]))).ToImmutableArray())];
}
