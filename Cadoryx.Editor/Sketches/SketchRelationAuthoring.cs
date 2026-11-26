using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;

namespace Cadoryx.Editor.Sketches;

/// <summary>Builds a geometric relation from picked entities in any order.</summary>
public static class SketchRelationAuthoring
{
    public static ImmutableArray<string> Kinds {get;}=
        ["PointOnCurve","PointLineDistance","Concentric","Collinear","CurveSymmetry","EqualArcLength","EllipseMajorAxis","EllipseMinorAxis","EndpointCurvatureRate"];
    /// <summary>How many entities a kind takes.</summary>
    public static int Targets(string kind)=>kind switch{"EllipseMajorAxis" or "EllipseMinorAxis"=>1,"CurveSymmetry"=>3,_=>2};
    public static bool HasValue(string kind)=>kind is "PointLineDistance" or "EllipseMajorAxis" or "EllipseMinorAxis";

    /// <param name="value">The dimension; the current one when null.</param>
    public static SketchConstraint Create(CadSketch sketch,string kind,IReadOnlyList<SketchEntityId> picks,double? value=null,SketchConstraintId? id=null)
    {
        if(picks.Count!=Targets(kind)||picks.Distinct().Count()!=picks.Count)throw CadMessage.Failure("Commands.RelationNeedsDifferentEntities",$"This relation needs {Targets(kind)} different entities.",Targets(kind));
        var key=id??SketchConstraintId.New();
        Point2d P(SketchEntityId p)=>sketch.Points.Single(x=>x.Id==p).Position;
        bool IsPoint(SketchEntityId p)=>sketch.Points.Any(x=>x.Id==p);
        (SketchEntityId Point,SketchEntityId Other) PointAnd()
        {
            var points=picks.Where(IsPoint).ToArray();
            return points.Length==1?(points[0],picks.Single(p=>p!=points[0])):throw CadMessage.Failure("Commands.SelectPointAndCurve","Select one point and one curve.");
        }
        SketchConstraint result;
        switch(kind)
        {
            case "PointOnCurve":
            {
                var (point,curve)=PointAnd();
                result=new PointOnCurveConstraint(key,point,curve,SketchGeometricRelations.NeedsParameter(sketch,curve)?SketchGeometricRelations.NearestParameter(sketch,curve,P(point)):null);break;
            }
            case "PointLineDistance":
            {
                var (point,line)=PointAnd();
                var l=sketch.Lines.SingleOrDefault(x=>x.Id==line)??throw CadMessage.Failure("Commands.SelectPointAndLine","Select one point and one line.");
                var a=P(l.Start);var b=P(l.End);var p=P(point);
                double measured=Math.Abs((b.X-a.X)*(p.Y-a.Y)-(b.Y-a.Y)*(p.X-a.X))/double.Hypot(b.X-a.X,b.Y-a.Y);
                result=new PointLineDistanceConstraint(key,point,line,value??measured);break;
            }
            case "Concentric":
                // Two circles share their centre points, which every version of the file can read.
                result=SketchGeometricRelations.CentrePoint(sketch,picks[0]) is {} first&&SketchGeometricRelations.CentrePoint(sketch,picks[1]) is {} second&&!(IsPoint(picks[0])&&IsPoint(picks[1]))?
                    new CoincidentConstraint(key,first,second):new ConcentricConstraint(key,picks[0],picks[1]);break;
            case "Collinear":result=new CollinearConstraint(key,picks[0],picks[1]);break;
            case "EqualArcLength":result=new EqualArcLengthConstraint(key,picks[0],picks[1]);break;
            case "CurveSymmetry":
            {
                // The axis is the last line picked: the two curves come first, as with the mirror tool.
                var axis=picks.LastOrDefault(p=>sketch.Lines.Any(l=>l.Id==p));
                var curves=picks.Where(p=>p!=axis).ToArray();
                if(curves.Length!=2)throw CadMessage.Failure("Commands.SelectTwoCurvesSame","Select two curves of the same kind, then the axis line.");
                result=SketchGeometricRelations.Symmetry(sketch,key,curves[0],curves[1],axis);break;
            }
            case "EllipseMajorAxis" or "EllipseMinorAxis":
            {
                var ellipse=sketch.Ellipses.SingleOrDefault(e=>e.Id==picks[0])??throw CadMessage.Failure("Commands.SelectExactEllipse","Select an exact ellipse.");
                var principal=ellipse.Geometry.Principal();var axis=kind=="EllipseMajorAxis"?EllipseAxis.Major:EllipseAxis.Minor;
                result=new EllipseAxisConstraint(key,picks[0],axis,value??(axis==EllipseAxis.Major?principal.MajorRadius:principal.MinorRadius));break;
            }
            case "EndpointCurvatureRate":
                result=new EndpointCurvatureRateConstraint(key,picks[0],picks[1],SketchEndpointCurvature.CommonEndpoint(sketch,picks[0],picks[1]));break;
            default:throw new CadValidationException("Unknown relation kind.");
        }
        return result;
    }

