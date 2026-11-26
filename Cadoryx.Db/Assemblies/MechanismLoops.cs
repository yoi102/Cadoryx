using System.Collections.Immutable;

namespace Cadoryx.Db.Assemblies;

public enum MechanismLoopKind { Revolute=0, Ball=1, Cylindrical=2, Slider=3, Planar=4 }

/// <summary>
/// A joint that closes a loop: it does not move an instance, but the passive coordinates are solved so that it stays joined. The origin and axis
/// are in assembly space at the home pose, where every loop is closed by definition. A null second instance is the fixed assembly.
/// </summary>
public sealed record MechanismLoop(Guid Id,string Name,MechanismLoopKind Kind,OccurrencePath First,OccurrencePath? Second,Vector3d Origin,Vector3d Axis)
{
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||!Enum.IsDefined(Kind)||First is null||First.DocumentId!=document||First.Slots.IsEmpty||
            Second is not null&&(Second.DocumentId!=document||Second.Slots.IsEmpty||Second.Equals(First)))
            throw CadMessage.Failure("Db.MechanismLoopJoinsTwoDifferent","A mechanism loop joins two different instances, or one instance and the assembly.");
        CadGuard.Name(Name);Origin.Validate();Axis.Validate();
        if(Math.Abs(Axis.Length-1)>1e-8)throw CadMessage.Failure("Db.MechanismAxisUnitDirection","A mechanism axis must be a unit direction.");
    }
    /// <summary>Millimetres for positions, radians for directions; all zero when the two sides are joined.</summary>
    internal void Residual(RigidTransform3d first,RigidTransform3d second,List<double> positions,List<double> angles)
    {
        static void Add(List<double> to,Vector3d v){to.Add(v.X);to.Add(v.Y);to.Add(v.Z);}
        var delta=first.Apply(Origin)-second.Apply(Origin);var a=first.Rotation.Rotate(Axis);var b=second.Rotation.Rotate(Axis);
        switch(Kind)
        {
            case MechanismLoopKind.Ball:Add(positions,delta);break;
            case MechanismLoopKind.Revolute:Add(positions,delta);Add(angles,Tilt(a,b));break;
            case MechanismLoopKind.Cylindrical:Add(positions,delta-b*delta.Dot(b));Add(angles,Tilt(a,b));break;
            case MechanismLoopKind.Planar:positions.Add(delta.Dot(b));Add(angles,Tilt(a,b));break;
            case MechanismLoopKind.Slider:
                Add(positions,delta-b*delta.Dot(b));var q=first.Rotation*second.Rotation.Inverse();double sign=q.W<0?-2:2;
                Add(angles,new Vector3d(q.X,q.Y,q.Z)*sign);break;
        }
        // Opposite axes must not look joined: the cross product alone is zero there.
        static Vector3d Tilt(Vector3d a,Vector3d b)=>a.Dot(b)>=0?a.Cross(b):a-b;
    }
}

public sealed partial record MechanismBook
{
    private const double PositionTolerance=1e-8,AngleTolerance=1e-10,AngleLength=10;

    /// <summary>The passive coordinates, solved by the loops.</summary>
    public IEnumerable<MechanismCoordinate> PassiveCoordinates=>Coordinates.Where(c=>c.Passive);

