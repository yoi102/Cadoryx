using System.Collections.Immutable;

namespace Cadoryx.Db.Sketches;

/// <summary>
/// 3D sketch constraints. Segment s runs from point s to point s+1 (the closing segment of a closed sketch is the last one).
/// <list type="bullet">
/// <item>Fix: point A stays where it is.</item>
/// <item>Length: segment A has length Value (mm).</item>
/// <item>AlongX/AlongY/AlongZ: segment A is parallel to that axis.</item>
/// <item>Angle: the turn from segment A to segment B is Value degrees (0 = straight on).</item>
/// <item>Perpendicular/Parallel: segments A and B.</item>
/// <item>Coincident: points A and B coincide (e.g. to close a loop onto an existing point).</item>
/// <item>PlaneX/PlaneY/PlaneZ: point A lies in the plane where that coordinate is Value.</item>
/// <item>Distance: points A and B are Value apart.</item>
/// <item>EqualLength: segments A and B are equally long.</item>
/// <item>PointOnLine: point A lies on the line through segment B.</item>
/// <item>Coplanar: segments A and B lie in one plane.</item>
/// <item>TangentX/TangentY/TangentZ: an open spline leaves its end point A (the first or the last) along that axis. The points are not moved by it.</item>
/// </list>
/// </summary>
public enum Sketch3DConstraintKind { Fix=0, Length=1, AlongX=2, AlongY=3, AlongZ=4, Angle=5, Perpendicular=6, Parallel=7, Coincident=8,
    PlaneX=9, PlaneY=10, PlaneZ=11, Distance=12, EqualLength=13, PointOnLine=14, Coplanar=15, TangentX=16, TangentY=17, TangentZ=18 }

