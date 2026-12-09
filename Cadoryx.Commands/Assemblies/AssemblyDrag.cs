using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using MathNet.Numerics.LinearAlgebra;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Commands.Assemblies;

/// <summary>
/// A part held by assembly relations dragged within the freedom they leave it (2026-12-09, A4 of docs/CAD_WORKFLOW_COMPARISON.md: such a
/// part had no gizmo at all, as in neither SOLIDWORKS nor FreeCAD). The relations of the part's group are solved as the assembly solve
/// does (a fixed part, or else one other part of the group, holds still), and the drag asks a motion of the part: it is taken along the
/// motions the relations leave free at the pose reached (the null space of their Jacobian), the parts its relations carry following with
/// the least motion, and solved again so that every relation stays satisfied at each step. A slide or a turn they forbid does not
/// happen; one they allow in part happens in that part. <see cref="Commit"/> keeps the poses reached as one step of the history.
/// </summary>
public sealed class AssemblyDragSession
{
    private readonly DocumentSnapshot document;
    private readonly Dictionary<OccurrencePath,CadOccurrence> occurrences;
    private readonly OccurrencePath[] movable;
    private readonly AssemblyConstraint[] relations;
    private readonly int dragged;
    private readonly double length;
    private readonly AssemblySolveOptions options=new();
    private readonly RigidTransform3d[] original,settled;
    private readonly double[,] settledJacobian;
    private RigidTransform3d[] current;
    private double[,] jacobian;

    private AssemblyDragSession(DocumentSnapshot document,Dictionary<OccurrencePath,CadOccurrence> occurrences,OccurrencePath[] movable,
        AssemblyConstraint[] relations,int dragged,double length,RigidTransform3d[] settled,double[,] jacobian)
    {
        this.document=document;this.occurrences=occurrences;this.movable=movable;this.relations=relations;this.dragged=dragged;this.length=length;
        original=[..movable.Select(p=>occurrences[p].WorldTransform)];this.settled=settled;settledJacobian=jacobian;
        current=settled;this.jacobian=jacobian;
    }

    /// <summary>The dragged instance.</summary>
    public OccurrencePath Path=>movable[dragged];
    /// <summary>The instances a drag may move: the dragged one and those its relations carry.</summary>
    public IReadOnlyList<OccurrencePath> Moved=>movable;
    /// <summary>The state of the document the drag starts from; a drag is kept only on it.</summary>
    public DocumentStateId StateId=>document.StateId;
    /// <summary>How many independent motions the relations leave the dragged part (1 to 6).</summary>
    public int Freedom {get;private set;}

