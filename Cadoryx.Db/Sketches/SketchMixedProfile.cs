using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Sketches;

/// <summary>One directed boundary edge; a middle point makes it an exact circular arc.</summary>
public sealed record SketchBoundaryCurve(Point2d Start,Point2d End,Point2d? Middle=null)
{
    public Point2d? BezierControl {get;init;}
    public ImmutableArray<Point2d> SplineControls {get;init;}=[];
    public CubicSplineKnotVector? SplineKnots {get;init;}
    public SketchEllipseGeometry? Ellipse {get;init;}
    public SketchFreeformGeometry? Freeform {get;init;}
    public SketchCurveExpressionGeometry? Expression {get;init;}
    [JsonIgnore] public CubicSplineDefinition SplineDefinition=>CubicSplineKnotVector.Definition(SplineControls,SplineKnots);
    public SketchBoundaryCurve Reversed()=>this with{Start=End,End=Start,
        SplineControls=SplineControls.Reverse().ToImmutableArray(),SplineKnots=SplineKnots?.Reverse(),Ellipse=Ellipse?.Reversed(),Freeform=Freeform?.Reverse(),Expression=Expression?.Reverse()};
}

/// <summary>Exact, bounded line/arc loops. Curves stay ordered and directed.</summary>
public static class SketchMixedProfile
{
    private const double Tolerance=1e-7;
    private static bool HasFree(SketchBoundaryCurve c)=>c.BezierControl is not null||!c.SplineControls.IsDefaultOrEmpty;
    private static Point2d[] Samples(SketchBoundaryCurve curve)
    {
        if(curve.BezierControl is {} control)
            return Enumerable.Range(0,129).Select(i=>SketchBezierGeometry.At(curve.Start,control,curve.End,i/128d)).ToArray();
        if(!curve.SplineControls.IsDefaultOrEmpty)
            return Enumerable.Range(0,129).Select(i=>SketchSplineGeometry.At(curve.SplineControls,i/128d,curve.SplineKnots)).ToArray();
        return [curve.Start,curve.End];
    }
    public static bool Same(SketchBoundaryCurve a,SketchBoundaryCurve b)=>
        a.Start==b.Start&&a.End==b.End&&a.Middle==b.Middle&&a.BezierControl==b.BezierControl&&a.Ellipse==b.Ellipse&&SketchFreeformGeometry.Same(a.Freeform,b.Freeform)&&
        (a.Expression is null?b.Expression is null:b.Expression is {} expression&&a.Expression.SameValues(expression))&&
        (a.SplineControls.IsDefaultOrEmpty?ImmutableArray<Point2d>.Empty:a.SplineControls)
            .SequenceEqual(b.SplineControls.IsDefaultOrEmpty?ImmutableArray<Point2d>.Empty:b.SplineControls)&&
        (a.SplineControls.IsDefaultOrEmpty?a.SplineKnots is null&&b.SplineKnots is null:
            CubicSplineKnotVector.Same(a.SplineControls,a.SplineKnots,b.SplineControls,b.SplineKnots));
    public static bool SameLoop(ImmutableArray<SketchBoundaryCurve> a,ImmutableArray<SketchBoundaryCurve> b)=>
        a.Length==b.Length&&a.Zip(b).All(pair=>Same(pair.First,pair.Second));

    public static ImmutableArray<SketchBoundaryCurve> Polygon(ImmutableArray<Point2d> vertices)=>
        Enumerable.Range(0,vertices.Length).Select(i=>new SketchBoundaryCurve(vertices[i],vertices[(i+1)%vertices.Length])).ToImmutableArray();

    public static ImmutableArray<SketchBoundaryCurve> Circle(CircularSketchRegion circle)
    {
        var left=new Point2d(circle.Center.X-circle.Radius,circle.Center.Y);
        var right=new Point2d(circle.Center.X+circle.Radius,circle.Center.Y);
        return [new(left,right,new(circle.Center.X,circle.Center.Y-circle.Radius)),
            new(right,left,new(circle.Center.X,circle.Center.Y+circle.Radius))];
    }

