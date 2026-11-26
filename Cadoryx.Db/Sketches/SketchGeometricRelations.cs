using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Sketches;

/// <summary>
/// A point on a curve. A line counts as the endless line through it and a circle, arc or ellipse as the whole one, as in other sketchers;
/// on a Bezier, spline, freeform or expression curve the point stays strictly inside the curve at <paramref name="Parameter"/>,
/// which the solver moves (null on the others).
/// </summary>
public sealed record PointOnCurveConstraint(SketchConstraintId Id,SketchEntityId Point,SketchEntityId Curve,double? Parameter=null,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>Distance from a point to the endless line through a line; the point keeps the side it is on.</summary>
public sealed record PointLineDistanceConstraint(SketchConstraintId Id,SketchEntityId Point,SketchEntityId Line,double Distance,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>The centres of two circles or arcs coincide, or a point is the centre of one.</summary>
public sealed record ConcentricConstraint(SketchConstraintId Id,SketchEntityId A,SketchEntityId B,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>Both ends of line B lie on the endless line through A.</summary>
public sealed record CollinearConstraint(SketchConstraintId Id,SketchEntityId A,SketchEntityId B,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>
/// Two lines, circles, arcs, Beziers or splines mirror each other across an axis. Reversed pairs the start of A with the end of B
/// (always false for circles; for arcs it follows from their directions).
/// </summary>
public sealed record CurveSymmetryConstraint(SketchConstraintId Id,SketchEntityId A,SketchEntityId B,SketchEntityId Axis,bool Reversed,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>Two arcs, or an arc and a line, are equally long along the curve.</summary>
public sealed record EqualArcLengthConstraint(SketchConstraintId Id,SketchEntityId A,SketchEntityId B,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
public enum EllipseAxis { Major=1,Minor=2 }
/// <summary>
/// The semi-axis of an exact ellipse. An ellipse is a numeric curve, not solver variables, so the dimension sets its geometry directly
/// (<see cref="SketchGeometricRelations.ApplyEllipseAxes"/>) and adds no equation.
/// </summary>
public sealed record EllipseAxisConstraint(SketchConstraintId Id,SketchEntityId Ellipse,EllipseAxis Axis,double Radius,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);
/// <summary>G3: tangent, curvature and the rate of change of curvature along the curve agree at a shared end.</summary>
public sealed record EndpointCurvatureRateConstraint(SketchConstraintId Id,SketchEntityId A,SketchEntityId B,SketchEntityId Joint,bool IsEnabled=true) : SketchConstraint(Id,IsEnabled);

/// <summary>Checks and the direct parts of the relations in this file.</summary>
public static class SketchGeometricRelations
{
    public static bool Is(SketchConstraint c)=>c is PointOnCurveConstraint or PointLineDistanceConstraint or ConcentricConstraint or CollinearConstraint or
        CurveSymmetryConstraint or EqualArcLengthConstraint or EllipseAxisConstraint or EndpointCurvatureRateConstraint;

    /// <summary>Curves whose points are found by a parameter: the relation has one more unknown on them.</summary>
    public static bool NeedsParameter(CadSketch sketch,SketchEntityId curve)=>sketch.Beziers.Any(c=>c.Id==curve)||sketch.Splines.Any(c=>c.Id==curve)||
        sketch.Freeforms.Any(c=>c.Id==curve)||sketch.ExpressionCurves.Any(c=>c.Id==curve);

    public static void Validate(CadSketch sketch,SketchConstraint constraint)
    {
        bool IsPoint(SketchEntityId id)=>sketch.Points.Any(p=>p.Id==id);
        SketchLine Line(SketchEntityId id)=>sketch.Lines.SingleOrDefault(l=>l.Id==id)??throw CadMessage.Failure("Db.RelationRequiresLine","The relation requires a line.");
        bool Circle(SketchEntityId id)=>sketch.Circles.Any(c=>c.Id==id);
        bool Arc(SketchEntityId id)=>sketch.Arcs.Any(c=>c.Id==id);
        switch(constraint)
        {
            case PointOnCurveConstraint c:
                if(!IsPoint(c.Point))throw CadMessage.Failure("Db.SelectPointCurve","Select a point and a curve.");
                if(OwnPoints(sketch,c.Curve).Contains(c.Point))throw CadMessage.Failure("Db.PointAlreadyDefinesCurve","The point already defines this curve.");
                if(NeedsParameter(sketch,c.Curve))
                {
                    if(c.Parameter is not {} t||!double.IsFinite(t)||t<=0||t>=1)throw CadMessage.Failure("Db.PointCurveNeedsParameterStrictly","A point on this curve needs a parameter strictly inside it; use coincidence at its ends.");
                }
                else if(c.Parameter is not null)throw CadMessage.Failure("Db.ParametricCurveTakesParameter","Only a parametric curve takes a parameter.");
                else if(!sketch.Lines.Any(l=>l.Id==c.Curve)&&!Circle(c.Curve)&&!Arc(c.Curve)&&!sketch.Ellipses.Any(e=>e.Id==c.Curve))throw CadMessage.Failure("Db.SelectPointCurve","Select a point and a curve.");
                break;
            case PointLineDistanceConstraint c:
                if(!IsPoint(c.Point))throw CadMessage.Failure("Db.SelectPointLine","Select a point and a line.");
                CadGuard.Positive(c.Distance);
                var measured=Line(c.Line);
                if(c.Point==measured.Start||c.Point==measured.End)throw CadMessage.Failure("Db.PointEndLine","The point is an end of this line.");
                break;
            case ConcentricConstraint c:
                foreach(var id in new[]{c.A,c.B})
                    if(!IsPoint(id)&&!Circle(id)&&!Arc(id))throw CadMessage.Failure("Db.ConcentricRequiresCirclesArcsPoint","Concentric requires circles, arcs or a point.");
                var centreA=CentrePoint(sketch,c.A);var centreB=CentrePoint(sketch,c.B);
                if(c.A==c.B||IsPoint(c.A)&&IsPoint(c.B)||centreA is not null&&centreA==centreB)throw CadMessage.Failure("Db.ConcentricRequiresTwoDifferentCentres","Concentric requires two different centres.");
                foreach(var arc in sketch.Arcs.Where(x=>x.Id==c.A||x.Id==c.B))
                    if(new SketchEntityId?[]{arc.Start,arc.Middle,arc.End}.Any(p=>p==centreA||p==centreB))throw CadMessage.Failure("Db.PointArcCannotCentre","A point of the arc cannot be its centre.");
                break;
            case CollinearConstraint c:
                var first=Line(c.A);var second=Line(c.B);
                if(c.A==c.B||new[]{second.Start,second.End}.All(p=>p==first.Start||p==first.End))throw CadMessage.Failure("Db.CollinearRequiresTwoDifferentLines","Collinear requires two different lines.");
                break;
            case EqualArcLengthConstraint c:
                if(c.A==c.B||!Arc(c.A)&&!Arc(c.B)||new[]{c.A,c.B}.Any(id=>!Arc(id)&&!sketch.Lines.Any(l=>l.Id==id)))throw CadMessage.Failure("Db.EqualArcLengthRequiresTwo","Equal arc length requires two arcs, or an arc and a line.");
                break;
            case CurveSymmetryConstraint c:_=SymmetricPairs(sketch,c);break;
            case EllipseAxisConstraint c:
                CadGuard.Positive(c.Radius);
                if(!Enum.IsDefined(c.Axis)||sketch.Ellipses.SingleOrDefault(e=>e.Id==c.Ellipse) is not {} ellipse)throw CadMessage.Failure("Db.SelectExactEllipse","Select an exact ellipse.");
                if(!c.IsEnabled)break;
                if(SketchCurveParameterTargets.SourceDriven(sketch,c.Ellipse))throw CadMessage.Failure("Db.ProjectedEllipseFollowsSourceDetach","A projected ellipse follows its source; detach it before dimensioning it.");
                if(sketch.Constraints.OfType<EllipseAxisConstraint>().Count(o=>o.IsEnabled&&o.Ellipse==c.Ellipse&&o.Axis==c.Axis)>1)throw CadMessage.Failure("Db.AxisEllipseAlreadyDimension","This axis of the ellipse already has a dimension.");
                var principal=ellipse.Geometry.Principal();
                if(Math.Abs((c.Axis==EllipseAxis.Major?principal.MajorRadius:principal.MinorRadius)-c.Radius)>1e-9*Math.Max(1,c.Radius))
                    throw CadMessage.Failure("Db.EllipseDiffersAxisDimension","The ellipse differs from its axis dimension.");
                break;
            case EndpointCurvatureRateConstraint c:
                if(SketchEndpointCurvature.CommonEndpoint(sketch,c.A,c.B)!=c.Joint)throw CadMessage.Failure("Db.G3RequiresExactlySharedEndpoint","G3 requires exactly one shared endpoint.");
                if(!SketchEndpointTangency.IsParametric(sketch,c.A)&&!SketchEndpointTangency.IsParametric(sketch,c.B))throw CadMessage.Failure("Db.G3RequiresBezierSplineLeast","G3 requires a Bezier or spline on at least one side.");
                foreach(var curve in new[]{c.A,c.B})
                {
                    if(sketch.ExpressionCurves.Any(e=>e.Id==curve))throw CadMessage.Failure("Db.G3SupportsLinesArcsQuadratic","G3 supports lines, arcs, quadratic Beziers and clamped cubic splines.");
                    SketchEndpointTangency.ValidateParametricDerivative(sketch,curve,c.Joint);
                    CadGuard.Finite(CurvatureRate(sketch,curve,c.Joint));
                }
                break;
            default:throw CadMessage.Failure("Db.UnsupportedSketchConstraint","Unsupported sketch constraint.");
        }
    }

    /// <summary>The point that is a circle's centre, or the point itself; null for an arc, whose centre is not a point.</summary>
    public static SketchEntityId? CentrePoint(CadSketch sketch,SketchEntityId id)=>sketch.Points.Any(p=>p.Id==id)?id:sketch.Circles.SingleOrDefault(c=>c.Id==id)?.Center;

    private static ImmutableArray<SketchEntityId> OwnPoints(CadSketch sketch,SketchEntityId curve)
    {
        if(sketch.Beziers.SingleOrDefault(b=>b.Id==curve) is {} bezier)return [bezier.Start,bezier.End];
        if(sketch.Splines.SingleOrDefault(s=>s.Id==curve) is {} spline)return [spline.Controls[0],spline.Controls[^1]];
        if(SketchFixedCurveEndpoints.All(sketch).FirstOrDefault(e=>e.Curve==curve).Ends is {} ends)return [ends.Start,ends.End];
        if(sketch.ExpressionCurves.SingleOrDefault(e=>e.Id==curve)?.Endpoints is {} expression)return [expression.Start,expression.End];
        return SketchAssociativeEndpoints.AuthorPoints(sketch,curve);
    }

    /// <summary>The parameter of the point of a parametric curve nearest to <paramref name="at"/>, strictly inside it.</summary>
    public static double NearestParameter(CadSketch sketch,SketchEntityId curve,Point2d at)
    {
        const int samples=256;const double inside=1e-6;
        double Distance(double t)
        {
            var p=Position(sketch,curve,t);return double.Hypot(p.X-at.X,p.Y-at.Y);
        }
        double best=.5,distance=double.PositiveInfinity;
        for(int i=1;i<samples;i++)if(Distance(i/(double)samples) is var d&&d<distance){best=i/(double)samples;distance=d;}
        double low=Math.Max(inside,best-1d/samples),high=Math.Min(1-inside,best+1d/samples);
        for(int i=0;i<60;i++)
        {
            double a=low+(high-low)/3,b=high-(high-low)/3;
            if(Distance(a)<Distance(b))high=b;else low=a;
        }
        return (low+high)/2;
    }
    public static Point2d Position(CadSketch sketch,SketchEntityId curve,double parameter)
    {
        if(sketch.ExpressionCurves.SingleOrDefault(c=>c.Id==curve) is {} expression)return expression.Geometry.At(parameter);
        if(sketch.Freeforms.SingleOrDefault(c=>c.Id==curve) is {} freeform)return freeform.Geometry.At(parameter);
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        if(sketch.Splines.SingleOrDefault(s=>s.Id==curve) is {} spline)
            return CubicSplineKnotVector.Definition(spline.Controls.Select(id=>points[id]).ToImmutableArray(),spline.Knots).Evaluate(parameter).Point;
        var bezier=sketch.Beziers.SingleOrDefault(b=>b.Id==curve)??throw CadMessage.Failure("Db.SelectParametricCurve","Select a parametric curve.");
        double s=1-parameter;var p=points[bezier.Start];var q=points[bezier.Control];var r=points[bezier.End];
        return new(s*s*p.X+2*s*parameter*q.X+parameter*parameter*r.X,s*s*p.Y+2*s*parameter*q.Y+parameter*parameter*r.Y);
    }

    /// <summary>
    /// The pairs of points that mirror each other; a point paired with itself lies on the axis. Circles and arcs add the radius or the
    /// bulge, which are no points.
    /// </summary>
    public static ImmutableArray<(SketchEntityId A,SketchEntityId B)> SymmetricPairs(CadSketch sketch,CurveSymmetryConstraint c)
    {
        var axis=sketch.Lines.SingleOrDefault(l=>l.Id==c.Axis)??throw CadMessage.Failure("Db.MirrorAxisLine","The mirror axis must be a line.");
        if(c.A==c.B||c.A==c.Axis||c.B==c.Axis)throw CadMessage.Failure("Db.SymmetryRequiresTwoDifferentCurves","Symmetry requires two different curves and an axis.");
        ImmutableArray<(SketchEntityId A,SketchEntityId B)> pairs;
        if(sketch.Lines.SingleOrDefault(l=>l.Id==c.A) is {} lineA&&sketch.Lines.SingleOrDefault(l=>l.Id==c.B) is {} lineB)
            pairs=c.Reversed?[(lineA.Start,lineB.End),(lineA.End,lineB.Start)]:[(lineA.Start,lineB.Start),(lineA.End,lineB.End)];
        else if(sketch.Circles.SingleOrDefault(l=>l.Id==c.A) is {} circleA&&sketch.Circles.SingleOrDefault(l=>l.Id==c.B) is {} circleB)
        {
            if(c.Reversed)throw CadMessage.Failure("Db.CirclesNoDirection","Circles have no direction.");
            pairs=[(circleA.Center,circleB.Center)];
        }
        else if(sketch.Arcs.SingleOrDefault(l=>l.Id==c.A) is {} arcA&&sketch.Arcs.SingleOrDefault(l=>l.Id==c.B) is {} arcB)
        {
            if(c.Reversed!=(ArcDirection(sketch,arcA)==ArcDirection(sketch,arcB)))throw CadMessage.Failure("Db.DirectionsArcsNeedOtherPairing","The directions of the arcs need the other pairing of their ends.");
            pairs=c.Reversed?[(arcA.Start,arcB.End),(arcA.End,arcB.Start)]:[(arcA.Start,arcB.Start),(arcA.End,arcB.End)];
        }
        else if(sketch.Beziers.SingleOrDefault(l=>l.Id==c.A) is {} bezierA&&sketch.Beziers.SingleOrDefault(l=>l.Id==c.B) is {} bezierB)
            pairs=c.Reversed?[(bezierA.Start,bezierB.End),(bezierA.Control,bezierB.Control),(bezierA.End,bezierB.Start)]:
                [(bezierA.Start,bezierB.Start),(bezierA.Control,bezierB.Control),(bezierA.End,bezierB.End)];
        else if(sketch.Splines.SingleOrDefault(l=>l.Id==c.A) is {} splineA&&sketch.Splines.SingleOrDefault(l=>l.Id==c.B) is {} splineB)
        {
            var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
            var a=CubicSplineKnotVector.Definition(splineA.Controls.Select(id=>points[id]).ToImmutableArray(),splineA.Knots);
            var b=CubicSplineKnotVector.Definition(splineB.Controls.Select(id=>points[id]).ToImmutableArray(),splineB.Knots);
            double ra=a.Knots[^1]-a.Knots[0],rb=b.Knots[^1]-b.Knots[0];
            var ka=a.ExpandedKnots().Select(k=>(k-a.Knots[0])/ra).ToArray();
            var kb=b.ExpandedKnots().Select(k=>c.Reversed?(b.Knots[^1]-k)/rb:(k-b.Knots[0])/rb).ToArray();if(c.Reversed)Array.Reverse(kb);
            if(ka.Length!=kb.Length||ka.Zip(kb).Any(k=>Math.Abs(k.First-k.Second)>1e-12))throw CadMessage.Failure("Db.SymmetricSplinesNeedSameControl","Symmetric splines need the same control count and knots.");
            pairs=splineA.Controls.Zip(c.Reversed?splineB.Controls.Reverse():splineB.Controls).ToImmutableArray();
        }
        else throw CadMessage.Failure("Db.SymmetryRequiresTwoLinesCircles","Symmetry requires two lines, circles, arcs, Beziers or splines of the same kind.");
        foreach(var (p,q) in pairs)
            if(p!=q&&new[]{p,q}.Any(id=>id==axis.Start||id==axis.End))throw CadMessage.Failure("Db.EndAxisBelongBothCurves","An end on the axis must belong to both curves.");
        if(pairs.All(p=>p.A==p.B))throw CadMessage.Failure("Db.CurvesShareAllTheirPoints","The curves share all their points.");
        if(pairs.SelectMany(p=>p.A==p.B?new[]{p.A}:new[]{p.A,p.B}).GroupBy(id=>id).Any(g=>g.Count()>1))
            throw CadMessage.Failure("Db.CurvesSharePointNotOwn","The curves share a point that is not its own mirror image; pair the other ends.");
        return pairs;
    }
    /// <summary>1 counter-clockwise, -1 clockwise.</summary>
    public static int ArcDirection(CadSketch sketch,SketchArc arc)
    {
        Point2d P(SketchEntityId id)=>sketch.Points.Single(p=>p.Id==id).Position;
        var a=P(arc.Start);var m=P(arc.Middle);var e=P(arc.End);
        return (m.X-a.X)*(e.Y-a.Y)-(m.Y-a.Y)*(e.X-a.X)>=0?1:-1;
    }
    /// <summary>The pairing whose mirror images are nearer, for authoring.</summary>
    public static CurveSymmetryConstraint Symmetry(CadSketch sketch,SketchConstraintId id,SketchEntityId a,SketchEntityId b,SketchEntityId axis)
    {
        var line=sketch.Lines.SingleOrDefault(l=>l.Id==axis)??throw CadMessage.Failure("Db.MirrorAxisLine","The mirror axis must be a line.");
        Point2d P(SketchEntityId p)=>sketch.Points.Single(x=>x.Id==p).Position;
        var o=P(line.Start);var e=P(line.End);double ux=e.X-o.X,uy=e.Y-o.Y,square=ux*ux+uy*uy;
        double Error(CurveSymmetryConstraint c)=>SymmetricPairs(sketch,c).Sum(pair=>
        {
            var p=P(pair.A);var q=P(pair.B);double t=((p.X-o.X)*ux+(p.Y-o.Y)*uy)/square;
            return double.Hypot(2*(o.X+ux*t)-p.X-q.X,2*(o.Y+uy*t)-p.Y-q.Y);
        });
        CurveSymmetryConstraint? best=null;double error=double.PositiveInfinity;CadValidationException? reason=null;
        foreach(bool reversed in new[]{false,true})
        {
            var candidate=new CurveSymmetryConstraint(id,a,b,axis,reversed);
            try{if(Error(candidate) is var value&&value<error){best=candidate;error=value;}}
            catch(CadValidationException failure){reason??=failure;}
        }
        return best??throw reason!;
    }

    /// <summary>Sets every ellipse with axis dimensions to them, keeping its centre, axis directions and parameter range.</summary>
    public static CadSketch ApplyEllipseAxes(CadSketch sketch)
    {
        foreach(var group in sketch.Constraints.OfType<EllipseAxisConstraint>().Where(c=>c.IsEnabled).GroupBy(c=>c.Ellipse))
        {
            if(sketch.Ellipses.SingleOrDefault(e=>e.Id==group.Key) is not {} ellipse||SketchCurveParameterTargets.SourceDriven(sketch,group.Key))continue;
            var g=ellipse.Geometry;var principal=g.Principal();
            double? Value(EllipseAxis axis)=>group.FirstOrDefault(c=>c.Axis==axis)?.Radius;
            double major=Value(EllipseAxis.Major)??principal.MajorRadius,minor=Value(EllipseAxis.Minor)??principal.MinorRadius;
            CadGuard.Positive(major,minor);
            if(Math.Abs(major-principal.MajorRadius)<=1e-12*major&&Math.Abs(minor-principal.MinorRadius)<=1e-12*minor)continue;
            if(principal.MajorRadius-principal.MinorRadius<=1e-9*principal.MajorRadius)throw CadMessage.Failure("Db.EllipseCircleAxesCannotTold","The ellipse is a circle; its axes cannot be told apart.");
            if(major-minor<=1e-9*major)throw CadMessage.Failure("Db.MajorAxisStayLongerMinor","The major axis must stay longer than the minor axis.");
            double cos=Math.Cos(principal.AxisAngle),sin=Math.Sin(principal.AxisAngle),fa=major/principal.MajorRadius,fb=minor/principal.MinorRadius;
            Point2d Scale(Point2d v)
            {
                double a=(v.X*cos+v.Y*sin)*fa,b=(-v.X*sin+v.Y*cos)*fb;return new(a*cos-b*sin,a*sin+b*cos);
            }
            var scaled=g with{Cosine=Scale(g.Cosine),Sine=Scale(g.Sine)};scaled.Validate();
            sketch=SketchFixedCurveEndpoints.Synchronize(sketch with{Ellipses=sketch.Ellipses.Replace(ellipse,ellipse with{Geometry=scaled})},group.Key);
        }
        return sketch;
    }

    /// <summary>Linear weights of the first three derivatives going inward from an end, in the curve's own unit parameter.</summary>
    public static ImmutableArray<(SketchEntityId Point,double First,double Second,double Third)> InwardWeights(CadSketch sketch,SketchEntityId curve,SketchEntityId joint)
    {
        var lower=SketchEndpointCurvature.DerivativeWeights(sketch,curve,joint);
        if(sketch.Splines.SingleOrDefault(s=>s.Id==curve) is not {} spline)return lower.Select(w=>(w.Point,w.First,w.Second,0d)).ToImmutableArray();
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        var definition=CubicSplineKnotVector.Definition(spline.Controls.Select(id=>points[id]).ToImmutableArray(),spline.Knots);
        var full=definition.ExpandedKnots();double range=definition.Knots[^1]-definition.Knots[0];bool start=joint==spline.Controls[0];
        var k=start?full.Select(v=>(v-full[0])/range).ToArray():full.Reverse().Select(v=>(full[^1]-v)/range).ToArray();
        var controls=start?spline.Controls:spline.Controls.Reverse().ToImmutableArray();
        double q0=3/(k[4]-k[1]),q1=3/(k[5]-k[2]),q2=3/(k[6]-k[3]),r0=2/(k[4]-k[2]),r1=2/(k[5]-k[3]),t=1/(k[4]-k[3]);
        // Third derivative of the first span: the differences of the differences of the leg vectors.
        double[] third=[-t*r0*q0,t*(r0*q0+(r0+r1)*q1),-t*((r0+r1)*q1+r1*q2),t*r1*q2];
        CadGuard.Finite(third);
        return Enumerable.Range(0,4).Select(i=>(controls[i],i<3?lower[i].First:0,i<3?lower[i].Second:0,third[i])).ToImmutableArray();
    }
    /// <summary>Change of signed curvature per mm along the curve, going inward from the joint.</summary>
    public static double CurvatureRate(CadSketch sketch,SketchEntityId curve,SketchEntityId joint)
    {
        if(sketch.Lines.Any(l=>l.Id==curve)||sketch.Arcs.Any(a=>a.Id==curve))return 0;
        var points=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);var o=points[joint];
        double fx=0,fy=0,sx=0,sy=0,tx=0,ty=0;
        foreach(var w in InwardWeights(sketch,curve,joint))
        {
            double dx=points[w.Point].X-o.X,dy=points[w.Point].Y-o.Y;
            fx+=w.First*dx;fy+=w.First*dy;sx+=w.Second*dx;sy+=w.Second*dy;tx+=w.Third*dx;ty+=w.Third*dy;
        }
        double speed=double.Hypot(fx,fy);if(speed<=1e-7)throw CadMessage.Failure("Db.DegenerateEndpointDerivative","Degenerate endpoint derivative.");
        double cube=speed*speed*speed;
        return ((fx*ty-fy*tx)/cube-3*(fx*sy-fy*sx)*(fx*sx+fy*sy)/(cube*speed*speed))/speed;
    }
    public static void RequireSolved(CadSketch sketch,double angularTolerance=1e-9,double curvatureTolerancePerMm=1e-7,double curvatureRateTolerancePerMm2=1e-7)
    {
        foreach(var c in sketch.Constraints.OfType<EndpointCurvatureRateConstraint>().Where(c=>c.IsEnabled))
        {
            var a=SketchEndpointCurvature.Evaluate(sketch,c.A,c.Joint);var b=SketchEndpointCurvature.Evaluate(sketch,c.B,c.Joint);
            if(Math.Abs(a.Tangent.X*b.Tangent.Y-a.Tangent.Y*b.Tangent.X)>angularTolerance||a.Tangent.X*b.Tangent.X+a.Tangent.Y*b.Tangent.Y>=0||
               Math.Abs(a.CurvaturePerMm+b.CurvaturePerMm)>curvatureTolerancePerMm||
               Math.Abs(CurvatureRate(sketch,c.A,c.Joint)-CurvatureRate(sketch,c.B,c.Joint))>curvatureRateTolerancePerMm2)
                throw SketchCurveFailure.Create("CurvatureOutputFailure","SKETCH.CURVATURE_RATE_OUTPUT");
        }
    }
}
