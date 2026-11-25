using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using MathNet.Numerics.LinearAlgebra;

namespace Cadoryx.Sketching;

public sealed partial class ManagedSketchConstraintSolver
{
    // m·n·min(m,n)·iterations over all trials: bounds the search below, whatever the machine.
    private const long DiagnosticWork=100_000_000;
    private const double NullTolerance=1e-7;

    /// <summary>
    /// Adds what a failed solve can say about why: a proof when there is one, and otherwise the relations that could not be solved
    /// together from the drawn position, which proves nothing about other positions.
    /// </summary>
    private SketchSolveReport Explain(CadSketch sketch,SketchSolveReport report,SketchSolveOptions options,CancellationToken token)
    {
        if(report.Status!=SketchSolveStatus.DidNotConverge||!report.ConflictingConstraints.IsEmpty)return report;
        var proved=SketchConflictProof.Find(sketch,options.LinearToleranceMm,token);
        if(proved.IsEmpty&&sketch.RegionOffsets.IsEmpty)
        {
            // The linear relations of a system that is not linear as a whole.
            try{proved=AffineConflict(new(sketch,options),token,g=>g.IsAffine);}
            // The other relations are evaluated with them and may be undefined where the linear ones lead.
            catch(Exception error) when(error is NotSupportedException or CadValidationException or MathNet.Numerics.NonConvergenceException){}
        }
        if(!proved.IsEmpty)return report with{Status=SketchSolveStatus.Inconsistent,ConflictingConstraints=proved,Diagnostic="SKETCH.PROVED_CONFLICT"};
        if(!sketch.RegionOffsets.IsEmpty)return report;
        var (set,minimal)=UnsolvedTogether(sketch,options,token);
        return report with{UnsolvedTogether=set,UnsolvedTogetherIsMinimal=minimal};
    }

    private (ImmutableArray<SketchConstraintId> Set,bool Minimal) UnsolvedTogether(CadSketch sketch,SketchSolveOptions options,CancellationToken token)
    {
        // Anchors belong to their curve or projection and cannot be switched off.
        var anchors=sketch.Projections.SelectMany(p=>p.Anchors).Concat(sketch.NativeProjections.SelectMany(p=>p.Anchors))
            .Concat(SketchFixedCurveEndpoints.All(sketch).SelectMany(e=>new[]{e.Ends.StartAnchor,e.Ends.EndAnchor})).ToHashSet();
        long work=0;bool exhausted=false;
        bool Fails(HashSet<SketchConstraintId> kept)
        {
            token.ThrowIfCancellationRequested();
            var trial=sketch with{Constraints=sketch.Constraints.Where(c=>c.IsEnabled&&(anchors.Contains(c.Id)||kept.Contains(c.Id))).ToImmutableArray()};
            var result=SolveCore(trial,options,token);
            long m=result.EquationCount,n=result.VariableCount;work+=m*n*Math.Min(m,n)*Math.Max(1,result.Iterations);
            exhausted|=work>DiagnosticWork;return !result.Succeeded;
        }
        var candidates=sketch.Constraints.Where(c=>c.IsEnabled&&!anchors.Contains(c.Id)&&c is not EllipseAxisConstraint).Select(c=>c.Id).ToArray();
        var kept=candidates.ToHashSet();
        // A singular start fails with any subset that still touches it; with nothing to remove there is nothing to point at.
        if(kept.Count==0||!Fails(kept))return([],false);
        // The oldest are left out first, so the set tends to hold what was added last.
        foreach(var id in candidates)
        {
            if(exhausted)break;
            kept.Remove(id);if(!Fails(kept))kept.Add(id);
        }
        return(candidates.Where(kept.Contains).ToImmutableArray(),!exhausted);
    }

    /// <summary>Which points and radii can still move, from the directions that change no equation at the solution.</summary>
    private static ImmutableArray<SketchEntityFreedom> Freedom(SketchEquationSystem system,CadSketch solved,Matrix<double> jacobian,int rank)
    {
        int n=jacobian.ColumnCount;
        double[,] free=new double[Math.Max(0,n-rank),n];
        if(rank==0)for(int i=0;i<n;i++)free[i,i]=1;
        else if(rank<n)
        {
            Matrix<double> vt;
            // The solution stands; only this description of it is missing.
            try{vt=Equilibrated(jacobian).Svd(true).VT;}catch(MathNet.Numerics.NonConvergenceException){return [];}
            for(int i=rank;i<n;i++)for(int j=0;j<n;j++)free[i-rank,j]=vt[i,j];
        }
        var result=ImmutableArray.CreateBuilder<SketchEntityFreedom>();
        foreach(var p in solved.Points)
        {
            int column=system.PointColumn(p.Id);double xx=0,yy=0,xy=0;
            for(int i=0;i<n-rank;i++){double x=free[i,column],y=free[i,column+1];xx+=x*x;yy+=y*y;xy+=x*y;}
            // Principal values of the 2×2 matrix of the motions.
            double mean=(xx+yy)/2,spread=double.Hypot((xx-yy)/2,xy),large=Math.Sqrt(mean+spread),small=Math.Sqrt(Math.Max(0,mean-spread));
            int freedom=large<=NullTolerance?0:small<=NullTolerance*Math.Max(1,large)?1:2;
            Point2d? direction=null;
            if(freedom==1){double angle=.5*Math.Atan2(2*xy,xx-yy);direction=new(Math.Cos(angle),Math.Sin(angle));}
            result.Add(new(p.Id,freedom,direction));
        }
        foreach(var c in solved.Circles)
        {
            int column=system.RadiusColumn(c.Id);double sum=0;for(int i=0;i<n-rank;i++)sum+=free[i,column]*free[i,column];
            result.Add(new(c.Id,Math.Sqrt(sum)<=NullTolerance?0:1,null));
        }
        return result.ToImmutable();
    }
    /// <summary>Every relation that takes part in a dependency: some combination of equations that says nothing new here.</summary>
    private static ImmutableArray<SketchConstraintId> Dependent(SketchEquationSystem system,Matrix<double> jacobian,int rank)
    {
        if(rank>=jacobian.RowCount)return [];
        // Without any variable every equation is a dependency, and there is no decomposition to ask.
        Matrix<double> u;
        try{u=jacobian.ColumnCount==0?Matrix<double>.Build.DenseIdentity(jacobian.RowCount):Equilibrated(jacobian).Svd(true).U;}
        catch(MathNet.Numerics.NonConvergenceException){return [];}
        return system.Groups.Where(g=>Enumerable.Range(g.Start,g.Count).Any(row=>Enumerable.Range(rank,jacobian.RowCount-rank).Any(k=>Math.Abs(u[row,k])>NullTolerance)))
            .Select(g=>g.Constraint).Where(c=>c is not SketchExpressionEndpointEquation).Select(c=>c.Id).ToImmutableArray();
    }
    private static Matrix<double> Equilibrated(Matrix<double> matrix)
    {
        var normalized=matrix.Clone();
        for(int i=0;i<normalized.RowCount;i++)
        {double norm=normalized.Row(i).L2Norm();if(norm>0)for(int j=0;j<normalized.ColumnCount;j++)normalized[i,j]/=norm;}
        return normalized;
    }
}
