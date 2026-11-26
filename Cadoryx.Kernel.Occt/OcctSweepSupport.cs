using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>A sweep whose section keeps its angle to a surface that its path lies on: an analytic one, or a copied freeform surface.</summary>
internal static class OcctSweepSupport
{
    private static IEnumerable<(Vector3d Point,Vector3d Tangent)> Along(Shape spine,int perEdge)
    {
        using var wire=global::OCCT.TopoDSFunctions.Wire(spine);using var explorer=new global::OCCT.BRepTools_WireExplorer(wire);
        for(;explorer.More();explorer.Next())
        {
            using var edge=explorer.Current();using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);bool reversed=edge.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_REVERSED;
            for(int i=0;i<=perEdge;i++)
            {
                double s=(reversed?perEdge-i:i)/(double)perEdge;using var p=new global::OCCT.gp_Pnt();using var d=new global::OCCT.gp_Vec();
                curve.D1(curve.FirstParameter()+(curve.LastParameter()-curve.FirstParameter())*s,p,d);
                var tangent=new Vector3d(d.X(),d.Y(),d.Z()).Normalized();yield return(new(p.X(),p.Y(),p.Z()),reversed?tangent*-1:tangent);
            }
        }
    }
    /// <summary>The copied surface with its closest point, parameters and normal (Su × Sv) for points on it.</summary>
    private sealed class Freeform:IDisposable
    {
        private readonly global::OCCT.Handle_Geom_Surface surface;
        public double U1,U2,V1,V2;
        public Freeform(Shape face)
        {
            using var f=global::OCCT.TopoDSFunctions.Face(face);surface=global::OCCT.BRep_Tool.Surface(f);surface.Bounds(ref U1,ref U2,ref V1,ref V2);
        }
        public static Shape Face(SweepSupport support)
        {
            var s=support.Surface!;int rows=s.UCount,columns=s.VCount;
            var definition=FreeformSurfaceDefinition.BSpline(rows,columns,s.Poles.Select(p=>new ModelPoint(p.X,p.Y,p.Z)),s.UKnots,s.UMultiplicities,s.VKnots,s.VMultiplicities,
                s.UDegree,s.VDegree,weights:s.Weights.IsEmpty?null:s.Weights);
            using var local=FreeformAuthoring.CreateSurfaceFace(definition);using var transform=OcctGeometryBridge.ToNative(support.Frame);return local.Transformed(transform);
        }
        /// <summary>Distance to the surface, the parameters of the closest point, and the unit normal there; the normal is null near a singular point.</summary>
        public (double Distance,double U,double V,Vector3d? Normal) At(Vector3d point)
        {
            using var p=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);using var projection=new global::OCCT.GeomAPI_ProjectPointOnSurf(p,surface,U1,U2,V1,V2,1e-12);
            if(projection.NbPoints()==0)return(double.PositiveInfinity,0,0,null);
            double u=0,v=0;projection.LowerDistanceParameters(ref u,ref v);double distance=projection.LowerDistance();
            using var at=new global::OCCT.gp_Pnt();using var su=new global::OCCT.gp_Vec();using var sv=new global::OCCT.gp_Vec();surface.D1(u,v,at,su,sv);
            var a=new Vector3d(su.X(),su.Y(),su.Z());var b=new Vector3d(sv.X(),sv.Y(),sv.Z());var n=a.Cross(b);
            return(distance,u,v,a.Length>1e-12&&b.Length>1e-12&&n.Length>1e-6*a.Length*b.Length?n.Normalized():null);
        }
        public void Dispose()=>surface.Dispose();
    }
    /// <summary>
    /// The surface of a face over its parameter range, written as one B-spline by the native conversion, which is exact for Bézier, B-spline, revolved,
    /// extruded and analytic surfaces and for an offset that has an exact equivalent; anything else is refused. The copy is measured against the face both ways.
    /// </summary>
    public static (string Kind,SweepSupportSurface Surface) Copy(Shape source)
    {
        using var face=global::OCCT.TopoDSFunctions.Face(source);using var surface=global::OCCT.BRep_Tool.Surface(face);
        if(surface.IsNull())throw CadMessage.Failure("Kernel.FaceHasNoSurface","The face has no surface.");
        double u1=0,u2=0,v1=0,v2=0;global::OCCT.BRepTools.UVBounds(face,ref u1,ref u2,ref v1,ref v2);
        if(!double.IsFinite(u1)||!double.IsFinite(u2)||!double.IsFinite(v1)||!double.IsFinite(v2)||u1>=u2||v1>=v2)throw CadMessage.Failure("Kernel.FaceNoFiniteParameterRange","The face has no finite parameter range.");
        using var type=surface.DynamicType();string kind=type.Name().Replace("Geom_","",StringComparison.Ordinal);
        using(var offset=global::OCCT.Handle_Geom_OffsetSurface.DownCast(surface))if(!offset.IsNull())
        {using var equivalent=offset.Surface();if(equivalent.IsNull())throw CadMessage.Failure("Kernel.OffsetSurfaceNoExactBSpline","An offset surface without an exact equivalent has no exact B-spline form.");}
        using var trimmed=global::OCCT.Handle_Geom_RectangularTrimmedSurface.Create(surface,u1,u2,v1,v2);using var general=trimmed.AsGeom_Surface();
        using var spline=global::OCCT.GeomConvert.SurfaceToBSplineSurface(general);
        if(spline.IsNull())throw CadMessage.Failure("Kernel.FaceNotWritableAsBSpline","The face cannot be written as a B-spline.");
        if(spline.IsUPeriodic())spline.SetUNotPeriodic();if(spline.IsVPeriodic())spline.SetVNotPeriodic();
        int rows=spline.NbUPoles(),columns=spline.NbVPoles();
        if((long)rows*columns>SweepSupportSurface.MaximumPoles||spline.UDegree()>25||spline.VDegree()>25)throw CadMessage.Failure("Kernel.FaceTooComplexForSupport","The face is too complex to copy as a support.");
        var poles=ImmutableArray.CreateBuilder<Vector3d>(rows*columns);var weights=ImmutableArray.CreateBuilder<double>(rows*columns);bool rational=spline.IsURational()||spline.IsVRational();
        for(int i=1;i<=rows;i++)for(int j=1;j<=columns;j++){using var p=spline.Pole(i,j);poles.Add(new(p.X(),p.Y(),p.Z()));weights.Add(spline.Weight(i,j));}
        var copy=new SweepSupportSurface(spline.UDegree(),spline.VDegree(),Enumerable.Range(1,spline.NbUKnots()).Select(spline.UKnot).ToImmutableArray(),
            Enumerable.Range(1,spline.NbUKnots()).Select(spline.UMultiplicity).ToImmutableArray(),Enumerable.Range(1,spline.NbVKnots()).Select(spline.VKnot).ToImmutableArray(),
            Enumerable.Range(1,spline.NbVKnots()).Select(spline.VMultiplicity).ToImmutableArray(),rows,poles.MoveToImmutable()){Weights=rational?weights.MoveToImmutable():[]};
        copy.Validate();
        // Both ways on a grid: the face lies on the copy, and the copy on the face's surface.
        using var written=Freeform.Face(SweepSupport.FromSurface(copy,RigidTransform3d.Identity));using var check=new Freeform(written);
        double size=0;
        for(int i=0;i<=8;i++)for(int j=0;j<=8;j++)
        {
            using var p=surface.Value(u1+(u2-u1)*(i+.13)/8.3,v1+(v2-v1)*(j+.29)/8.4);var point=new Vector3d(p.X(),p.Y(),p.Z());size=Math.Max(size,point.Length);
            if(!(check.At(point).Distance<=1e-8+1e-10*size))throw CadMessage.Failure("Kernel.FaceNotExactBSpline","The face was not written exactly as a B-spline.");
            using var q=spline.Value(check.U1+(check.U2-check.U1)*(i+.31)/8.6,check.V1+(check.V2-check.V1)*(j+.17)/8.5);
            using var projection=new global::OCCT.GeomAPI_ProjectPointOnSurf(q,surface,u1-(u2-u1)*.01,u2+(u2-u1)*.01,v1-(v2-v1)*.01,v2+(v2-v1)*.01,1e-12);
            if(projection.NbPoints()==0||!(projection.LowerDistance()<=1e-8+1e-10*size))throw CadMessage.Failure("Kernel.FaceNotExactBSpline","The face was not written exactly as a B-spline.");
        }
        return(kind,copy);
    }
    /// <summary>The copied surface of a freeform support as a face over its whole parameter range.</summary>
    public static Shape CopiedFace(SweepSupport support)=>Freeform.Face(support);
    /// <summary>A face of the support that the whole path lies on.</summary>
    public static Shape Face(Shape spine,SweepSupport support,CancellationToken token)
    {
        if(support.Kind==SweepSupportKind.Freeform)return FreeformFace(spine,support,token);
        var samples=Along(spine,64).ToArray();
        foreach(var (point,tangent) in samples)
        {
            var (distance,normal)=support.At(point);
            if(Math.Abs(distance)>1e-7||Math.Abs(normal.Dot(tangent))>1e-6)throw CadMessage.Failure("Kernel.PathNotOnSupportSurface","The path does not lie on the support surface.");
        }
        token.ThrowIfCancellationRequested();
        // The seam goes to the middle of the widest gap around the axis, so that the path does not cross it.
        var local=samples.Select(s=>support.Frame.Inverse().Apply(s.Point)).ToArray();var angles=local.Select(p=>Math.Atan2(p.Y,p.X)).Order().ToArray();
        double seam=0,widest=-1;
        for(int i=0;i<angles.Length;i++)
        {
            double gap=i+1<angles.Length?angles[i+1]-angles[i]:angles[0]+2*Math.PI-angles[^1];
            if(gap>widest){widest=gap;seam=angles[i]+gap/2;}
        }
        if(widest<.15)throw CadMessage.Failure("Kernel.PathAroundSupportSurface","The path goes all the way around the support surface.");
        if(local.Any(p=>double.Hypot(p.X,p.Y)<1e-3*support.Radius))throw CadMessage.Failure("Kernel.PathTooCloseToSupportAxis","The path passes too close to the axis of the support surface.");
        var frame=support.Frame;var x=frame.Rotation.Rotate(new Vector3d(Math.Cos(seam),Math.Sin(seam),0));var z=frame.Rotation.Rotate(Vector3d.UnitZ);
        using var origin=new global::OCCT.gp_Pnt(frame.Translation.X,frame.Translation.Y,frame.Translation.Z);using var axis=new global::OCCT.gp_Dir(z.X,z.Y,z.Z);using var zero=new global::OCCT.gp_Dir(x.X,x.Y,x.Z);
        using var axes=new global::OCCT.gp_Ax3(origin,axis,zero);double low=local.Min(p=>p.Z),high=local.Max(p=>p.Z),margin=(high-low)*.25+support.Radius*.25;
        Shape face;
        switch(support.Kind)
        {
            case SweepSupportKind.Sphere:{using var surface=new global::OCCT.gp_Sphere(axes,support.Radius);using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(surface);face=maker.Face();break;}
            case SweepSupportKind.Cone:
            {
                double c=Math.Cos(support.HalfAngle),s=Math.Sin(support.HalfAngle);using var surface=new global::OCCT.gp_Cone(axes,support.HalfAngle,support.Radius);
                double a=(low-margin)/c,b=(high+margin)/c,apex=-support.Radius/s;if(s>0)a=Math.Max(a,apex*.999999);else b=Math.Min(b,apex*.999999);
                using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(surface,0,2*Math.PI,a,b);face=maker.Face();break;
            }
            default:{using var surface=new global::OCCT.gp_Cylinder(axes,support.Radius);using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(surface,0,2*Math.PI,low-margin,high+margin);face=maker.Face();break;}
        }
        return face;
    }
    /// <summary>
    /// The copied surface, after measuring along the path that it lies on it (1e-7 mm), that its normal is defined there, and that the path does not
    /// jump across the seam of a closed surface or go around it.
    /// </summary>
    private static Shape FreeformFace(Shape spine,SweepSupport support,CancellationToken token)
    {
        var face=Freeform.Face(support);
        try
        {
            using var surface=new Freeform(face);var samples=Along(spine,128).ToArray();(double U,double V)? previous=null;
            foreach(var (point,tangent) in samples)
            {
                token.ThrowIfCancellationRequested();var (distance,u,v,normal)=surface.At(point);
                if(!(distance<=1e-7))throw CadMessage.Failure("Kernel.PathLeavesSupportSurface",FormattableString.Invariant($"The path leaves the support surface by {(double.IsFinite(distance)?distance:double.NaN):G3} mm; it must lie on it within 1e-7 mm."),(double.IsFinite(distance)?distance:double.NaN));
                if(normal is not {} n)throw CadMessage.Failure("Kernel.PathPassesUndefinedNormal","The path passes a point of the support surface where its normal is not defined.");
                if(Math.Abs(n.Dot(tangent))>1e-6)throw CadMessage.Failure("Kernel.PathNotOnSupportSurface","The path does not lie on the support surface.");
                if(previous is {} last&&(Math.Abs(u-last.U)>.25*(surface.U2-surface.U1)||Math.Abs(v-last.V)>.25*(surface.V2-surface.V1)))
                    throw CadMessage.Failure("Kernel.PathCrossesSupportSeam","The path crosses the seam of the support surface or goes around it.");
                previous=(u,v);
            }
            return face;
        }
        catch{face.Dispose();throw;}
    }
    /// <summary>The corners of the section, carried along with the surface normal, lie on the result.</summary>
    public static void Confirm(Shape result,Shape spine,Shape section,SweepSupport support,CancellationToken token)
    {
        using var face=support.Kind==SweepSupportKind.Freeform?Freeform.Face(support):null;using var surface=face is null?null:new Freeform(face);
        Vector3d Normal(Vector3d p)=>surface is null?support.At(p).Normal:surface.At(p).Normal??throw CadMessage.Failure("Kernel.SupportSurfaceNoNormalOnPath","The support surface has no normal on the path.");
        var samples=Along(spine,surface is null?12:32).ToArray();var (start,direction)=samples[0];var n=Normal(start);var b=direction.Cross(n);
        var vertices=section.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);var faces=result.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL);
        try
        {
            var normals=samples.Select(s=>Normal(s.Point)).ToArray();
            foreach(var v in vertices)
            {
                using var vertex=global::OCCT.TopoDSFunctions.Vertex(v);using var p=global::OCCT.BRep_Tool.Pnt(vertex);var d=new Vector3d(p.X(),p.Y(),p.Z())-start;double x=d.Dot(n),y=d.Dot(b);
                for(int i=0;i<samples.Length;i++)
                {
                    token.ThrowIfCancellationRequested();var (point,tangent)=samples[i];var normal=normals[i];var q=point+normal*x+tangent.Cross(normal)*y;
                    using var at=new global::OCCT.gp_Pnt(q.X,q.Y,q.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(at);using var probe=new Shape(maker.Vertex());
                    if(faces.Min(f=>f.DistanceTo(probe).Distance)>1e-6)throw CadMessage.Failure("Kernel.SectionLosesSupportAngle","The section does not keep its angle to the support surface here.");
                }
            }
        }
        finally{foreach(var v in vertices)v?.Dispose();foreach(var f in faces)f?.Dispose();}
    }
}
