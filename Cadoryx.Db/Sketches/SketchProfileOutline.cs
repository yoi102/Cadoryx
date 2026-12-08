using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Sketches;

/// <summary>
/// The outer boundary of a sketch profile as a closed polyline in the sketch plane, for showing the profile in the 3D view and for
/// finding the profile under a click (2026-12-09: extrude and revolve take the region clicked in the view, as other CAD do, instead of
/// only a name chosen from a list). Curves are sampled; an ellipse, a free-form or an expression curve is drawn as its chord, which is
/// enough to show and to click but is no geometry: the feature itself always uses the exact profile.
/// </summary>
public static class SketchProfileOutline
{
    private const int ArcSamples=48,CurveSamples=32;

    /// <summary>The outer boundary, closed (the first point is not repeated); empty for a profile with no area of its own.</summary>
    public static ImmutableArray<Point2d> Outer(SketchProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var points=new List<Point2d>();
        if(!profile.BoundaryCurves.IsDefaultOrEmpty)foreach(var curve in profile.BoundaryCurves)AddCurve(points,curve);
        else if(profile.Circle is {} circle)AddCircle(points,circle);
        else if(profile.Arc is {} arc)AddCurve(points,new SketchBoundaryCurve(arc.Start,arc.End,arc.Middle));
        else if(profile.Bezier is {} bezier)AddCurve(points,new SketchBoundaryCurve(bezier.Start,bezier.End){BezierControl=bezier.Control});
        else if(profile.Spline is {Controls.IsDefaultOrEmpty:false} spline)
            for(int i=0;i<=CurveSamples*Math.Max(1,spline.Controls.Length/2);i++)
                points.Add(SketchSplineGeometry.At(spline.Controls,i/(double)(CurveSamples*Math.Max(1,spline.Controls.Length/2)),spline.Knots));
        else if(!profile.Points.IsDefaultOrEmpty)points.AddRange(profile.Points);
        // Drop repeated points (a curve's end is the next one's start) and the closing point.
        var result=new List<Point2d>();
        foreach(var p in points)if(result.Count==0||Distance(result[^1],p)>1e-9)result.Add(p);
        if(result.Count>1&&Distance(result[0],result[^1])<=1e-9)result.RemoveAt(result.Count-1);
        return result.Count>=3?[..result]:[];
    }

    /// <summary>The area enclosed by a closed polyline (always positive).</summary>
    public static double Area(ImmutableArray<Point2d> outline)
    {
        double twice=0;
        for(int i=0;i<outline.Length;i++){var a=outline[i];var b=outline[(i+1)%outline.Length];twice+=a.X*b.Y-b.X*a.Y;}
        return Math.Abs(twice)/2;
    }

    /// <summary>Whether a point of the sketch plane is inside a closed polyline (even-odd rule).</summary>
    public static bool Contains(ImmutableArray<Point2d> outline,Point2d point)
    {
        bool inside=false;
        for(int i=0,j=outline.Length-1;i<outline.Length;j=i++)
        {
            var a=outline[i];var b=outline[j];
            if((a.Y>point.Y)!=(b.Y>point.Y)&&point.X<(b.X-a.X)*(point.Y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
        }
        return inside;
    }

    /// <summary>The distance from a point to a segment, in the units of the sketch.</summary>
    public static double DistanceToSegment(Point2d point,Point2d start,Point2d end)
    {
        double dx=end.X-start.X,dy=end.Y-start.Y,length=dx*dx+dy*dy;
        double t=length<=1e-18?0:Math.Clamp(((point.X-start.X)*dx+(point.Y-start.Y)*dy)/length,0,1);
        return Distance(point,new(start.X+t*dx,start.Y+t*dy));
    }

    private static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);

    private static void AddCircle(List<Point2d> points,CircularSketchRegion circle)
    {
        for(int i=0;i<ArcSamples*2;i++)
        {
            double angle=i*Math.PI/ArcSamples;
            points.Add(new(circle.Center.X+circle.Radius*Math.Cos(angle),circle.Center.Y+circle.Radius*Math.Sin(angle)));
        }
    }

    private static void AddCurve(List<Point2d> points,SketchBoundaryCurve curve)
    {
        if(curve.Middle is {} middle)
        {
            SketchArcGeometry arc;
            try{arc=SketchArcGeometry.Through(curve.Start,middle,curve.End);}
            catch(CadValidationException){points.Add(curve.Start);points.Add(curve.End);return;}
            int count=Math.Max(4,(int)Math.Ceiling(Math.Abs(arc.SweepAngle)/(Math.PI/ArcSamples)));
            for(int i=0;i<=count;i++)
            {
                double angle=arc.StartAngle+arc.SweepAngle*i/count;
                points.Add(new(arc.Center.X+arc.Radius*Math.Cos(angle),arc.Center.Y+arc.Radius*Math.Sin(angle)));
            }
            return;
        }
        if(curve.BezierControl is {} control)
        {
            for(int i=0;i<=CurveSamples;i++)points.Add(SketchBezierGeometry.At(curve.Start,control,curve.End,i/(double)CurveSamples));
            return;
        }
        if(!curve.SplineControls.IsDefaultOrEmpty)
        {
            for(int i=0;i<=CurveSamples;i++)points.Add(SketchSplineGeometry.At(curve.SplineControls,i/(double)CurveSamples,curve.SplineKnots));
            return;
        }
        points.Add(curve.Start);points.Add(curve.End);
    }
}