    /// <summary>Every hole must be strictly inside the outer loop; all holes must be disjoint.</summary>
    public static void ValidateHoles(ImmutableArray<SketchBoundaryCurve> outer,
        ImmutableArray<ImmutableArray<SketchBoundaryCurve>> holes)
    {
        if(outer.Concat(holes.SelectMany(h=>h)).Any(c=>c.Ellipse is not null||c.Freeform is not null||c.Expression is not null))
            throw CadMessage.Failure("Db.ValidateCopiedConicFreeformHoles","Validate copied conic/freeform holes with the exact native region service.");
        foreach(var hole in holes)
        {
            if(Touch(outer,hole)||!Contains(outer,InteriorProbe(hole)))
                throw CadMessage.Failure("Db.HoleStrictlyInsideOuterBoundary","A hole must be strictly inside the outer boundary.");
        }
        for(int i=0;i<holes.Length;i++)for(int j=i+1;j<holes.Length;j++)
            if(Touch(holes[i],holes[j])||Contains(holes[i],InteriorProbe(holes[j]))||
                Contains(holes[j],InteriorProbe(holes[i])))
                throw CadMessage.Failure("Db.HolesTouchOverlapNest","Holes touch, overlap or nest.");
    }

    /// <summary>One bounded nesting level: every island is strictly inside exactly one hole.</summary>
    public static void ValidateIslands(ImmutableArray<ImmutableArray<SketchBoundaryCurve>> holes,
        ImmutableArray<ImmutableArray<SketchBoundaryCurve>> islands)
    {
        if(holes.Concat(islands).SelectMany(h=>h).Any(c=>c.Ellipse is not null||c.Freeform is not null||c.Expression is not null))
            throw CadMessage.Failure("Db.ValidateCopiedConicFreeformIslands","Validate copied conic/freeform islands with the exact native region service.");
        foreach(var island in islands)
        {
            int parents=holes.Count(h=>!Touch(h,island)&&Contains(h,InteriorProbe(island)));
            if(parents!=1||holes.Any(h=>Touch(h,island)))
                throw CadMessage.Failure("Db.IslandStrictlyInsideHole","An island must be strictly inside one hole.");
        }
        for(int i=0;i<islands.Length;i++)for(int j=i+1;j<islands.Length;j++)
            if(Touch(islands[i],islands[j])||Contains(islands[i],InteriorProbe(islands[j]))||
                Contains(islands[j],InteriorProbe(islands[i])))
                throw CadMessage.Failure("Db.IslandsTouchOverlapNest","Islands touch, overlap or nest.");
    }

    private static Point2d InteriorProbe(ImmutableArray<SketchBoundaryCurve> curves)
    {
        var c=curves[0];
        return c.Middle is {} middle?SketchArcGeometry.Through(c.Start,middle,c.End).At(.37):
            HasFree(c)?Samples(c)[47]:
            new((c.Start.X+c.End.X)/2,(c.Start.Y+c.End.Y)/2);
    }

    private static bool Touch(ImmutableArray<SketchBoundaryCurve> a,ImmutableArray<SketchBoundaryCurve> b)=>
        a.Any(first=>b.Any(second=>Intersections(first,second).Any()));
    public static bool Touches(ImmutableArray<SketchBoundaryCurve> a,ImmutableArray<SketchBoundaryCurve> b)=>
        a.Concat(b).Any(c=>c.Ellipse is not null||c.Freeform is not null||c.Expression is not null)?throw CadMessage.Failure("Db.ClassifyCopiedCurvesExactNative","Classify copied curves with the exact native region service."):Touch(a,b);
    public static bool StrictlyContains(ImmutableArray<SketchBoundaryCurve> outer,ImmutableArray<SketchBoundaryCurve> inner)=>
        outer.Concat(inner).Any(c=>c.Ellipse is not null||c.Freeform is not null||c.Expression is not null)?throw CadMessage.Failure("Db.ClassifyCopiedCurvesExactNative","Classify copied curves with the exact native region service."):
        !Touch(outer,inner)&&Contains(outer,InteriorProbe(inner));