    private void ValidateLoops(DocumentId document,HashSet<OccurrencePath>? occurrences)
    {
        if(Loops.IsDefault||Loops.Length>64)throw CadMessage.Failure("Db.InvalidMechanismLoops","Invalid mechanism loops.");
        if(Loops.Select(l=>l?.Id).Distinct().Count()!=Loops.Length)throw CadMessage.Failure("Db.DuplicateMechanismLoop","Duplicate mechanism loop.");
        foreach(var loop in Loops)
        {
            (loop??throw CadMessage.Failure("Db.NullMechanismLoop","Null mechanism loop.")).Validate(document);
            if(occurrences is not null&&(!occurrences.Contains(loop.First)||loop.Second is not null&&!occurrences.Contains(loop.Second)))
                throw CadMessage.Failure("Db.MechanismLoopRefersMissingInstance",$"Mechanism loop '{loop.Name}' refers to a missing instance.",loop.Name);
        }
        var passive=PassiveCoordinates.ToArray();
        if(passive.Length>0&&Loops.IsEmpty)throw CadMessage.Failure("Db.PassiveCoordinatesNeedLoopDetermines","Passive coordinates need a loop that determines them.");
        if(passive.Length==0&&!Loops.IsEmpty)throw CadMessage.Failure("Db.LoopNeedsPassiveCoordinatesSolve","A loop needs passive coordinates to solve.");
        if(passive.Length>64)throw CadMessage.Failure("Db.TooManyPassiveCoordinates","Too many passive coordinates.");
        if(passive.FirstOrDefault(c=>Relations.Any(r=>r.Follower==c.Id)) is {} driven)
            throw CadMessage.Failure("Db.DrivenRelationSoCannotPassive",$"'{Label(driven.Id)}' is driven by a relation, so it cannot be passive.",Label(driven.Id));
    }

    /// <summary>
    /// Follows the loops from a closed pose to new driver values in small steps, so the assembly branch never jumps. Refuses a position the
    /// loops cannot reach, a dead point, and passive coordinates the loops do not determine.
    /// </summary>
    private Dictionary<Guid,double> Close(IReadOnlyDictionary<Guid,double> inputs,IReadOnlyDictionary<Guid,double>? start)
    {
        var passive=PassiveCoordinates.ToArray();var free=Drivers.ToArray();
        var from=free.ToDictionary(c=>c.Id,c=>start?.GetValueOrDefault(c.Id)??0);
        var x=passive.Select(c=>start?.GetValueOrDefault(c.Id)??0).ToArray();
        var to=free.ToDictionary(c=>c.Id,c=>inputs.TryGetValue(c.Id,out var v)?v:0);
        var rotary=passive.Select(c=>IsRotary(c.Id)).ToArray();
        double reached=0,step=1;int guard=0;bool singular=false;
        // The start itself must be closed and determined (a dead point at home would leave the branch open).
        x=Newton(from,x)??throw (singular?
            CadMessage.Failure("Db.MechanismLoopsUndetermined","The loops do not determine the passive coordinates here: there are too many of them, or this is a dead point."):CadMessage.Failure("Db.MechanismLoopsNotClosedAtStart","The mechanism loops are not closed at the starting position."));
        if(free.All(c=>from[c.Id]==to[c.Id]))return Values(to,x);
        while(reached<1)
        {
            if(++guard>20000)throw CadMessage.Failure("Db.MechanismNeedsTooManySteps","The mechanism needs too many steps to follow its loops.");
            step=Math.Min(step,1-reached);double at=reached+step>=1?1:reached+step;
            var driver=free.ToDictionary(c=>c.Id,c=>at>=1?to[c.Id]:from[c.Id]+(to[c.Id]-from[c.Id])*at);
            var next=free.All(c=>Math.Abs(driver[c.Id]-(from[c.Id]+(to[c.Id]-from[c.Id])*reached))<=(IsRotary(c.Id)?.2:20))?Newton(driver,x):null;
            // A long jump could land on the other assembly branch; keep every passive step short.
            if(next is not null&&next.Where((v,i)=>Math.Abs(v-x[i])>(rotary[i]?.3:30)).Any())next=null;
            if(next is null)
            {
                step/=2;
                if(step<1e-7)
                {
                    string stuck=string.Join(", ",free.Where(c=>from[c.Id]!=to[c.Id]).Select(c=>$"{Label(c.Id)} = {(from[c.Id]+(to[c.Id]-from[c.Id])*reached)*(IsRotary(c.Id)?180/Math.PI:1):0.###}"));
                    throw CadMessage.Failure("Db.MechanismLoopsDeadPoint",$"The mechanism loops cannot be followed past {stuck}: a dead point or the end of the reachable range.",stuck);
                }
                continue;
            }
            x=next;reached=at;step*=2;
        }
        return Values(to,x);

        Dictionary<Guid,double> Values(IReadOnlyDictionary<Guid,double> driver,double[] p)
        {
            var values=new Dictionary<Guid,double>(driver);
            for(int i=0;i<passive.Length;i++)values[passive[i].Id]=p[i];
            foreach(var relation in Order())values[relation.Follower]=relation.Evaluate(IsRotary(relation.Driver),values[relation.Driver]);
            return values;
        }
        double[] Residual(IReadOnlyDictionary<Guid,double> driver,double[] p,out double position,out double angle)
        {
            var values=Values(driver,p);var positions=new List<double>();var angles=new List<double>();var cache=new Dictionary<OccurrencePath,RigidTransform3d>();
            foreach(var loop in Loops)
                loop.Residual(Motion(loop.First,values,cache),loop.Second is {} second?Motion(second,values,cache):RigidTransform3d.Identity,positions,angles);
            position=positions.Select(Math.Abs).DefaultIfEmpty().Max();angle=angles.Select(Math.Abs).DefaultIfEmpty().Max();
            return [..positions,..angles.Select(v=>v*AngleLength)];
        }
        double[]? Newton(IReadOnlyDictionary<Guid,double> driver,double[] seed)
        {
            var p=(double[])seed.Clone();singular=false;
            for(int iteration=0;iteration<30;iteration++)
            {
                var r=Residual(driver,p,out double position,out double angle);
                var j=new double[r.Length,p.Length];
                for(int col=0;col<p.Length;col++)
                {
                    double h=rotary[col]?1e-6:1e-5,old=p[col];
                    p[col]=old+h;var plus=Residual(driver,p,out _,out _);p[col]=old-h;var minus=Residual(driver,p,out _,out _);p[col]=old;
                    // Columns in millimetres: a radian counts as the length its angle moves.
                    for(int row=0;row<r.Length;row++)j[row,col]=(plus[row]-minus[row])/(2*h)/(rotary[col]?AngleLength:1);
                }
                if(LeastSquares(j,r) is not {} step){singular=true;return null;}
                if(position<=PositionTolerance&&angle<=AngleTolerance)return p;
                for(int i=0;i<p.Length;i++)p[i]-=step[i]/(rotary[i]?AngleLength:1);
                if(p.Any(v=>!double.IsFinite(v)))return null;
            }
            return null;
        }
    }

