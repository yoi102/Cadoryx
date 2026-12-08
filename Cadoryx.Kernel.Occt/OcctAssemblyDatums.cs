using Cadoryx.NativeOcct;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Assemblies;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel : IAssemblyDatumResolver
{
    /// <summary>Extracts only provable analytic datums from the exact original BRep map.</summary>
    public Task<AssemblyDatumReference> ResolveAssemblyDatumAsync(DocumentSnapshot document,
        OccurrencePath path,BodyId bodyId,int fullTopologyIndex,string fingerprint,
        IAssetStore assets,CancellationToken token=default)=>Run(()=>
    {
        token.ThrowIfCancellationRequested();
        var occurrence=document.EnumerateOccurrences().SingleOrDefault(o=>o.Path.Equals(path))??
            throw CadMessage.Failure("Kernel.AssemblyInstancePathGone","The selected instance path no longer exists.");
        if(document.Definitions[occurrence.DefinitionId] is not PartDefinition part||
           !part.Bodies.Contains(bodyId)||!document.Bodies.TryGetValue(bodyId,out var body))
            throw CadMessage.Failure("Kernel.AssemblyBodyNotInDefinition","The selected body is not in this instance definition.");
        var geometry=body.Geometry;
        using var shape=OcctGeometryBridge.ReadShape(geometry,assets);
        using var map=TopologySnapshot.Create(shape);
        if(map.Fingerprint!=fingerprint||fullTopologyIndex<0||fullTopologyIndex>=map.Topology.Count)
            throw CadMessage.Failure("Kernel.AssemblyBRepMapChanged","The picked BRep map changed; reselect the face or edge.");
        var kind=map.Topology[fullTopologyIndex].Kind;
        if(kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
            throw CadMessage.Failure("Kernel.DatumSelectFaceOrCircularEdge","Select a plane, cylindrical, spherical, conical or toroidal face or a circular edge.");
        using var subshape=map.CopySubshape(map.Select(fullTopologyIndex));
        AssemblyDatumGeometry datumKind;Vector3d point,axis;double radius=0,halfAngle=0,minor=0;
        if(kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
        {
            var surface=subshape.GetFaceSurfaceSnapshot();
            var type=surface.SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion?Swept(subshape,surface):surface.SurfaceType;
            if(type is not (global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or
               global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus))
                throw CadMessage.Failure("Kernel.DatumOnlyAnalyticFaces","Only analytic planar, cylindrical, spherical, conical or toroidal faces can be assembly datums.");
            var u=Mid(surface.FirstUParameter,surface.LastUParameter);
            var v=Mid(surface.FirstVParameter,surface.LastVParameter);
            if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Torus)
            {
                // A circle round the main axis (constant v, u running round) gives the axis; a circle round the tube (constant u, v
                // running round) gives the tube centre and the minor radius. The centre is the tube centre's foot on the axis.
                double uSpan=surface.LastUParameter-surface.FirstUParameter,vSpan=surface.LastVParameter-surface.FirstVParameter;
                if(!double.IsFinite(uSpan)||!double.IsFinite(vSpan)||uSpan<0.1||vSpan<0.1)
                    throw CadMessage.Failure("Kernel.DatumTorusTooNarrow","Toroidal face is too narrow to identify its axis and tube.");
                var (ringCentre,ringAxis,_)=Circle(P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.2,v).Point),
                    P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.5,v).Point),
                    P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.8,v).Point));
                var (tube,_,tubeRadius)=Circle(P(subshape.EvaluateFace(u,surface.FirstVParameter+vSpan*0.2).Point),
                    P(subshape.EvaluateFace(u,surface.FirstVParameter+vSpan*0.5).Point),
                    P(subshape.EvaluateFace(u,surface.FirstVParameter+vSpan*0.8).Point));
                point=ringCentre+ringAxis*(tube-ringCentre).Dot(ringAxis);axis=ringAxis;
                radius=(tube-point).Length;minor=tubeRadius;
                if(radius<1e-6)throw CadMessage.Failure("Kernel.DatumTorusNoMajorRadius","Toroidal face has no measurable major radius.");
                datumKind=AssemblyDatumGeometry.TorusFace;
            }
            else if(type is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone)
            {
                // Two circles round the axis (constant v, u running round) give the axis, and from their radii the sphere
                // centre and radius or the cone apex and half-angle.
                if(!double.IsFinite(surface.FirstUParameter)||!double.IsFinite(surface.LastUParameter)||
                   surface.LastUParameter-surface.FirstUParameter<0.1)
                    throw CadMessage.Failure("Kernel.DatumRoundFaceAngleAmbiguous","Round face has an ambiguous angular range.");
                double uSpan=surface.LastUParameter-surface.FirstUParameter,vSpan=surface.LastVParameter-surface.FirstVParameter;
                (Vector3d Center,Vector3d Axis,double Radius) Ring(double at)
                {
                    double level=surface.FirstVParameter+vSpan*at;
                    return Circle(P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.2,level).Point),
                        P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.5,level).Point),
                        P(subshape.EvaluateFace(surface.FirstUParameter+uSpan*0.8,level).Point));
                }
                var (c1,ringAxis,r1)=Ring(0.25);var (c2,_,r2)=Ring(0.75);
                double d=(c2-c1).Length;
                if(!double.IsFinite(d)||d<1e-7)throw CadMessage.Failure("Kernel.DatumRoundFaceTooShort","Round face is too short to identify its axis.");
                var along=(c2-c1)/d;
                if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere)
                {
                    // On the axis, t from the first circle's centre: r1^2 + t^2 = r2^2 + (t-d)^2 = R^2.
                    double t=(r2*r2-r1*r1+d*d)/(2*d);
                    point=c1+along*t;radius=Math.Sqrt(r1*r1+t*t);axis=ringAxis;
                    datumKind=AssemblyDatumGeometry.SphereFace;
                }
                else
                {
                    if(Math.Abs(r2-r1)<1e-9*Math.Max(1,d))throw CadMessage.Failure("Kernel.DatumConeNoTaper","Conical face has no measurable taper.");
                    // The axis points from the apex into the opening, where the radius grows.
                    if(r2<r1){along=along*-1;(c1,c2,r1,r2)=(c2,c1,r2,r1);}
                    halfAngle=Math.Atan((r2-r1)/d);
                    point=c1-along*(r1/Math.Tan(halfAngle));axis=along;radius=(r1+r2)/2;
                    datumKind=AssemblyDatumGeometry.ConeFace;
                }
            }
            else if(type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)
            {
                var evaluation=subshape.EvaluateFace(u,v);
                point=P(evaluation.Point);axis=P(evaluation.Normal).Normalized();
                datumKind=AssemblyDatumGeometry.PlaneFace;
            }
            else
            {
                if(!double.IsFinite(surface.FirstUParameter)||!double.IsFinite(surface.LastUParameter)||
                   surface.LastUParameter-surface.FirstUParameter<0.1)
                    throw CadMessage.Failure("Kernel.DatumCylinderAngleAmbiguous","Cylindrical face has an ambiguous angular range.");
                double span=surface.LastUParameter-surface.FirstUParameter;
                var p=P(subshape.EvaluateFace(surface.FirstUParameter+span*0.2,v).Point);
                var q=P(subshape.EvaluateFace(surface.FirstUParameter+span*0.5,v).Point);
                var r=P(subshape.EvaluateFace(surface.FirstUParameter+span*0.8,v).Point);
                (point,axis,radius)=Circle(p,q,r);
                var derivative=subshape.EvaluateFaceDerivatives(u,v);
                var direction=P(derivative.VDerivative).Normalized();
                axis=axis.Dot(direction)<0?axis*-1:axis;
                datumKind=AssemblyDatumGeometry.CylinderFace;
            }
        }
        else
        {
            var curve=subshape.GetEdgeCurveSnapshot();
            if(curve.CurveType!=global::OCCT.GeomAbs_CurveType.GeomAbs_Circle||!double.IsFinite(curve.FirstParameter)||
               !double.IsFinite(curve.LastParameter)||curve.LastParameter-curve.FirstParameter<0.1)
                throw CadMessage.Failure("Kernel.DatumOnlyAnalyticCircle","Only a nondegenerate analytic circular edge is a datum.");
            var span=curve.LastParameter-curve.FirstParameter;
            (point,axis,radius)=Circle(
                P(subshape.EvaluateEdge(curve.FirstParameter+span*0.2).Point),
                P(subshape.EvaluateEdge(curve.FirstParameter+span*0.5).Point),
                P(subshape.EvaluateEdge(curve.FirstParameter+span*0.8).Point));
            datumKind=AssemblyDatumGeometry.CircleEdge;
        }
        var result=new AssemblyDatumReference(path,occurrence.DefinitionId,bodyId,body.Producer,
            geometry.Revision,geometry.AssetId,map.Fingerprint,fullTopologyIndex,datumKind,
            point,axis,radius,HalfAngleRad:halfAngle,MinorRadiusMm:minor);
        result.Validate(document.Id);return result;
    },token);

    private static double Mid(double a,double b)
    {
        if(!double.IsFinite(a)||!double.IsFinite(b)||b<a)
            throw CadMessage.Failure("Kernel.DatumSurfaceNoFiniteBounds","The selected analytic surface has no finite parameter bounds.");
        return a+(b-a)*0.5;
    }
    /// <summary>
    /// 2026-12-09 (A5): a face swept straight from an exact circle along the circle's axis (the bore of an extruded nut or washer, an
    /// extruded boss) is a cylinder exactly, and one swept from an exact line a plane. The native extrusion type proves every section is
    /// the same basis moved along the generator, and the section and generator types are read, not sampled (as the size inspection does
    /// for planes). A circle swept aslant is an elliptic cylinder, which is no datum.
    /// </summary>
    private static global::OCCT.GeomAbs_SurfaceType Swept(global::OCCT.TopoDS_Shape face,FaceGeometry surface)
    {
        double u=Mid(surface.FirstUParameter,surface.LastUParameter),v=Mid(surface.FirstVParameter,surface.LastVParameter);
        try
        {
            using var section=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantV,v,new(surface.FirstUParameter,surface.LastUParameter));
            using var generator=SurfaceModeling.CreateIsoEdge(face,SurfaceIsoDirection.ConstantU,u,new(surface.FirstVParameter,surface.LastVParameter));
            var curve=section.GetEdgeCurveSnapshot();
            if(generator.GetEdgeCurveSnapshot().CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)
            {
                if(curve.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane;
                double span=curve.LastParameter-curve.FirstParameter;
                if(curve.CurveType==global::OCCT.GeomAbs_CurveType.GeomAbs_Circle&&span>=0.1)
                {
                    var (_,axis,_)=Circle(P(section.EvaluateEdge(curve.FirstParameter+span*0.2).Point),P(section.EvaluateEdge(curve.FirstParameter+span*0.5).Point),
                        P(section.EvaluateEdge(curve.FirstParameter+span*0.8).Point));
                    var along=P(face.EvaluateFaceDerivatives(u,v).VDerivative).Normalized();
                    if(Math.Abs(Math.Abs(axis.Dot(along))-1)<1e-9)return global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder;
                }
            }
        }
        // An iso-curve OCCT cannot build or read proves nothing; the face is then refused as not analytic.
        catch(Exception e) when(e is ArgumentException or InvalidOperationException&&e is not CadValidationException){}
        return global::OCCT.GeomAbs_SurfaceType.GeomAbs_SurfaceOfExtrusion;
    }
    private static Vector3d P(ModelPoint p)=>new(p.X,p.Y,p.Z);
    private static (Vector3d Center,Vector3d Axis,double Radius) Circle(Vector3d p,Vector3d q,Vector3d r)
    {
        var a=q-p;var b=r-p;var cross=a.Cross(b);double squared=cross.Dot(cross);
        if(!double.IsFinite(squared)||squared<1e-14)
            throw CadMessage.Failure("Kernel.CircularDatumDegenerate","Circular datum is degenerate or too short to identify its center.");
        var center=p+(b.Cross(cross)*a.Dot(a)+cross.Cross(a)*b.Dot(b))/(2*squared);
        var radius=(p-center).Length;
        if(!double.IsFinite(radius)||radius<1e-6||radius>1e9)
            throw CadMessage.Failure("Kernel.CircularDatumRadiusInvalid","Circular datum radius is invalid.");
        return(center,cross.Normalized(),radius);
    }
}