    private static bool Contains(ImmutableArray<SketchBoundaryCurve> boundary,Point2d point)
    {
        // Select a nearby ray that avoids vertices. The caller has already rejected boundary contact.
        double y=point.Y;
        for(int attempt=0;attempt<8&&boundary.Any(c=>Math.Abs(c.Start.Y-y)<1e-10||Math.Abs(c.End.Y-y)<1e-10);attempt++)
            y=point.Y+(attempt+1)*1e-9;
        int crossings=0;
        foreach(var curve in boundary)
        {
            if(HasFree(curve))
            {
                var samples=Samples(curve);
                for(int i=1;i<samples.Length;i++)
                    if((samples[i-1].Y>y)!=(samples[i].Y>y)&&
                       samples[i-1].X+(y-samples[i-1].Y)*(samples[i].X-samples[i-1].X)/(samples[i].Y-samples[i-1].Y)>point.X)
                        crossings++;
                continue;
            }
            if(curve.Middle is not {} middle)
            {
                if((curve.Start.Y>y)!=(curve.End.Y>y)&&
                    curve.Start.X+(y-curve.Start.Y)*(curve.End.X-curve.Start.X)/(curve.End.Y-curve.Start.Y)>point.X)
                    crossings++;
                continue;
            }
            var arc=SketchArcGeometry.Through(curve.Start,middle,curve.End);
            double sine=(y-arc.Center.Y)/arc.Radius;
            if(Math.Abs(sine)>=1)continue; // tangent ray has no parity change
            double angle=Math.Asin(sine);
            foreach(var theta in new[]{angle,Math.PI-angle})
            {
                var hit=new Point2d(arc.Center.X+arc.Radius*Math.Cos(theta),y);
                // Ray parity must not count the neighboring arc again near a shared endpoint.
                if(hit.X>point.X&&OnArc(hit,arc,strict:true))crossings++;
            }
        }
        return (crossings&1)!=0;
    }

    public static void Validate(ImmutableArray<SketchBoundaryCurve> curves)
    {
        if(curves.IsDefault||curves.Length is <1 or >256||curves.Length<3&&!curves.Any(c=>c.Ellipse is not null||c.Freeform is not null||c.Expression is not null)||!curves.Any(c=>c.Middle is not null||HasFree(c)||c.Ellipse is not null||c.Freeform is not null||c.Expression is not null))
            throw CadMessage.Failure("Db.MixedProfileRequiresCurvedEdge","A mixed profile requires a curved edge and three boundary curves.");
        for(int i=0;i<curves.Length;i++)
        {
            var curve=curves[i];var next=curves[(i+1)%curves.Length];
            CadGuard.Finite(curve.Start.X,curve.Start.Y,curve.End.X,curve.End.Y);
            if(curve.SplineControls.IsDefault)throw CadMessage.Failure("Db.UninitializedBoundarySplineControls","Uninitialized boundary spline controls.");
            if(curve.Expression is {} expression)
            {
                expression.Validate();
                if(curve.Freeform is not null||curve.Ellipse is not null||curve.Middle is not null||curve.BezierControl is not null||!curve.SplineControls.IsEmpty||curve.SplineKnots is not null||
                    Distance(curve.Start,expression.At(0))>Tolerance||Distance(curve.End,expression.At(1))>Tolerance)
                    throw CadMessage.Failure("Db.InvalidOwnedExpressionBoundary","Invalid owned expression boundary.");
            }
            if(curve.Freeform is {} freeform)
            {
                freeform.Validate();
                if(curve.Ellipse is not null||curve.Middle is not null||curve.BezierControl is not null||!curve.SplineControls.IsEmpty||curve.SplineKnots is not null||
                   Distance(curve.Start,freeform.At(0))>Tolerance||Distance(curve.End,freeform.At(1))>Tolerance)
                    throw CadMessage.Failure("Db.InvalidCopiedFreeformBoundary","Invalid copied freeform boundary.");
            }
            if(curve.Ellipse is {} ellipse)
            {
                ellipse.Validate();
                if(curve.Middle is not null||curve.BezierControl is not null||!curve.SplineControls.IsEmpty||
                    Distance(curve.Start,ellipse.At(0))>Tolerance||Distance(curve.End,ellipse.At(1))>Tolerance)
                    throw CadMessage.Failure("Db.InvalidExactEllipseBoundary","Invalid exact ellipse boundary.");
            }
            if(curve.SplineControls.IsDefault||curve.SplineKnots is not null&&curve.SplineControls.IsEmpty||
               (curve.Middle is not null&&(curve.BezierControl is not null||!curve.SplineControls.IsEmpty))||
               (curve.BezierControl is not null&&!curve.SplineControls.IsEmpty))
                throw CadMessage.Failure("Db.MixedEdgeExactlyCurveRepresentation","A mixed edge must have exactly one curve representation.");
            if(curve.BezierControl is {} control)SketchBezierGeometry.Validate(curve.Start,control,curve.End);
            if(!curve.SplineControls.IsEmpty)
            {
                SketchSplineGeometry.Validate(curve.SplineControls,curve.SplineKnots);
                if(Distance(curve.Start,curve.SplineControls[0])>Tolerance||
                   Distance(curve.End,curve.SplineControls[^1])>Tolerance)
                    throw CadMessage.Failure("Db.SplineControlsNotMatchMixed","Spline controls do not match the mixed edge endpoints.");
            }
            if(curve.Middle is {} middle)
            {
                _=SketchArcGeometry.Through(curve.Start,middle,curve.End);
            }
            else if(!HasFree(curve)&&curve.Ellipse is null&&curve.Freeform is null&&curve.Expression is null&&Distance(curve.Start,curve.End)<=Tolerance)
                throw CadMessage.Failure("Db.MixedProfileContainsZeroLength","Mixed profile contains a zero-length line.");
            if(Distance(curve.End,next.Start)>Tolerance)
                throw CadMessage.Failure("Db.MixedBoundaryCurvesNotForm","Mixed boundary curves do not form a closed chain.");
        }
        // New author curves are checked as exact BRep regions by the kernel.
        // A display tessellation cannot prove their topology or area.
        if(curves.Any(c=>c.SplineKnots is not null||c.Ellipse is not null||c.Freeform is not null||c.Expression is not null))return;
        double area=0;
        foreach(var curve in curves)
        {
            area+=(curve.Start.X*curve.End.Y-curve.End.X*curve.Start.Y)/2;
            if(curve.Middle is {} middle)
            {
                var arc=SketchArcGeometry.Through(curve.Start,middle,curve.End);
                area+=arc.Radius*arc.Radius*(arc.SweepAngle-Math.Sin(arc.SweepAngle))/2;
            }
            if(HasFree(curve))
            {
                area-=(curve.Start.X*curve.End.Y-curve.End.X*curve.Start.Y)/2;
                var samples=Samples(curve);
                for(int i=1;i<samples.Length;i++)
                    area+=(samples[i-1].X*samples[i].Y-samples[i].X*samples[i-1].Y)/2;
            }
        }
        if(!double.IsFinite(area)||Math.Abs(area)<=Tolerance*Tolerance)
            throw CadMessage.Failure("Db.MixedProfileNoEnclosedArea","Mixed profile has no enclosed area.");
        for(int i=0;i<curves.Length;i++)for(int j=i+1;j<curves.Length;j++)
        {
            var first=curves[i];var second=curves[j];
            bool adjacent=j==i+1||i==0&&j==curves.Length-1;
            var shared=j==i+1?first.End:curves[0].Start;
            var hits=Intersections(first,second).ToArray();
            if(hits.Any(hit=>!adjacent||Distance(hit,shared)>Tolerance))
                throw CadMessage.Failure("Db.MixedProfileIntersectsTouchesItself","Mixed profile intersects or touches itself.");
        }
    }

