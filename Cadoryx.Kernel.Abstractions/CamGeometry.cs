using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>Closed-form distances and intersections of lines and circular arcs in one plane.</summary>
public static class CamGeometry
{
    public static double Distance(Point2d a,Point2d b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    public static double Area(IEnumerable<CamSegment> loop)=>loop.Sum(s=>s.AreaTerm);

    public static (double MinX,double MinY,double MaxX,double MaxY) Bounds(CamSegment s)
    {
        double minX=Math.Min(s.Start.X,s.End.X),minY=Math.Min(s.Start.Y,s.End.Y),maxX=Math.Max(s.Start.X,s.End.X),maxY=Math.Max(s.Start.Y,s.End.Y);
        if(s.IsArc)
        {
            double r=s.Radius;
            for(int i=0;i<4;i++)
            {
                double a=i*Math.PI/2;
                if(AngleInside(s,a)is null)continue;
                var p=new Point2d(s.Center.X+r*Math.Cos(a),s.Center.Y+r*Math.Sin(a));
                minX=Math.Min(minX,p.X);minY=Math.Min(minY,p.Y);maxX=Math.Max(maxX,p.X);maxY=Math.Max(maxY,p.Y);
            }
        }
        return(minX,minY,maxX,maxY);
    }

    /// <summary>The parameter of an absolute angle on an arc, or nothing when the arc does not reach it (within a small slack).</summary>
    private static double? AngleInside(CamSegment arc,double angle,double slack=1e-12)
    {
        double span=Math.Abs(arc.Sweep),turn=(angle-arc.StartAngle)*Math.Sign(arc.Sweep);
        turn-=Math.Floor(turn/Math.Tau)*Math.Tau;
        if(turn<=span+slack)return Math.Min(turn/span,1);
        return turn-Math.Tau>=-slack?0:null;
    }

    /// <summary>The nearest point of a segment as its parameter and distance.</summary>
    public static (double Parameter,double Distance) Project(CamSegment s,Point2d p)
    {
        if(!s.IsArc)
        {
            double dx=s.End.X-s.Start.X,dy=s.End.Y-s.Start.Y,l=dx*dx+dy*dy;
            double t=l<=0?0:Math.Clamp(((p.X-s.Start.X)*dx+(p.Y-s.Start.Y)*dy)/l,0,1);
            return(t,Distance(p,s.At(t)));
        }
        double best=Distance(p,s.Start),parameter=0,end=Distance(p,s.End);
        if(end<best){best=end;parameter=1;}
        double cx=p.X-s.Center.X,cy=p.Y-s.Center.Y,c=Math.Sqrt(cx*cx+cy*cy);
        if(AngleInside(s,c>0?Math.Atan2(cy,cx):s.StartAngle)is {} inside)
        {
            double d=Math.Abs(c-s.Radius);
            if(d<best){best=d;parameter=inside;}
        }
        return(parameter,best);
    }

    /// <summary>Parameters of the common points on both segments; slack is a length, so near misses and touching ends count.</summary>
    public static IEnumerable<(double A,double B)> Intersections(CamSegment a,CamSegment b,double slack)
    {
        foreach(var p in Candidates(a,b,slack))
        {
            var (ta,da)=Project(a,p);var (tb,db)=Project(b,p);
            if(da<=slack&&db<=slack)yield return(ta,tb);
        }
        // Touching ends and overlapping pieces meet at end points.
        foreach(var p in new[]{a.Start,a.End})if(Project(b,p) is var (t,d)&&d<=slack)yield return(p==a.Start?0:1,t);
        foreach(var p in new[]{b.Start,b.End})if(Project(a,p) is var (t,d)&&d<=slack)yield return(t,p==b.Start?0:1);
    }
    private static IEnumerable<Point2d> Candidates(CamSegment a,CamSegment b,double slack)
    {
        if(!a.IsArc&&!b.IsArc)
        {
            double ax=a.End.X-a.Start.X,ay=a.End.Y-a.Start.Y,bx=b.End.X-b.Start.X,by=b.End.Y-b.Start.Y,cross=ax*by-ay*bx;
            if(Math.Abs(cross)<=1e-14*Math.Sqrt((ax*ax+ay*ay)*(bx*bx+by*by)))yield break;
            double t=((b.Start.X-a.Start.X)*by-(b.Start.Y-a.Start.Y)*bx)/cross;
            yield return new(a.Start.X+ax*t,a.Start.Y+ay*t);yield break;
        }
        if(a.IsArc&&b.IsArc)
        {
            double dx=b.Center.X-a.Center.X,dy=b.Center.Y-a.Center.Y,d=Math.Sqrt(dx*dx+dy*dy),ra=a.Radius,rb=b.Radius;
            if(d<=1e-12||d>ra+rb+slack||d<Math.Abs(ra-rb)-slack)yield break;
            double x=(d*d+ra*ra-rb*rb)/(2*d),h=ra*ra-x*x;
            double root=h>0?Math.Sqrt(h):0;
            for(int sign=-1;sign<=1;sign+=2)
            {
                yield return new(a.Center.X+(dx*x-dy*root*sign)/d,a.Center.Y+(dy*x+dx*root*sign)/d);
                if(root==0)yield break;
            }
            yield break;
        }
        var line=a.IsArc?b:a;var arc=a.IsArc?a:b;
        double lx=line.End.X-line.Start.X,ly=line.End.Y-line.Start.Y,length=Math.Sqrt(lx*lx+ly*ly);
        if(length<=0)yield break;
        lx/=length;ly/=length;
        double along=(arc.Center.X-line.Start.X)*lx+(arc.Center.Y-line.Start.Y)*ly,off=(arc.Center.X-line.Start.X)*ly-(arc.Center.Y-line.Start.Y)*lx,r=arc.Radius;
        if(Math.Abs(off)>r+slack)yield break;
        double half=r*r-off*off;half=half>0?Math.Sqrt(half):0;
        yield return new(line.Start.X+lx*(along-half),line.Start.Y+ly*(along-half));
        if(half>0)yield return new(line.Start.X+lx*(along+half),line.Start.Y+ly*(along+half));
    }

    /// <summary>Smallest distance between two segments.</summary>
    public static double Distance(CamSegment a,CamSegment b)
    {
        double best=Math.Min(Math.Min(Project(b,a.Start).Distance,Project(b,a.End).Distance),Math.Min(Project(a,b.Start).Distance,Project(a,b.End).Distance));
        foreach(var p in Candidates(a,b,0))if(Project(a,p).Distance<=1e-9&&Project(b,p).Distance<=1e-9)return 0;
        // Away from crossings and ends the nearest points lie on the common normal, which passes through an arc's centre.
        if(a.IsArc)best=Math.Min(best,OnNormals(a,b));
        if(b.IsArc)best=Math.Min(best,OnNormals(b,a));
        return best;
    }
    private static double OnNormals(CamSegment arc,CamSegment other)
    {
        var (_,near)=Project(other,arc.Center);double best=double.PositiveInfinity;
        if(near<=0&&!other.IsArc)return best;
        // The foot of the centre on the other curve (for a circle also the far side), then back onto this arc.
        foreach(var foot in Feet(other,arc.Center))best=Math.Min(best,Project(arc,foot).Distance);
        return best;
    }
    private static IEnumerable<Point2d> Feet(CamSegment s,Point2d p)
    {
        yield return s.At(Project(s,p).Parameter);
        if(!s.IsArc)yield break;
        double x=p.X-s.Center.X,y=p.Y-s.Center.Y;
        if(x*x+y*y<=0)yield break;
        double far=Math.Atan2(-y,-x);
        if(AngleInside(s,far)is {} t)yield return s.At(t);
    }
}
