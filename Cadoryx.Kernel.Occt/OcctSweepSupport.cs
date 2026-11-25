using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>A sweep whose section keeps its angle to an analytic surface that its path lies on.</summary>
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
    /// <summary>A face of the support that the whole path lies on.</summary>
    public static Shape Face(Shape spine,SweepSupport support,CancellationToken token)
    {
        var samples=Along(spine,64).ToArray();
        foreach(var (point,tangent) in samples)
        {
            var (distance,normal)=support.At(point);
            if(Math.Abs(distance)>1e-7||Math.Abs(normal.Dot(tangent))>1e-6)throw new CadValidationException("The path does not lie on the support surface.");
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
        if(widest<.15)throw new CadValidationException("The path goes all the way around the support surface.");
        if(local.Any(p=>double.Hypot(p.X,p.Y)<1e-3*support.Radius))throw new CadValidationException("The path passes too close to the axis of the support surface.");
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
    /// <summary>The corners of the section, carried along with the surface normal, lie on the result.</summary>
    public static void Confirm(Shape result,Shape spine,Shape section,SweepSupport support,CancellationToken token)
    {
        var samples=Along(spine,12).ToArray();var (start,direction)=samples[0];var n=support.At(start).Normal;var b=direction.Cross(n);
        var vertices=section.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);var faces=result.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL);
        try
        {
            foreach(var v in vertices)
            {
                using var vertex=global::OCCT.TopoDSFunctions.Vertex(v);using var p=global::OCCT.BRep_Tool.Pnt(vertex);var d=new Vector3d(p.X(),p.Y(),p.Z())-start;double x=d.Dot(n),y=d.Dot(b);
                foreach(var (point,tangent) in samples)
                {
                    token.ThrowIfCancellationRequested();var normal=support.At(point).Normal;var q=point+normal*x+tangent.Cross(normal)*y;
                    using var at=new global::OCCT.gp_Pnt(q.X,q.Y,q.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(at);using var probe=new Shape(maker.Vertex());
                    if(faces.Min(f=>f.DistanceTo(probe).Distance)>1e-6)throw new CadValidationException("The section does not keep its angle to the support surface here.");
                }
            }
        }
        finally{foreach(var v in vertices)v?.Dispose();foreach(var f in faces)f?.Dispose();}
    }
}