    /// <summary>
    /// The drag of <paramref name="path"/>, which has relations, or null with the reason it cannot be dragged: its relations hold it
    /// still, they are on parts inside it, or they cannot be satisfied (a null reason: nothing holds it, the plain gizmo moves it).
    /// <paramref name="lengthMm"/> is the size of the part, so that a turn and a slide of that size weigh alike.
    /// </summary>
    public static AssemblyDragSession? Start(DocumentSnapshot document,OccurrencePath path,double lengthMm,out string? reason)
    {
        ArgumentNullException.ThrowIfNull(document);ArgumentNullException.ThrowIfNull(path);reason=null;
        var placement=OccurrencePlacement.Resolve(document,path);
        var all=document.AssemblyConstraints.Values.Where(c=>c.IsEnabled).OrderBy(c=>c.Id.Value).ToArray();
        bool Under(OccurrencePath p)=>p.DocumentId==path.DocumentId&&p.Slots.Length>=path.Slots.Length&&path.Slots.SequenceEqual(p.Slots.Take(path.Slots.Length));
        var touching=all.Where(c=>Under(c.PrimaryPath)||c.SecondaryPath is {} s&&Under(s)).ToArray();
        if(touching.Length==0)return null;
        if(!placement.CanMoveIndependently){reason=Strings.GizmoWhyShared;return null;}
        // A pattern places it, or relations hold parts inside it, which are instances of their own: as before, no gizmo.
        if(AssemblyRepetitions.ControlsPose(document,path)||
           touching.Any(c=>!c.PrimaryPath.Equals(path)&&Under(c.PrimaryPath)||c.SecondaryPath is {} s&&!s.Equals(path)&&Under(s)))
        {reason=Strings.GizmoWhyHeld;return null;}
        if(touching.Any(c=>c.Kind==AssemblyConstraintKind.Fixed)){reason=Strings.GizmoWhyFullyConstrained;return null;}
        // The parts joined to it by relations.
        var group=new HashSet<OccurrencePath>{path};var queue=new Queue<OccurrencePath>([path]);
        while(queue.Count>0)
        {
            var at=queue.Dequeue();
            foreach(var c in all)
                if(c.SecondaryPath is {} s)
                {
                    if(c.PrimaryPath.Equals(at)&&group.Add(s))queue.Enqueue(s);
                    else if(s.Equals(at)&&group.Add(c.PrimaryPath))queue.Enqueue(c.PrimaryPath);
                }
        }
        var options=new AssemblySolveOptions();
        var members=all.Where(c=>group.Contains(c.PrimaryPath)).ToArray();
        if(group.Count>options.MaxInstances||members.Length>options.MaxRelations){reason=Strings.AssemblySolveLimitExceeded;return null;}
        var occurrences=document.EnumerateOccurrences().ToDictionary(o=>o.Path);
        if(members.Any(c=>c.Evaluate(document,occurrences).Status is AssemblyConstraintStatus.MissingInstance or AssemblyConstraintStatus.DefinitionChanged or
            AssemblyConstraintStatus.TopologyStale or AssemblyConstraintStatus.TopologyAnchorUnsupported))
        {reason=Strings.AssemblySolveInvalidReference;return null;}
        // What holds still: the fixed parts, or else one other part, the one the solve would hold (a reference, not a moving part).
        var pinned=members.Where(c=>c.Kind==AssemblyConstraintKind.Fixed).Select(c=>c.PrimaryPath).ToHashSet();
        if(pinned.Count==0)
        {
            var secondaries=members.Where(c=>c.SecondaryPath is not null).Select(c=>c.SecondaryPath!).ToHashSet();
            var others=group.Where(p=>!p.Equals(path)).OrderBy(p=>p.ToString()).ToArray();
            pinned.Add(others.FirstOrDefault(p=>!secondaries.Contains(p))??others[0]);
        }
        foreach(var p in pinned.ToArray())for(int depth=1;depth<p.Slots.Length;depth++)pinned.Add(new(p.DocumentId,p.Slots.Take(depth)));
        if(pinned.Contains(path)){reason=Strings.GizmoWhyFullyConstrained;return null;}
        var movable=group.Where(p=>!pinned.Contains(p)).OrderBy(p=>p.Slots.Length).ThenBy(p=>p.ToString()).ToArray();
        if(movable.Any(p=>!OccurrencePlacement.Resolve(document,p).CanMoveIndependently)){reason=Strings.AssemblySolveSharedParent;return null;}
        var free=movable.ToHashSet();
        var relations=members.Where(c=>c.SecondaryPath is {} s&&(free.Contains(c.PrimaryPath)||free.Contains(s))).ToArray();
        var (poses,jacobian,failure)=AssemblyCycleSolver.Settle(document,occurrences,movable,relations,options,default);
        if(poses is null||jacobian is null){reason=failure;return null;}
        var session=new AssemblyDragSession(document,group.ToDictionary(p=>p,p=>occurrences[p]),movable,relations,Array.IndexOf(movable,path),
            double.IsFinite(lengthMm)?Math.Clamp(lengthMm,1,1e5):100,poses,jacobian);
        session.Freedom=session.Rank(session.Freedoms(jacobian).Dragged);
        if(session.Freedom==0){reason=Strings.GizmoWhyFullyConstrained;return null;}
        return session;
    }

    /// <summary>
    /// Whether the relations leave the part free to slide along <paramref name="axis"/> (no <paramref name="center"/>) or to turn about the
    /// axis through <paramref name="center"/>, mostly: at least half of such a motion is one they allow. The gizmo shows only those handles.
    /// </summary>
    public bool Allows(Vector3d axis,Vector3d? center)
    {
        if(!double.IsFinite(axis.Length)||axis.Length<1e-12)return false;
        var a=axis.Normalized();var at=settled[dragged].Translation;
        var asked=center is {} c?Twist(a.Cross(at-c),a):Twist(a,Vector3d.Zero);
        var (_,reached)=Project(Freedoms(settledJacobian).Dragged,asked);
        return reached.DotProduct(asked)>=0.5*asked.DotProduct(asked);
    }

    /// <summary>The drag starts again from the poses the document has (solved), as at every press of a gizmo handle.</summary>
    public void Begin(){current=settled;jacobian=settledJacobian;}

