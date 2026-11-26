using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Scalar=Cadoryx.Sketching.SketchContactDifferentials.Scalar;
using Vector=Cadoryx.Sketching.SketchContactDifferentials.Vector;

namespace Cadoryx.Sketching;

/// <summary>Rows of the relations in <see cref="SketchGeometricRelations"/>, with their derivatives by the chain rule.</summary>
internal sealed partial class SketchEquationSystem
{
    /// <summary>Number of equations of a relation in this sketch.</summary>
    internal static int Count(CadSketch sketch,SketchConstraint constraint)=>constraint switch
    {
        FiniteParametricContactConstraint f=>f.Continuity==FiniteContactContinuity.Curvature?4:3,
        FixPointConstraint or CoincidentConstraint or MidpointConstraint or SymmetryConstraint or EndpointCurvatureConstraint or SketchExpressionEndpointEquation or ConcentricConstraint=>2,
        PointOnCurveConstraint c=>c.Parameter is null?1:2,
        CollinearConstraint c=>CollinearEnds(sketch,c).Length,
        CurveSymmetryConstraint c=>SketchGeometricRelations.SymmetricPairs(sketch,c).Sum(p=>p.A!=p.B?2:OnAxis(sketch,c,p.A)?0:1)+
            (sketch.Circles.Any(x=>x.Id==c.A)||sketch.Arcs.Any(x=>x.Id==c.A)?1:0),
        EllipseAxisConstraint=>0,
        EndpointCurvatureRateConstraint=>3,
        _=>1
    };
    private static SketchEntityId[] CollinearEnds(CadSketch sketch,CollinearConstraint c)
    {
        var a=sketch.Lines.Single(l=>l.Id==c.A);var b=sketch.Lines.Single(l=>l.Id==c.B);
        return new[]{b.Start,b.End}.Where(p=>p!=a.Start&&p!=a.End).ToArray();
    }
    private static bool OnAxis(CadSketch sketch,CurveSymmetryConstraint c,SketchEntityId point)
    {
        var axis=sketch.Lines.Single(l=>l.Id==c.Axis);return point==axis.Start||point==axis.End;
    }