    /// <summary>Householder least squares with column pivoting; null when the columns are (nearly) dependent.</summary>
    private static double[]? LeastSquares(double[,] matrix,double[] right)
    {
        int m=matrix.GetLength(0),n=matrix.GetLength(1);
        if(m<n)return null;
        var a=(double[,])matrix.Clone();var b=(double[])right.Clone();var pivot=Enumerable.Range(0,n).ToArray();double first=0;
        for(int k=0;k<n;k++)
        {
            int best=k;double bestNorm=-1;
            for(int c=k;c<n;c++){double s=0;for(int i=k;i<m;i++)s+=a[i,c]*a[i,c];if(s>bestNorm){bestNorm=s;best=c;}}
            double norm=Math.Sqrt(bestNorm);
            if(k==0)first=norm;
            if(norm<1e-9||norm<first*1e-7)return null;
            if(best!=k){for(int i=0;i<m;i++)(a[i,k],a[i,best])=(a[i,best],a[i,k]);(pivot[k],pivot[best])=(pivot[best],pivot[k]);}
            double alpha=a[k,k]>0?-norm:norm;var v=new double[m];double vv=0;
            for(int i=k;i<m;i++){v[i]=a[i,k]-(i==k?alpha:0);vv+=v[i]*v[i];}
            if(vv>0)
            {
                for(int c=k;c<n;c++){double s=0;for(int i=k;i<m;i++)s+=v[i]*a[i,c];s*=2/vv;for(int i=k;i<m;i++)a[i,c]-=s*v[i];}
                double t=0;for(int i=k;i<m;i++)t+=v[i]*b[i];t*=2/vv;for(int i=k;i<m;i++)b[i]-=t*v[i];
            }
        }
        var y=new double[n];
        for(int k=n-1;k>=0;k--){double s=b[k];for(int c=k+1;c<n;c++)s-=a[k,c]*y[c];y[k]=s/a[k,k];}
        var x=new double[n];for(int k=0;k<n;k++)x[pivot[k]]=y[k];
        return x;
    }
}