    /// <summary>Where the value of a dimension is drawn, or null when it has none.</summary>
    public static Point2d? DimensionAnchor(CadSketch sketch,SketchConstraint constraint,Func<SketchEntityId,Point2d> point)
    {
        Point2d Middle(Point2d a,Point2d b)=>new((a.X+b.X)/2,(a.Y+b.Y)/2);
        Point2d LineMiddle(SketchEntityId id){var l=sketch.Lines.Single(x=>x.Id==id);return Middle(point(l.Start),point(l.End));}
        switch(constraint)
        {
            case RadiusConstraint r:
                if(sketch.Circles.FirstOrDefault(c=>c.Id==r.Circle) is {} circle){var center=point(circle.Center);return new(center.X+circle.Radius,center.Y);}
                var arc=sketch.Arcs.Single(a=>a.Id==r.Circle);return SketchArcGeometry.Through(point(arc.Start),point(arc.Middle),point(arc.End)).At(.5);
            case LengthConstraint l:return LineMiddle(l.Line);
            case AngleConstraint a:
            {
                // At the shared end when there is one, between the lines otherwise.
                var first=sketch.Lines.Single(x=>x.Id==a.A);var second=sketch.Lines.Single(x=>x.Id==a.B);
                var shared=new[]{first.Start,first.End}.Intersect(new[]{second.Start,second.End}).ToArray();
                return shared.Length==1?point(shared[0]):Middle(LineMiddle(a.A),LineMiddle(a.B));
            }
            case PointLineDistanceConstraint d:
            {
                var line=sketch.Lines.Single(x=>x.Id==d.Line);var a=point(line.Start);var b=point(line.End);var p=point(d.Point);
                double ux=b.X-a.X,uy=b.Y-a.Y,square=ux*ux+uy*uy;
                if(square==0)return p;
                double t=((p.X-a.X)*ux+(p.Y-a.Y)*uy)/square;return Middle(p,new(a.X+ux*t,a.Y+uy*t));
            }
            case EllipseAxisConstraint e:
            {
                var g=sketch.Ellipses.Single(x=>x.Id==e.Ellipse).Geometry;var principal=g.Principal();
                double angle=principal.AxisAngle+(e.Axis==EllipseAxis.Major?0:Math.PI/2),radius=e.Axis==EllipseAxis.Major?principal.MajorRadius:principal.MinorRadius;
                return new(g.Center.X+radius*Math.Cos(angle),g.Center.Y+radius*Math.Sin(angle));
            }
            case DistanceConstraint d:return Middle(point(d.A),point(d.B));
            case OffsetXConstraint d:return Middle(point(d.A),point(d.B));
            case OffsetYConstraint d:return Middle(point(d.A),point(d.B));
            default:return null;
        }
    }
}