    private Scalar Constant(double[] x,double value)=>Scalar.Constant(value,x.Length);
    private Vector Variables(double[] x,SketchEntityId id)
    {
        int i=pointIndices[id];return new(Scalar.Variable(x[i],i,x.Length),Scalar.Variable(x[i+1],i+1,x.Length));
    }
    private static Scalar Norm(Vector v)=>Scalar.Sqrt(v.X*v.X+v.Y*v.Y);
    private static Scalar Cross(Vector a,Vector b)=>a.X*b.Y-a.Y*b.X;
    private static Scalar Dot(Vector a,Vector b)=>a.X*b.X+a.Y*b.Y;
    /// <summary>Signed distance of a point from the endless line through a line, positive on its left.</summary>
    private Scalar LineDistance(double[] x,SketchEntityId line,Vector point)
    {
        var l=lines[line];var start=Variables(x,l.Start);var u=Variables(x,l.End)-start;return Cross(u,point-start)/Norm(u);
    }
    private (Vector Center,Scalar Radius) Circular(double[] x,SketchEntityId id)
    {
        if(radiusIndices.TryGetValue(id,out int index))return(Variables(x,sketch.Circles.Single(c=>c.Id==id).Center),Scalar.Variable(x[index],index,x.Length));
        var arc=arcs[id];var start=Variables(x,arc.Start);var u=Variables(x,arc.Middle)-start;var v=Variables(x,arc.End)-start;
        var us=Dot(u,u);var vs=Dot(v,v);var denominator=Cross(u,v)*2;
        var delta=new Vector((us*v.Y-vs*u.Y)/denominator,(vs*u.X-us*v.X)/denominator);
        return(start+delta,Norm(delta));
    }
    private Scalar CurveLength(double[] x,SketchEntityId id)
    {
        if(lines.TryGetValue(id,out var line))return Norm(Variables(x,line.End)-Variables(x,line.Start));
        var arc=arcs[id];var (center,radius)=Circular(x,id);var from=Variables(x,arc.Start)-center;var to=Variables(x,arc.End)-center;
        // The middle point fixes the direction, which Admissible keeps.
        double sign=arcSigns[id];var sweep=(Scalar.Atan2(to.Y,to.X)-Scalar.Atan2(from.Y,from.X))*sign;
        if(sweep.Value<=0)sweep+=Math.Tau;
        return radius*sweep;
    }
    private Scalar[] RelationResiduals(double[] x,SketchConstraint constraint)
    {
        double tolerance=options.LinearToleranceMm/scale;
        switch(constraint)
        {
            case EllipseAxisConstraint:return [];
            case PointOnCurveConstraint c:
            {
                var p=Variables(x,c.Point);
                if(lines.ContainsKey(c.Curve))return [LineDistance(x,c.Curve,p)/tolerance];
                if(radiusIndices.ContainsKey(c.Curve)||arcs.ContainsKey(c.Curve))
                {
                    var (center,radius)=Circular(x,c.Curve);return [(Norm(p-center)-radius)/tolerance];
                }
                if(sketch.Ellipses.SingleOrDefault(e=>e.Id==c.Curve) is {} ellipse)
                {
                    // In the ellipse's own frame it is the unit circle. The factor bounds the distance left to it from above.
                    var g=ellipse.Geometry;double det=(g.Cosine.X*g.Sine.Y-g.Cosine.Y*g.Sine.X)/scale,size=Math.Sqrt(g.Cosine.X*g.Cosine.X+g.Cosine.Y*g.Cosine.Y+g.Sine.X*g.Sine.X+g.Sine.Y*g.Sine.Y)/scale;
                    var dx=p.X-(g.Center.X-origin.X)/scale;var dy=p.Y-(g.Center.Y-origin.Y)/scale;
                    var u=(dx*g.Sine.Y-dy*g.Sine.X)/det;var v=(dy*g.Cosine.X-dx*g.Cosine.Y)/det;
                    return [(Norm(new(u,v))-1)*(size/tolerance)];
                }
                var entry=contactParameters[(c.Id,true)];
                if(!entry.Bounds.TryEvaluate(x[entry.Index],entry.Index,x.Length,out var parameter))throw CadMessage.Failure("Commands.PointLeftInsideCurve","The point left the inside of the curve.");
                var at=SketchContactDifferentials.EvaluateParameterWithChart(EvaluationSketch(x),c.Curve,parameter,x,pointIndices,radiusIndices,origin,scale,FiniteContactContinuity.Tangent,regionChart).Position;
                return [(p.X-at.X)/tolerance,(p.Y-at.Y)/tolerance];
            }
            case PointLineDistanceConstraint c:
                return [(LineDistance(x,c.Line,Variables(x,c.Point))*tangentSigns[c.Id]-c.Distance/scale)/tolerance];
            case ConcentricConstraint c:
            {
                Vector Center(SketchEntityId id)=>SketchGeometricRelations.CentrePoint(sketch,id) is {} point?Variables(x,point):Circular(x,id).Center;
                var d=Center(c.A)-Center(c.B);return [d.X/tolerance,d.Y/tolerance];
            }
            case CollinearConstraint c:
                return CollinearEnds(sketch,c).Select(p=>LineDistance(x,c.A,Variables(x,p))/tolerance).ToArray();
            case EqualArcLengthConstraint c:
                return [(CurveLength(x,c.A)-CurveLength(x,c.B))/tolerance];
            case CurveSymmetryConstraint c:
            {
                var axis=lines[c.Axis];var start=Variables(x,axis.Start);var u=Variables(x,axis.End)-start;u=u/Norm(u);
                var rows=new List<Scalar>();
                foreach(var (a,b) in SketchGeometricRelations.SymmetricPairs(sketch,c))
                {
                    var p=Variables(x,a);
                    if(a==b){if(!OnAxis(sketch,c,a))rows.Add(Cross(u,p-start)/tolerance);continue;}
                    var q=Variables(x,b);
                    rows.Add((Cross(u,p-start)+Cross(u,q-start))*(.5/tolerance));rows.Add(Dot(u,q-p)/tolerance);
                }
                if(radiusIndices.ContainsKey(c.A))rows.Add((Circular(x,c.A).Radius-Circular(x,c.B).Radius)/tolerance);
                else if(arcs.TryGetValue(c.A,out var first))
                {
                    // Ends that mirror each other leave the bulge: the height of the centre over the chord, whose sign flips in the mirror.
                    var second=arcs[c.B];
                    Scalar Height(SketchEntityId id,SketchEntityId from,SketchEntityId to)
                    {
                        var o=Variables(x,from);var chord=Variables(x,to)-o;return Cross(chord,Circular(x,id).Center-o)/Norm(chord);
                    }
                    rows.Add((Height(c.A,first.Start,first.End)+(c.Reversed?Height(c.B,second.End,second.Start):Height(c.B,second.Start,second.End)))/tolerance);
                }
                return rows.ToArray();
            }
            case EndpointCurvatureRateConstraint c:
            {
                var a=InwardJet(x,c.A,c.Joint);var b=InwardJet(x,c.B,c.Joint);
                return [Cross(a.Unit,b.Unit)/options.AngularTolerance,(a.Curvature+b.Curvature)/(options.CurvatureTolerancePerMm*scale),
                    (a.Rate-b.Rate)/(options.CurvatureRateTolerancePerMm2*scale*scale)];
            }
            default:throw new NotSupportedException("Unknown constraint equation.");
        }
    }
    /// <summary>Tangent, signed curvature and its change along the curve, going inward from the joint (solver lengths).</summary>
    private (Vector Unit,Scalar Curvature,Scalar Rate) InwardJet(double[] x,SketchEntityId curve,SketchEntityId joint)
    {
        var zero=Constant(x,0);
        if(arcs.ContainsKey(curve)||lines.ContainsKey(curve))
        {
            var old=EndpointTangent(x,curve,joint);var gx=new double[x.Length];var gy=new double[x.Length];
            foreach(var d in old.Gradients){int i=pointIndices[d.Id];gx[i]+=d.Dx.X;gx[i+1]+=d.Dy.X;gy[i]+=d.Dx.Y;gy[i+1]+=d.Dy.Y;}
            var unit=new Vector(new(old.Unit.X,gx),new(old.Unit.Y,gy));
            if(lines.ContainsKey(curve))return(unit,zero,zero);
            var value=EndpointCurvature(x,curve,joint);var g=new double[x.Length];
            foreach(var d in value.Gradients){int i=pointIndices[d.Id];g[i]+=d.Gradient.X;g[i+1]+=d.Gradient.Y;}
            return(unit,new(value.Value,g),zero);
        }
        var origin=Variables(x,joint);var first=new Vector(zero,zero);var second=first;var third=first;
        foreach(var w in rateWeights[(curve,joint)])
        {
            if(w.Point==joint)continue;
            var delta=Variables(x,w.Point)-origin;first+=delta*w.First;second+=delta*w.Second;third+=delta*w.Third;
        }
        var speed=Norm(first);var cube=speed*speed*speed;var bend=Cross(first,second);
        var rate=(Cross(first,third)/cube-bend*Dot(first,second)*3/(cube*speed*speed))/speed;
        return(first/speed,bend/cube,rate);
    }
}