    private static IEnumerable<Point2d> Intersections(SketchBoundaryCurve a,SketchBoundaryCurve b)
    {
        if(HasFree(a)||HasFree(b))
        {
            var aa=Samples(a);var bb=Samples(b);
            for(int i=1;i<aa.Length;i++)for(int j=1;j<bb.Length;j++)
            {
                var first=new SketchBoundaryCurve(aa[i-1],aa[i]);
                var second=new SketchBoundaryCurve(bb[j-1],bb[j]);
                if(a.Middle is not null)first=a;
                if(b.Middle is not null)second=b;
                foreach(var hit in Intersections(first,second))yield return hit;
            }
            yield break;
        }
        if(a.Middle is not null&&b.Middle is not null)
        {
            var first=SketchArcGeometry.Through(a.Start,a.Middle.Value,a.End);
            var second=SketchArcGeometry.Through(b.Start,b.Middle.Value,b.End);
            double d=Distance(first.Center,second.Center);
            if(d<=Tolerance&&Math.Abs(first.Radius-second.Radius)<=Tolerance)
            {
                foreach(var point in new[]{a.Start,a.End,a.Middle.Value,b.Start,b.End,b.Middle.Value})
                    if(OnArc(point,first)&&OnArc(point,second))yield return point;
                yield break;
            }
            if(d<=Tolerance||d>first.Radius+second.Radius+Tolerance||
                d<Math.Abs(first.Radius-second.Radius)-Tolerance)yield break;
            double along=(first.Radius*first.Radius-second.Radius*second.Radius+d*d)/(2*d);
            double heightSquared=first.Radius*first.Radius-along*along;
            if(heightSquared < -Tolerance)yield break;
            double height=Math.Sqrt(Math.Max(0,heightSquared));
            double dx=(second.Center.X-first.Center.X)/d,dy=(second.Center.Y-first.Center.Y)/d;
            foreach(double sign in new[]{-1d,1d})
            {
                var hit=new Point2d(first.Center.X+along*dx-sign*height*dy,
                    first.Center.Y+along*dy+sign*height*dx);
                if(OnArc(hit,first)&&OnArc(hit,second))yield return hit;
            }
            yield break;
        }
        if(a.Middle is not null){foreach(var hit in ArcLine(a,b))yield return hit;yield break;}
        if(b.Middle is not null){foreach(var hit in ArcLine(b,a))yield return hit;yield break;}
        var p=a.Start;var r=Subtract(a.End,a.Start);var q=b.Start;var s=Subtract(b.End,b.Start);
        double denominator=Cross(r,s),qp=Cross(Subtract(q,p),r);
        if(Math.Abs(denominator)<=1e-12)
        {
            if(Math.Abs(qp)>Tolerance*Length(r))yield break;
            foreach(var candidate in new[]{a.Start,a.End,b.Start,b.End})
                if(OnSegment(candidate,a.Start,a.End)&&OnSegment(candidate,b.Start,b.End))yield return candidate;
            yield break;
        }
        double t=Cross(Subtract(q,p),s)/denominator,u=Cross(Subtract(q,p),r)/denominator;
        if(t>=-Tolerance&&t<=1+Tolerance&&u>=-Tolerance&&u<=1+Tolerance)
            yield return new(p.X+t*r.X,p.Y+t*r.Y);
    }
    private static IEnumerable<Point2d> ArcLine(SketchBoundaryCurve arcCurve,SketchBoundaryCurve line)
    {
        var arc=SketchArcGeometry.Through(arcCurve.Start,arcCurve.Middle!.Value,arcCurve.End);
        var direction=Subtract(line.End,line.Start);double length=Length(direction);
        double dx=direction.X/length,dy=direction.Y/length;
        double along=(arc.Center.X-line.Start.X)*dx+(arc.Center.Y-line.Start.Y)*dy;
        var foot=new Point2d(line.Start.X+along*dx,line.Start.Y+along*dy);double distance=Distance(foot,arc.Center);
        if(distance>arc.Radius+Tolerance)yield break;
        // A tiny positive discriminant at an exact tangent used to create two false intersections.
        double half=Math.Abs(distance-arc.Radius)<=1e-12*Math.Max(1,arc.Radius)?0:
            Math.Sqrt(Math.Max(0,(arc.Radius-distance)*(arc.Radius+distance)));
        foreach(double offset in half==0?new[]{0d}:new[]{-half,half})
        {
            double t=(along+offset)/length;
            if(t < -Tolerance||t > 1+Tolerance)continue;
            var hit=new Point2d(foot.X+offset*dx,foot.Y+offset*dy);
            if(OnArc(hit,arc))yield return hit;
        }
    }
    private static bool OnArc(Point2d point,SketchArcGeometry arc,bool strict=false)
    {
        static double Forward(double value)=>((value%Math.Tau)+Math.Tau)%Math.Tau;
        double angle=Math.Atan2(point.Y-arc.Center.Y,point.X-arc.Center.X);
        double progress=arc.SweepAngle>0?Forward(angle-arc.StartAngle):Forward(arc.StartAngle-angle);
        return Math.Abs(Distance(point,arc.Center)-arc.Radius)<=Tolerance&&
            progress<=Math.Abs(arc.SweepAngle)+(strict?0:Tolerance/arc.Radius);
    }
    private static bool OnSegment(Point2d p,Point2d a,Point2d b)=>
        DistanceToLine(p,a,b)<=Tolerance&&p.X>=Math.Min(a.X,b.X)-Tolerance&&p.X<=Math.Max(a.X,b.X)+Tolerance&&
        p.Y>=Math.Min(a.Y,b.Y)-Tolerance&&p.Y<=Math.Max(a.Y,b.Y)+Tolerance;
    private static double DistanceToLine(Point2d p,Point2d a,Point2d b)=>Math.Abs(Cross(Subtract(b,a),Subtract(p,a)))/Distance(a,b);
    private static Point2d Subtract(Point2d a,Point2d b)=>new(a.X-b.X,a.Y-b.Y);
    private static double Cross(Point2d a,Point2d b)=>a.X*b.Y-a.Y*b.X;
    private static double Length(Point2d p)=>double.Hypot(p.X,p.Y);
    private static double Distance(Point2d a,Point2d b)=>Length(Subtract(a,b));
}