public sealed record Sketch3DConstraint(Sketch3DConstraintKind Kind,int A,int B=-1,double Value=0)
{
    public bool HasValue=>Kind is Sketch3DConstraintKind.Length or Sketch3DConstraintKind.Angle or Sketch3DConstraintKind.Distance||UsesPlane;
    public bool UsesPlane=>Kind is Sketch3DConstraintKind.PlaneX or Sketch3DConstraintKind.PlaneY or Sketch3DConstraintKind.PlaneZ;
    public bool UsesSegmentB=>Kind is Sketch3DConstraintKind.Angle or Sketch3DConstraintKind.Perpendicular or Sketch3DConstraintKind.Parallel or
        Sketch3DConstraintKind.EqualLength or Sketch3DConstraintKind.PointOnLine or Sketch3DConstraintKind.Coplanar;
    /// <summary>A is a point (B is one too for the kinds with two points).</summary>
    public bool UsesPoints=>Kind is Sketch3DConstraintKind.Fix or Sketch3DConstraintKind.Coincident or Sketch3DConstraintKind.Distance or Sketch3DConstraintKind.PointOnLine||UsesPlane||TangentAxis>=0;
    public bool UsesPointB=>Kind is Sketch3DConstraintKind.Coincident or Sketch3DConstraintKind.Distance;
    /// <summary>The axis of an end tangent, 0 to 2; -1 for the other kinds.</summary>
    public int TangentAxis=>Kind is >=Sketch3DConstraintKind.TangentX and <=Sketch3DConstraintKind.TangentZ?Kind-Sketch3DConstraintKind.TangentX:-1;
    /// <summary>Kinds older readers do not know.</summary>
    public bool IsExtended=>Kind>=Sketch3DConstraintKind.PlaneX;
    public override string ToString()=>FormattableString.Invariant($"{Kind} {A+1}{(B<0?"":" "+(B+1))}{(HasValue?FormattableString.Invariant($" {Value:0.######}"):"")}");
}

/// <summary>Result of solving: the moved points and the degrees of freedom the constraints leave.</summary>
public sealed record Sketch3DSolution(ImmutableArray<Vector3d> Points,int FreeDegrees,double Residual,int Iterations);

/// <summary>
/// Damped Gauss–Newton (Levenberg–Marquardt) on the point coordinates. A tiny pull towards the authored points makes the
/// problem well posed when it is under-constrained, so points move as little as the constraints require.
/// </summary>
public static class Sketch3DSolver
{
    public const int MaxConstraints=1024,MaxSolvedPoints=256;
    private const double Tolerance=1e-9,Pull=1e-8;

    public static void Validate(int points,bool closed,ImmutableArray<Sketch3DConstraint> constraints)
    {
        if(constraints.IsDefault||constraints.Length>MaxConstraints)throw CadMessage.Failure("Db.TooMany3DSketchConstraints","Too many 3D sketch constraints.");
        if(constraints.Length>0&&points>MaxSolvedPoints)throw CadMessage.Failure("Db.Constrained3DSketchesSupportMost","Constrained 3D sketches support at most 256 points.");
        int segments=closed?points:points-1;
        foreach(var c in constraints)
        {
            if(c is null||!Enum.IsDefined(c.Kind)||!double.IsFinite(c.Value))throw CadMessage.Failure("Db.Invalid3DSketchConstraint","Invalid 3D sketch constraint.");
            int limitA=c.UsesPoints?points:segments;
            if(c.A<0||c.A>=limitA)throw c.UsesPoints?CadMessage.Failure("Db.Sketch3DConstraintMissingPoint",$"3D sketch constraint {c.Kind} refers to a missing point.",c.Kind):CadMessage.Failure("Db.Sketch3DConstraintMissingSegment",$"3D sketch constraint {c.Kind} refers to a missing segment.",c.Kind);
            if(c.UsesPointB&&(c.B<0||c.B>=points||c.B==c.A)||c.UsesSegmentB&&(c.B<0||c.B>=segments||c.B==c.A&&c.Kind!=Sketch3DConstraintKind.PointOnLine)||
                c.Kind==Sketch3DConstraintKind.PointOnLine&&(c.A==c.B||c.A==(c.B+1)%points)||!c.UsesSegmentB&&!c.UsesPointB&&c.B!=-1)
                throw CadMessage.Failure("Db.Sketch3DConstraintInvalidSecond",$"3D sketch constraint {c.Kind} has an invalid second reference.",c.Kind);
            if(c.Kind is Sketch3DConstraintKind.Length or Sketch3DConstraintKind.Distance&&c.Value is <= 1e-6 or > 1_000_000||c.UsesPlane&&Math.Abs(c.Value)>1_000_000||c.Kind==Sketch3DConstraintKind.Angle&&c.Value is < 0 or >= 180||
                !c.HasValue&&c.Value!=0)
                throw CadMessage.Failure("Db.Sketch3DConstraintValueOutOfRange",$"3D sketch constraint {c.Kind} has a value out of range.",c.Kind);
        }
    }

    public static Sketch3DSolution Solve(ImmutableArray<Vector3d> authored,bool closed,ImmutableArray<Sketch3DConstraint> constraints,CancellationToken token=default)
    {
        Validate(authored.Length,closed,constraints);
        var solution=TrySolve(authored,closed,constraints,token,out double remaining);
        if(solution is not null)return solution;
        var together=Conflict(authored,closed,constraints,token);
        string unmet=FormattableString.Invariant($"The 3D sketch constraints conflict or cannot be met (remaining error {remaining:g3}).");
        if(together.IsEmpty)throw CadMessage.Failure("Db.Sketch3DConstraintsUnmet",unmet,remaining);
        string group=string.Join("; ",together);
        // The constraints themselves are the argument, so that the interface can name them in its own language.
        throw CadMessage.Failure("Db.Sketch3DConstraintsUnmetTogether",unmet+" Not met together from here: "+group,remaining,together);
    }
    /// <summary>
    /// A set of constraints that cannot be met together from the authored points, while any of them left out can. Empty when there are too many to
    /// search. It is found by solving, so it says where the solver fails, not that no solution exists.
    /// </summary>
    private static ImmutableArray<Sketch3DConstraint> Conflict(ImmutableArray<Vector3d> authored,bool closed,ImmutableArray<Sketch3DConstraint> constraints,CancellationToken token)
    {
        if(constraints.Length>64||authored.Length>64)return [];
        var clock=System.Diagnostics.Stopwatch.StartNew();var kept=constraints;
        foreach(var c in constraints)
        {
            token.ThrowIfCancellationRequested();
            if(clock.Elapsed>TimeSpan.FromSeconds(5))return [];
            var without=kept.Remove(c);
            if(TrySolve(authored,closed,without,token,out _) is null)kept=without;
        }
        return kept;
    }
    private static Sketch3DSolution? TrySolve(ImmutableArray<Vector3d> authored,bool closed,ImmutableArray<Sketch3DConstraint> constraints,CancellationToken token,out double remaining)
    {
        remaining=0;constraints=constraints.RemoveAll(c=>c.TangentAxis>=0);
        int n=authored.Length,unknowns=3*n;
        var x0=new double[unknowns];for(int i=0;i<n;i++){x0[3*i]=authored[i].X;x0[3*i+1]=authored[i].Y;x0[3*i+2]=authored[i].Z;}
        if(constraints.IsEmpty)return new(authored,unknowns,0,0);
        double scale=Math.Max(1,authored.Max(p=>Math.Max(Math.Abs(p.X),Math.Max(Math.Abs(p.Y),Math.Abs(p.Z)))));
        var x=(double[])x0.Clone();double lambda=1e-3;var r=Residuals(x,x0,n,closed,constraints);double cost=Cost(r,x,x0);
        int iteration=0;
        for(;iteration<200&&MaxConstraintResidual(r)>Tolerance*scale;iteration++)
        {
            token.ThrowIfCancellationRequested();
            var j=Jacobian(x,x0,n,closed,constraints,r);
            // Normal equations of the constraint residuals plus the weak pull: (JᵀJ + (λ+μ)I) dx = −(Jᵀr + μ(x − x0)).
            var a=new double[unknowns,unknowns];var g=new double[unknowns];
            for(int row=0;row<r.Length;row++)
            for(int p=0;p<unknowns;p++)
            {
                double jp=j[row,p];if(jp==0)continue;g[p]+=jp*r[row];
                for(int q=0;q<unknowns;q++)a[p,q]+=jp*j[row,q];
            }
            bool improved=false;
            for(int attempt=0;attempt<30&&!improved;attempt++)
            {
                var m=(double[,])a.Clone();var b=new double[unknowns];
                for(int p=0;p<unknowns;p++){m[p,p]+=lambda*(1+a[p,p])+Pull;b[p]=-(g[p]+Pull*(x[p]-x0[p]));}
                var dx=SolveLinear(m,b);
                if(dx is null){lambda*=10;continue;}
                var trial=x.Select((v,i)=>v+dx[i]).ToArray();var tr=Residuals(trial,x0,n,closed,constraints);double trialCost=Cost(tr,trial,x0);
                if(trialCost<cost){x=trial;r=tr;cost=trialCost;lambda=Math.Max(lambda/10,1e-12);improved=true;}
                else lambda*=10;
            }
            if(!improved)break;
        }
        // The weak pull leaves a residual of order μ·|x − x0|; finish with Gauss–Newton steps on the constraints alone
        // (a tiny damping keeps the step minimal where the problem is under-determined).
        for(int refine=0;refine<20&&MaxConstraintResidual(r)>1e-13*scale;refine++,iteration++)
        {
            token.ThrowIfCancellationRequested();
            var j=Jacobian(x,x0,n,closed,constraints,r);
            var a=new double[unknowns,unknowns];var g=new double[unknowns];
            for(int row=0;row<r.Length;row++)
            for(int p=0;p<unknowns;p++)
            {
                double jp=j[row,p];if(jp==0)continue;g[p]+=jp*r[row];
                for(int q=0;q<unknowns;q++)a[p,q]+=jp*j[row,q];
            }
            double trace=0;for(int p=0;p<unknowns;p++)trace+=a[p,p];
            for(int p=0;p<unknowns;p++){a[p,p]+=1e-12*Math.Max(1,trace/unknowns);g[p]=-g[p];}
            var dx=SolveLinear(a,g);if(dx is null)break;
            var trial=x.Select((v,i)=>v+dx[i]).ToArray();var tr=Residuals(trial,x0,n,closed,constraints);
            if(MaxConstraintResidual(tr)>=MaxConstraintResidual(r))break;
            x=trial;r=tr;
        }
        double residual=MaxConstraintResidual(r);
        remaining=residual;
        if(residual>Math.Max(1e-7,Tolerance*scale)*10)return null;
        var solved=Enumerable.Range(0,n).Select(i=>new Vector3d(x[3*i],x[3*i+1],x[3*i+2])).ToImmutableArray();
        int rank=Rank(Jacobian(x,x0,n,closed,constraints,r),r.Length,unknowns);
        return new(solved,unknowns-rank,residual,iteration);
    }

    private static double Cost(double[] r,double[] x,double[] x0)=>r.Sum(v=>v*v)+Pull*x.Select((v,i)=>(v-x0[i])*(v-x0[i])).Sum();
    private static double MaxConstraintResidual(double[] r)=>r.Length==0?0:r.Max(Math.Abs);

    private static Vector3d P(double[] x,int i)=>new(x[3*i],x[3*i+1],x[3*i+2]);
    private static Vector3d Segment(double[] x,int s,int n)=>P(x,(s+1)%n)-P(x,s);

    private static double[] Residuals(double[] x,double[] x0,int n,bool closed,ImmutableArray<Sketch3DConstraint> constraints)
    {
        var r=new List<double>();
        foreach(var c in constraints)
        {
            switch(c.Kind)
            {
                case Sketch3DConstraintKind.Fix:{var p=P(x,c.A);var q=P(x0,c.A);r.Add(p.X-q.X);r.Add(p.Y-q.Y);r.Add(p.Z-q.Z);break;}
                case Sketch3DConstraintKind.Coincident:{var p=P(x,c.A);var q=P(x,c.B);r.Add(p.X-q.X);r.Add(p.Y-q.Y);r.Add(p.Z-q.Z);break;}
                case Sketch3DConstraintKind.Length:r.Add(Segment(x,c.A,n).Length-c.Value);break;
                case Sketch3DConstraintKind.AlongX:{var d=Segment(x,c.A,n);r.Add(d.Y);r.Add(d.Z);break;}
                case Sketch3DConstraintKind.AlongY:{var d=Segment(x,c.A,n);r.Add(d.X);r.Add(d.Z);break;}
                case Sketch3DConstraintKind.AlongZ:{var d=Segment(x,c.A,n);r.Add(d.X);r.Add(d.Y);break;}
                case Sketch3DConstraintKind.Angle:r.Add(Unit(Segment(x,c.A,n)).Dot(Unit(Segment(x,c.B,n)))-Math.Cos(c.Value*Math.PI/180));break;
                case Sketch3DConstraintKind.Perpendicular:r.Add(Unit(Segment(x,c.A,n)).Dot(Unit(Segment(x,c.B,n))));break;
                case Sketch3DConstraintKind.PlaneX:r.Add(P(x,c.A).X-c.Value);break;
                case Sketch3DConstraintKind.PlaneY:r.Add(P(x,c.A).Y-c.Value);break;
                case Sketch3DConstraintKind.PlaneZ:r.Add(P(x,c.A).Z-c.Value);break;
                case Sketch3DConstraintKind.Distance:r.Add((P(x,c.A)-P(x,c.B)).Length-c.Value);break;
                case Sketch3DConstraintKind.EqualLength:r.Add(Segment(x,c.A,n).Length-Segment(x,c.B,n).Length);break;
                // Millimetres from the line, so that a long line is held as closely as a short one.
                case Sketch3DConstraintKind.PointOnLine:{var k=(P(x,c.A)-P(x,c.B)).Cross(Unit(Segment(x,c.B,n)));r.Add(k.X);r.Add(k.Y);r.Add(k.Z);break;}
                case Sketch3DConstraintKind.Coplanar:
                {
                    var u=Unit(Segment(x,c.A,n));var v=Unit(Segment(x,c.B,n));var w=P(x,c.B)-P(x,c.A);double length=Math.Max(1,w.Length);
                    r.Add(u.Cross(v).Dot(w)/length);break;
                }
                case Sketch3DConstraintKind.Parallel:{var k=Unit(Segment(x,c.A,n)).Cross(Unit(Segment(x,c.B,n)));r.Add(k.X);r.Add(k.Y);r.Add(k.Z);break;}
            }
        }
        return [..r];
    }
    private static Vector3d Unit(Vector3d v){double l=v.Length;return l<=1e-12?v:v/l;}

    private static double[,] Jacobian(double[] x,double[] x0,int n,bool closed,ImmutableArray<Sketch3DConstraint> constraints,double[] r)
    {
        var j=new double[r.Length,x.Length];
        // Each constraint touches at most four points, so only those columns are differentiated.
        var touched=new HashSet<int>();
        foreach(var c in constraints)
        {
            if(c.UsesPoints){touched.Add(c.A);if(c.B>=0)touched.Add(c.B);if(c.UsesSegmentB)touched.Add((c.B+1)%n);}
            else{touched.Add(c.A);touched.Add((c.A+1)%n);if(c.B>=0){touched.Add(c.B);touched.Add((c.B+1)%n);}}
        }
        var probe=(double[])x.Clone();
        foreach(int point in touched)
        for(int axis=0;axis<3;axis++)
        {
            int column=3*point+axis;double h=1e-7*Math.Max(1,Math.Abs(x[column]));
            probe[column]=x[column]+h;var plus=Residuals(probe,x0,n,closed,constraints);
            probe[column]=x[column]-h;var minus=Residuals(probe,x0,n,closed,constraints);
            probe[column]=x[column];
            for(int row=0;row<r.Length;row++)j[row,column]=(plus[row]-minus[row])/(2*h);
        }
        return j;
    }

    private static double[]? SolveLinear(double[,] m,double[] b)
    {
        int size=b.Length;var a=(double[,])m.Clone();var v=(double[])b.Clone();
        for(int k=0;k<size;k++)
        {
            int pivot=k;for(int i=k+1;i<size;i++)if(Math.Abs(a[i,k])>Math.Abs(a[pivot,k]))pivot=i;
            if(Math.Abs(a[pivot,k])<1e-300)return null;
            if(pivot!=k){for(int c=0;c<size;c++)(a[k,c],a[pivot,c])=(a[pivot,c],a[k,c]);(v[k],v[pivot])=(v[pivot],v[k]);}
            for(int i=k+1;i<size;i++)
            {
                double f=a[i,k]/a[k,k];if(f==0)continue;
                for(int c=k;c<size;c++)a[i,c]-=f*a[k,c];v[i]-=f*v[k];
            }
        }
        var result=new double[size];
        for(int k=size-1;k>=0;k--){double s=v[k];for(int c=k+1;c<size;c++)s-=a[k,c]*result[c];result[k]=s/a[k,k];}
        return result.All(double.IsFinite)?result:null;
    }

    /// <summary>Numerical rank of the constraint Jacobian (Gaussian elimination with a relative pivot threshold).</summary>
    private static int Rank(double[,] j,int rows,int columns)
    {
        var a=(double[,])j.Clone();int rank=0;double max=0;
        for(int i=0;i<rows;i++)for(int c=0;c<columns;c++)max=Math.Max(max,Math.Abs(a[i,c]));
        double threshold=Math.Max(1e-12,max*1e-8);
        for(int c=0;c<columns&&rank<rows;c++)
        {
            int pivot=rank;for(int i=rank+1;i<rows;i++)if(Math.Abs(a[i,c])>Math.Abs(a[pivot,c]))pivot=i;
            if(Math.Abs(a[pivot,c])<=threshold)continue;
            for(int k=0;k<columns;k++)(a[rank,k],a[pivot,k])=(a[pivot,k],a[rank,k]);
            for(int i=rank+1;i<rows;i++){double f=a[i,c]/a[rank,c];if(f==0)continue;for(int k=c;k<columns;k++)a[i,k]-=f*a[rank,k];}
            rank++;
        }
        return rank;
    }
}
