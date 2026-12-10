using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): true circles in developed blanks. Cutting and unfolding hand back circles
/// as B-splines that approximate them (a hole cut through a bend comes back so, and so does a round cut through a plate); a contour edge, or a
/// whole loop, that lies within <see cref="BlankCircleToleranceMm"/> of one circle at every one of many points along it is written as that
/// arc or circle, so views, sizes and the flat DXF show the circle. An arc keeps the edge's own ends; a B-spline edge that is straight within
/// the same tolerance (the side of a cut-out) is written as its line; anything else stays the exact B-spline.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    /// <summary>How far a contour may stray from a circle and still be written as that circle: 0.1 µm.</summary>
    internal const double BlankCircleToleranceMm=1e-4;
    /// <summary>The number of steps an edge is checked at.</summary>
    private const int BlankCircleSteps=512;

    /// <summary>The arc (or, for a closed edge, the circle) that <paramref name="points"/>, sampled along an edge from <paramref name="from"/>
    /// to <paramref name="to"/>, lie on within <see cref="BlankCircleToleranceMm"/>; null if there is none or the edge is all but straight.</summary>
    private static FlatPatternCurve? BlankCircle(IReadOnlyList<Point2d> points,Point2d from,Point2d to)
    {
        if(points.Count<8||FitCircle(points) is not {} fit)return null;
        var (center,radius)=fit;
        bool closed=Distance(from,to)<=1e-9;
        if(!closed)
        {
            // Through both ends exactly: the centre moves onto their perpendicular bisector.
            var middle=new Point2d((from.X+to.X)/2,(from.Y+to.Y)/2);double cx=to.X-from.X,cy=to.Y-from.Y,chord=Math.Sqrt(cx*cx+cy*cy);
            if(chord<=1e-9)return null;
            double nx=-cy/chord,ny=cx/chord,along=(center.X-middle.X)*nx+(center.Y-middle.Y)*ny;
            center=new(middle.X+nx*along,middle.Y+ny*along);radius=Distance(center,from);
            // An all but straight edge keeps its curve.
            double sagitta=points.Max(p=>Math.Abs((p.X-from.X)*nx+(p.Y-from.Y)*ny));
            if(sagitta<=10*BlankCircleToleranceMm)return null;
        }
        if(!double.IsFinite(radius)||radius<=1e-6||radius>1e7)return null;
        if(points.Any(p=>Math.Abs(Distance(p,center)-radius)>BlankCircleToleranceMm))return null;
        double turn=Turn(points,center);
        if(closed)return Math.Abs(Math.Abs(turn)-Math.Tau)<=1e-6?FlatPatternCurve.Circle(center,radius):null;
        if(Math.Abs(turn)>Math.Tau+1e-9)return null;
        var arc=FlatPatternCurve.Arc(center,radius,Math.Atan2(from.Y-center.Y,from.X-center.X),turn);
        return Distance(arc.Start,from)<=1e-6&&Distance(arc.End,to)<=1e-6?arc:null;
    }

    /// <summary>A loop of arcs and circle-like curves going once around one circle is that circle.</summary>
    private static ImmutableArray<FlatPatternCurve> BlankLoopCircle(ImmutableArray<FlatPatternCurve> curves)
    {
        if(curves.Length<2||curves.Any(c=>c.Kind!=FlatPatternCurveKind.Arc))return curves;
        var points=curves.SelectMany((c,i)=>Enumerable.Range(i==0?0:1,BlankCircleSteps/4).Select(k=>c.At(k/(double)(BlankCircleSteps/4-1)))).ToList();
        if(Distance(curves[0].Start,curves[^1].End)>1e-6||FitCircle(points) is not {} fit)return curves;
        var (center,radius)=fit;
        if(points.Any(p=>Math.Abs(Distance(p,center)-radius)>BlankCircleToleranceMm)||curves.Any(c=>Distance(c.Center,center)>BlankCircleToleranceMm))return curves;
        return Math.Abs(Math.Abs(curves.Sum(c=>c.Sweep))-Math.Tau)<=1e-6?[FlatPatternCurve.Circle(center,radius)]:curves;
    }

    /// <summary>The line from <paramref name="from"/> to <paramref name="to"/> when every point of the edge lies on it within
    /// <see cref="BlankCircleToleranceMm"/>, in order: a straight edge the body carries as a B-spline (the side of a cut-out, say).</summary>
    private static FlatPatternCurve? BlankLine(IReadOnlyList<Point2d> points,Point2d from,Point2d to)
    {
        double length=Distance(from,to);if(length<=10*BlankCircleToleranceMm)return null;
        double ux=(to.X-from.X)/length,uy=(to.Y-from.Y)/length,last=-BlankCircleToleranceMm;
        foreach(var p in points)
        {
            double along=(p.X-from.X)*ux+(p.Y-from.Y)*uy,off=-(p.X-from.X)*uy+(p.Y-from.Y)*ux;
            if(Math.Abs(off)>BlankCircleToleranceMm||along<last-BlankCircleToleranceMm||along>length+BlankCircleToleranceMm)return null;
            last=Math.Max(last,along);
        }
        return FlatPatternCurve.Line(from,to);
    }
    private static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static double Turn(IReadOnlyList<Point2d> points,Point2d center)
    {
        double turn=0;
        for(int i=1;i<points.Count;i++)
            turn+=Math.IEEERemainder(Math.Atan2(points[i].Y-center.Y,points[i].X-center.X)-Math.Atan2(points[i-1].Y-center.Y,points[i-1].X-center.X),Math.Tau);
        return turn;
    }

    /// <summary>The circle nearest the points: an algebraic fit refined by Gauss-Newton steps on the distances.</summary>
    private static (Point2d Center,double Radius)? FitCircle(IReadOnlyList<Point2d> points)
    {
        double mx=points.Average(p=>p.X),my=points.Average(p=>p.Y);
        double suu=0,svv=0,suv=0,suuu=0,svvv=0,suvv=0,svuu=0;
        foreach(var p in points)
        {
            double u=p.X-mx,v=p.Y-my;
            suu+=u*u;svv+=v*v;suv+=u*v;suuu+=u*u*u;svvv+=v*v*v;suvv+=u*v*v;svuu+=v*u*u;
        }
        double det=suu*svv-suv*suv;
        if(Math.Abs(det)<=1e-18*Math.Max(1,suu*svv))return null;
        double bu=(suuu+suvv)/2,bv=(svvv+svuu)/2;
        double uc=(bu*svv-bv*suv)/det,vc=(bv*suu-bu*suv)/det;
        double cx=mx+uc,cy=my+vc,r=Math.Sqrt(uc*uc+vc*vc+(suu+svv)/points.Count);
        for(int step=0;step<8;step++)
        {
            double a11=0,a12=0,a13=0,a22=0,a23=0,a33=0,b1=0,b2=0,b3=0;
            foreach(var p in points)
            {
                double dx=p.X-cx,dy=p.Y-cy,d=Math.Sqrt(dx*dx+dy*dy);if(d<=1e-12)return null;
                double j1=-dx/d,j2=-dy/d,j3=-1,res=d-r;
                a11+=j1*j1;a12+=j1*j2;a13+=j1*j3;a22+=j2*j2;a23+=j2*j3;a33+=j3*j3;b1-=j1*res;b2-=j2*res;b3-=j3*res;
            }
            // Solve the 3 × 3 normal equations by Cramer's rule.
            double D=a11*(a22*a33-a23*a23)-a12*(a12*a33-a23*a13)+a13*(a12*a23-a22*a13);
            if(Math.Abs(D)<=1e-300)break;
            double x1=(b1*(a22*a33-a23*a23)-a12*(b2*a33-a23*b3)+a13*(b2*a23-a22*b3))/D;
            double x2=(a11*(b2*a33-b3*a23)-b1*(a12*a33-a23*a13)+a13*(a12*b3-b2*a13))/D;
            double x3=(a11*(a22*b3-a23*b2)-a12*(a12*b3-b2*a13)+b1*(a12*a23-a22*a13))/D;
            cx+=x1;cy+=x2;r+=x3;
            if(Math.Abs(x1)+Math.Abs(x2)+Math.Abs(x3)<=1e-13*Math.Max(1,r))break;
        }
        return double.IsFinite(cx)&&double.IsFinite(cy)&&double.IsFinite(r)&&r>0?(new Point2d(cx,cy),r):null;
    }
}