    /// <summary>
    /// The part asked to move by <paramref name="requested"/> (a world motion, from where it was when the drag began): the world motion
    /// of every instance of <see cref="Moved"/> from the document's poses, after the part has gone as far toward the asked pose as its
    /// relations let it, every relation satisfied.
    /// </summary>
    public IReadOnlyDictionary<OccurrencePath,RigidTransform3d> Drag(RigidTransform3d requested)
    {
        requested.Validate();
        var target=requested*original[dragged];
        for(int step=0;step<32;step++)
        {
            var at=current[dragged];
            var slide=target.Translation-at.Translation;var turn=RotationVector(target.Rotation*at.Rotation.Inverse());
            double size=slide.Length/length+turn.Length;
            if(size<1e-9)break;
            // A step at most a quarter of the part's size or a quarter radian: the free motions are those of the pose reached.
            double scale=Math.Min(1,0.25/size);bool advanced=false;
            for(int trial=0;trial<3&&!advanced;trial++,scale/=4)
            {
                if(Advance(Twist(slide*scale,turn*scale)) is not {} next)continue;
                var (poses,nextJacobian)=next;
                var moved=poses[dragged];
                double before=size,after=(target.Translation-moved.Translation).Length/length+RotationVector(target.Rotation*moved.Rotation.Inverse()).Length;
                if(after>=before-1e-12)continue;
                current=poses;jacobian=nextJacobian;advanced=true;
            }
            if(!advanced)break;
        }
        return movable.Select((p,i)=>(p,current[i]*original[i].Inverse())).ToDictionary(v=>v.p,v=>v.Item2);
    }

    /// <summary>
    /// The command that keeps the poses the drag reached, as one step of the history; null when nothing moved. It refuses a document
    /// changed since the drag began.
    /// </summary>
    public ICadDocumentCommand? Commit()
    {
        bool Moves(int i)=>(current[i].Translation-original[i].Translation).Length>1e-9||
            RotationVector(current[i].Rotation*original[i].Rotation.Inverse()).Length>1e-10;
        if(!Enumerable.Range(0,movable.Length).Any(Moves))return null;
        var target=movable.Select((p,i)=>(p,current[i])).ToDictionary(v=>v.p,v=>v.Item2);
        return new EditDocumentCommand(Strings.AssemblyDragStep,doc=>
        {
            if(doc.StateId!=document.StateId)
                throw CadMessage.Failure("Ui.DocumentChangedDuringManipulation","Document changed during manipulation; select the instance again.");
            var placed=AssemblyCycleSolver.PlaceAt(doc,movable,target);
            var now=placed.EnumerateOccurrences().ToDictionary(o=>o.Path);
            if(relations.Any(c=>c.Evaluate(placed,now).Status!=AssemblyConstraintStatus.Satisfied))
                throw new CadValidationException(Strings.AssemblySolveNoConvergence);
            placed.Validate(validateReviewCache:false);
            return placed;
        });
    }

    /// <summary>One step along the free motions toward <paramref name="asked"/> (the part's motion), solved again; null when it goes nowhere or the relations fail.</summary>
    private (RigidTransform3d[] Poses,double[,] Jacobian)? Advance(Vector<double> asked)
    {
        var (basis,draggedRows)=Freedoms(jacobian);
        var (c,reached)=Project(draggedRows,asked);
        if(reached.L2Norm()<1e-12)return null;
        // Of the motions that move the part so, the one that turns the parts it carries least, then moves them least: a block carrying
        // a dragged pin slides along with it rather than turn (the least motion of all of them at once turned it a little).
        if(movable.Length>1)
        {
            var still=Kernel(draggedRows);
            var others=Enumerable.Range(0,movable.Length).Where(i=>i!=dragged).ToArray();
            Matrix<double> Rows(int from)=>Matrix<double>.Build.DenseOfRowVectors(others.SelectMany(i=>Enumerable.Range(i*6+from,3)).Select(r=>basis.Row(r)));
            foreach(var carried in new[]{Rows(3),Rows(0)})
            {
                if(still.ColumnCount==0)break;
                var g=carried*still;
                c-=still*(Inverse(g)*(carried*c));still=still*Kernel(g);
            }
        }
        var y=basis*c;var x=new double[y.Count];
        for(int i=0;i<x.Length;i++)x[i]=i%6<3?y[i]*length:y[i];
        var moved=occurrences.ToDictionary(o=>o.Key,o=>o.Value);
        for(int i=0;i<movable.Length;i++)moved[movable[i]]=occurrences[movable[i]] with{WorldTransform=Pose(current[i],x,i)};
        var (poses,next,_)=AssemblyCycleSolver.Settle(document,moved,movable,relations,options,default);
        return poses is null||next is null?null:(poses,next);
    }
    /// <summary>The pseudo-inverse, singular values below 1e-9 of the largest dropped.</summary>
    private static Matrix<double> Inverse(Matrix<double> m)
    {
        var svd=m.Svd(true);var result=Matrix<double>.Build.Dense(m.ColumnCount,m.RowCount);double tolerance=1e-9*Math.Max(1,svd.S.Count==0?0:svd.S[0]);
        for(int k=0;k<svd.S.Count;k++)if(svd.S[k]>tolerance)result+=svd.VT.Row(k).OuterProduct(svd.U.Column(k))/svd.S[k];
        return result;
    }
    /// <summary>An orthonormal basis of the combinations <paramref name="m"/> takes to zero, as columns.</summary>
    private static Matrix<double> Kernel(Matrix<double> m)
    {
        var svd=m.Svd(true);double tolerance=1e-9*Math.Max(1,svd.S.Count==0?0:svd.S[0]);
        int rank=svd.S.Count(v=>v>tolerance),cols=m.ColumnCount;
        return Matrix<double>.Build.Dense(cols,cols-rank,(r,c)=>svd.VT[rank+c,r]);
    }

