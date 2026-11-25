using Cadoryx.NativeOcct.BoundaryProjection;
using OCCT;

// The directional projection of one original spline edge onto a plane, with the stock ProjLib projector. It keeps the degree, knots, multiplicities,
// weights and finite parameter range bit for bit, and measures every pole against the affine projection. One edge says nothing about a whole boundary.
// It replaces the example of the retired SDK that this consumer linked from the deleted artifacts directory.
internal sealed record SingleSplineEdgeProjection(TopoDS_Shape ProjectedEdge,(double FirstParameter,double LastParameter) OriginalRange,
    double MeasuredMaximumPoleProjectionError,bool OriginalParametersRetained,bool EntireBoundaryOccurrenceSetProven)
{
    internal static SingleSplineEdgeProjection Project(TopoDS_Shape sourceEdge,Axis3 plane,Direction3d direction)
    {
        ArgumentNullException.ThrowIfNull(sourceEdge);
        if(sourceEdge.ShapeType()!=TopAbs_ShapeEnum.TopAbs_EDGE)throw new ArgumentException("One edge is required.",nameof(sourceEdge));
        using var edge=TopoDSFunctions.Edge(sourceEdge);using var location=new TopLoc_Location();double first=0,last=0;
        using var curve=BRep_Tool.Curve(edge,location,ref first,ref last);
        if(curve.IsNull()||!(first<last))throw new ArgumentException("The edge has no finite 3D curve.",nameof(sourceEdge));
        using var normal=new gp_Dir(plane.Normal.X,plane.Normal.Y,plane.Normal.Z);using var x=new gp_Dir(plane.XDirection.X,plane.XDirection.Y,plane.XDirection.Z);
        using var origin=new gp_Pnt(plane.Origin.X,plane.Origin.Y,plane.Origin.Z);using var frame=new gp_Ax3(origin,normal,x);
        using var along=new gp_Dir(direction.X,direction.Y,direction.Z);double dot=normal.Dot(along);
        if(Math.Abs(dot)<1e-6)throw new ArgumentException("The direction is parallel to the plane.",nameof(direction));
        using var copied=curve.Copy();using var world=Handle_Geom_Curve.DownCast(copied);using(var placement=location.Transformation())world.Transform(placement);
        using var view=Handle_GeomAdaptor_Curve.Create(world,first,last);var type=view.GetType();
        if(type is not (GeomAbs_CurveType.GeomAbs_BezierCurve or GeomAbs_CurveType.GeomAbs_BSplineCurve))throw new ArgumentException("Only a Bezier or B-spline edge is projected.",nameof(sourceEdge));
        using var projector=Handle_ProjLib_ProjectOnPlane.Create(frame,along);
        projector.Load(view.AsAdaptor3d_Curve(),Precision.Approximation(),true);
        bool retained=projector.GetType()==type&&Same(projector.FirstParameter(),first)&&Same(projector.LastParameter(),last);
        double error;Handle_Geom_Curve projected;
        if(type==GeomAbs_CurveType.GeomAbs_BSplineCurve)
        {
            using var before=view.BSpline();var after=projector.BSpline();projected=after.AsGeom_Curve();
            retained&=before.Degree()==after.Degree()&&before.NbPoles()==after.NbPoles()&&before.NbKnots()==after.NbKnots()&&before.IsPeriodic()==after.IsPeriodic();
            for(int i=1;retained&&i<=before.NbKnots();i++)retained=Same(before.Knot(i),after.Knot(i))&&before.Multiplicity(i)==after.Multiplicity(i);
            for(int i=1;retained&&i<=before.NbPoles();i++)retained=Same(before.Weight(i),after.Weight(i));
            error=retained?MaximumError(before.NbPoles(),before.Pole,after.Pole,origin,normal,along,dot):double.NaN;
        }
        else
        {
            using var before=view.Bezier();var after=projector.Bezier();projected=after.AsGeom_Curve();
            retained&=before.Degree()==after.Degree()&&before.NbPoles()==after.NbPoles();
            for(int i=1;retained&&i<=before.NbPoles();i++)retained=Same(before.Weight(i),after.Weight(i));
            error=retained?MaximumError(before.NbPoles(),before.Pole,after.Pole,origin,normal,along,dot):double.NaN;
        }
        using(projected)
        {
            using var independent=projected.Copy();using var owned=Handle_Geom_Curve.DownCast(independent);
            using var maker=new BRepBuilderAPI_MakeEdge(owned,first,last);
            if(!maker.IsDone())throw new InvalidOperationException("The projected curve makes no edge.");
            return new(maker.Edge(),(first,last),error,retained,false);
        }
    }

    private static double MaximumError(int count,Func<int,gp_Pnt> source,Func<int,gp_Pnt> result,gp_Pnt origin,gp_Dir normal,gp_Dir along,double dot)
    {
        double maximum=0;
        for(int i=1;i<=count;i++)
        {
            using var a=source(i);using var b=result(i);
            double t=((origin.X()-a.X())*normal.X()+(origin.Y()-a.Y())*normal.Y()+(origin.Z()-a.Z())*normal.Z())/dot;
            double dx=a.X()+t*along.X()-b.X(),dy=a.Y()+t*along.Y()-b.Y(),dz=a.Z()+t*along.Z()-b.Z();
            maximum=Math.Max(maximum,Math.Sqrt(dx*dx+dy*dy+dz*dz));
        }
        return maximum;
    }
    private static bool Same(double a,double b)=>BitConverter.DoubleToInt64Bits(a)==BitConverter.DoubleToInt64Bits(b);
}
