using System.Collections.Immutable;
using Cadoryx.Db.Features;
using Cadoryx.Db.Assemblies;

namespace Cadoryx.Db.Drawings;

/// <summary>Dimensions measured along a page axis: horizontal and vertical ones with extension and dimension lines, and ordinates from a common zero.</summary>
public static class DrawingLinearDimensions
{
    public static bool IsDirectional(DrawingMeasureKind kind)=>kind is >=DrawingMeasureKind.Horizontal and <=DrawingMeasureKind.OrdinateY;
    public static bool IsOrdinate(DrawingMeasureKind kind)=>kind is DrawingMeasureKind.OrdinateX or DrawingMeasureKind.OrdinateY;
    public static bool IsAlongX(DrawingMeasureKind kind)=>kind is DrawingMeasureKind.Horizontal or DrawingMeasureKind.OrdinateX;

    /// <summary>The model direction that runs along the measured page axis of a view.</summary>
    public static Vector3d Axis(TechnicalDrawingView projection,bool alongX)
    {
        var zero=DrawingPageLayout.ProjectDatum(projection,Vector3d.Zero);
        double Component(Vector3d v){var p=DrawingPageLayout.ProjectDatum(projection,v);return alongX?p.X-zero.X:p.Y-zero.Y;}
        return new(Component(new(1,0,0)),Component(new(0,1,0)),Component(new(0,0,1)));
    }

    /// <summary>
    /// The coordinate of a picked face or edge along a direction. A plane must be square to it and a cylinder must run across it; circles and
    /// spheres have their centre. Anything else has no single position there.
    /// </summary>
    public static double Coordinate(AssemblyDatumReference datum,RigidTransform3d world,Vector3d direction)
    {
        var axis=world.Rotation.Rotate(datum.LocalAxis);double along=axis.Dot(direction);
        bool single=datum.Geometry switch
        {
            AssemblyDatumGeometry.PlaneFace=>Math.Abs(Math.Abs(along)-axis.Length)<1e-9,
            AssemblyDatumGeometry.CylinderFace=>Math.Abs(along)<1e-9,
            AssemblyDatumGeometry.CircleEdge or AssemblyDatumGeometry.SphereFace=>true,
            _=>false
        };
        if(!single)throw CadMessage.Failure("Db.PickedFaceNoSinglePosition","The picked face has no single position in this direction: pick a plane square to it, a cylinder across it, or a circle.");
        return world.Apply(datum.LocalPoint).Dot(direction);
    }

    /// <summary>
    /// 2026-12-14: the model direction a length between two picked faces is measured along, as TechnicalDrawingCommands measures it: square
    /// to parallel planes, square to a plane from an axis running along it or from a sphere's centre, square to two parallel axes. Null when the
    /// length runs point to point (along the line joining its two points), or when the two axes are one.
    /// </summary>
    public static Vector3d? LengthDirection(AssemblyDatumGeometry first,Vector3d firstPoint,Vector3d firstAxis,
        AssemblyDatumGeometry second,Vector3d secondPoint,Vector3d secondAxis)
    {
        var between=secondPoint-firstPoint;
        bool planeA=first==AssemblyDatumGeometry.PlaneFace,planeB=second==AssemblyDatumGeometry.PlaneFace;
        bool axisA=first==AssemblyDatumGeometry.CylinderFace,axisB=second==AssemblyDatumGeometry.CylinderFace;
        double turn=Math.Abs(firstAxis.Dot(secondAxis));
        if(planeA&&planeB&&turn>1-1e-9||planeA&&axisB&&turn<1e-9||planeA&&second==AssemblyDatumGeometry.SphereFace)return firstAxis;
        if(axisA&&planeB&&turn<1e-9||planeB&&first==AssemblyDatumGeometry.SphereFace)return secondAxis;
        if(axisA&&axisB&&turn>1-1e-9)
        {
            var across=between-firstAxis*between.Dot(firstAxis);double length=across.Length;
            return length>1e-9?across*(1/length):null;
        }
        return null;
    }

    internal static void Add(TechnicalDrawingSheet sheet,TechnicalDrawingDimension dimension,TechnicalDrawingView view,DrawingViewMap map,string text,bool zero,
        ImmutableArray<DrawingPageLine>.Builder lines,ImmutableArray<DrawingPageLabel>.Builder labels)
    {
        var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.Single(v=>v.Id==view.ParentView):view;
        Point2d? Anchor(AssemblyDatumReference datum)=>view.Sources.FirstOrDefault(s=>s.Path.Equals(datum.Path)&&s.Body==datum.BodyId) is {} source?
            map.ToPage(DrawingPageLayout.ProjectDatum(projection,DrawingSectionPaths.Shown(projection,datum,source.WorldTransform).Apply(datum.LocalPoint))):null;
        var at=dimension.TextPositionMm;bool alongX=IsAlongX(dimension.Kind);
        void Line(double x1,double y1,double x2,double y2,double width=.13)=>lines.Add(new(new(x1,y1),new(x2,y2),false,width));
        // Page points as (along the measured axis, across it).
        Point2d Page(double along,double across)=>alongX?new(along,across):new(across,along);
        void Segment(double a1,double c1,double a2,double c2){var p=Page(a1,c1);var q=Page(a2,c2);Line(p.X,p.Y,q.X,q.Y);}
        double Along(Point2d p)=>alongX?p.X:p.Y;double Across(Point2d p)=>alongX?p.Y:p.X;
        double level=Across(at);
        void Witness(Point2d anchor)
        {
            double side=Math.Sign(level-Across(anchor));
            if(side!=0)Segment(Along(anchor),Across(anchor)+side,Along(anchor),level+1.5*side);
        }
        if(Anchor(dimension.First) is {} a&&dimension.Second is {} other&&Anchor(other) is {} b)
        {
            if(IsOrdinate(dimension.Kind))
            {
                // A short jog lets labels of close features stand apart.
                void Ordinate(Point2d anchor,double stand,string value)
                {
                    double side=Math.Sign(level-Across(anchor));double knee=level-3*side;
                    if(side!=0){Segment(Along(anchor),Across(anchor)+side,Along(anchor),knee);Segment(Along(anchor),knee,stand,level);}
                    var p=Page(stand,level);labels.Add(new(alongX?new(p.X-value.Length*.9,p.Y+(side>0?3.5:-1)):new(p.X+(side>0?1:-value.Length*1.8-1),p.Y+1),value,3,dimension.Argb));
                }
                Ordinate(b,Along(at),text);
                if(zero)Ordinate(a,Along(a),"0");
                return;
            }
            Witness(a);Witness(b);
            double low=Math.Min(Along(a),Along(b)),high=Math.Max(Along(a),Along(b)),label=Along(at);
            // Arrows point outwards between the extension lines, or inwards from outside when there is no room.
            bool inside=high-low>=8;double arrow=inside?2.5:-2.5;
            Segment(Math.Min(low,Math.Min(label,inside?low:low-5)),level,Math.Max(high,Math.Max(label,inside?high:high+5)),level);
            foreach(var (tip,sign) in new[]{(low,1d),(high,-1d)})
            {Segment(tip,level,tip+sign*arrow,level-.6);Segment(tip,level,tip+sign*arrow,level+.6);}
            labels.Add(new(alongX?new(label,level-1):new(level+1,label),text,3,dimension.Argb));
            return;
        }
        labels.Add(new(at,text,3,dimension.Argb));
    }
}