    /// <summary>
    /// The motions the relations leave free at the pose of <paramref name="at"/>: an orthonormal basis of the null space of its Jacobian,
    /// in units where a millimetre counts as 1/<see cref="length"/> of a radian, and the dragged part's six rows of it.
    /// </summary>
    private (Matrix<double> Basis,Matrix<double> Dragged) Freedoms(double[,] at)
    {
        int rows=at.GetLength(0),cols=at.GetLength(1);
        if(rows==0){var identity=Matrix<double>.Build.DenseIdentity(cols);return (identity,identity.SubMatrix(dragged*6,6,0,cols));}
        var scaled=Matrix<double>.Build.Dense(rows,cols,(r,c)=>at[r,c]*(c%6<3?length:1));
        var svd=scaled.Svd(true);double largest=svd.S.Count==0?0:svd.S[0];
        int rank=svd.S.Count(v=>v>Math.Max(1e-10,largest*1e-8));
        var basis=Matrix<double>.Build.Dense(cols,cols-rank,(r,c)=>svd.VT[rank+c,r]);
        return (basis,basis.SubMatrix(dragged*6,6,0,cols-rank));
    }
    /// <summary>The least combination of free motions whose motion of the part is nearest <paramref name="asked"/>, and that motion.</summary>
    private static (Vector<double> Combination,Vector<double> Reached) Project(Matrix<double> draggedRows,Vector<double> asked)
    {
        if(draggedRows.ColumnCount==0)return (Vector<double>.Build.Dense(0),Vector<double>.Build.Dense(6));
        var svd=draggedRows.Svd(true);var c=Vector<double>.Build.Dense(draggedRows.ColumnCount);
        for(int k=0;k<svd.S.Count;k++)
            if(svd.S[k]>1e-6)c+=svd.VT.Row(k)*(svd.U.Column(k).DotProduct(asked)/svd.S[k]);
        return (c,draggedRows*c);
    }
    private int Rank(Matrix<double> draggedRows)=>draggedRows.ColumnCount==0?0:draggedRows.Svd(false).S.Count(v=>v>1e-6);
    /// <summary>A motion of the part in the scaled units of <see cref="Freedoms"/>: a slide (mm) and a turn (radians) about its origin.</summary>
    private Vector<double> Twist(Vector3d slide,Vector3d turn)=>
        Vector<double>.Build.DenseOfArray(new[]{slide.X/length,slide.Y/length,slide.Z/length,turn.X,turn.Y,turn.Z});
    /// <summary>As the solver applies a motion: the slide added, the turn about the instance's own origin.</summary>
    private static RigidTransform3d Pose(RigidTransform3d old,double[] x,int instance)
    {
        int k=instance*6;var rv=new Vector3d(x[k+3],x[k+4],x[k+5]);
        var rotation=rv.Length>1e-14?Quaterniond.FromAxisAngle(rv/rv.Length,rv.Length)*old.Rotation:old.Rotation;
        double norm=Math.Sqrt(rotation.X*rotation.X+rotation.Y*rotation.Y+rotation.Z*rotation.Z+rotation.W*rotation.W);
        return new(old.Translation+new Vector3d(x[k],x[k+1],x[k+2]),new(rotation.X/norm,rotation.Y/norm,rotation.Z/norm,rotation.W/norm));
    }
    private static Vector3d RotationVector(Quaterniond q)
    {
        if(q.W<0)q=new(-q.X,-q.Y,-q.Z,-q.W);
        var v=new Vector3d(q.X,q.Y,q.Z);double s=v.Length;
        return s<1e-15?v*2:v*(2*Math.Atan2(s,q.W)/s);
    }
}
