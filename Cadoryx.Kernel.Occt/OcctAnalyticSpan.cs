using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Shape = global::OCCT.TopoDS_Shape;
using SurfaceType = global::OCCT.GeomAbs_SurfaceType;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// The material between two limit faces of which at least one is a cylinder, a sphere or a plane with curved edges. Every limit is cut to the part over
/// the profile, on the side of it that the branch names, and extruded along the direction; the material is what the two extrusions have in common. The
/// faces stay the original surfaces. Three equalities prove it: each part covers the profile once (the volume of its extrusion by one millimetre is the
/// profile area), and the volume of the material is the difference of the volumes up to each limit, which fails as soon as they cross.
/// </summary>
internal static class OcctAnalyticSpan
{
    public static bool Is(Shape limit)
    {
        var type=limit.GetFaceSurfaceSnapshot().SurfaceType;
        return type is SurfaceType.GeomAbs_Cylinder or SurfaceType.GeomAbs_Sphere||type==SurfaceType.GeomAbs_Plane&&!StraightEdges(limit);
    }
    public static bool StraightEdges(Shape face)
    {
        foreach(var part in face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))
        using(part)
        {
            using var edge=global::OCCT.TopoDSFunctions.Edge(part);using var curve=global::OCCT.Handle_BRepAdaptor_Curve.Create(edge);
            if(curve.GetType()!=global::OCCT.GeomAbs_CurveType.GeomAbs_Line)return false;
        }
        return true;
    }

    /// <summary>The material from the near or far part of one limit to that of the other, over a profile in a plane.</summary>
    public static Shape Material(Shape profile,Vector3d origin,Vector3d direction,(Shape Face,ExtrusionSurfaceBranch Branch) from,(Shape Face,ExtrusionSurfaceBranch Branch) until,CancellationToken token)
    {
        double area=Area(profile);if(area<=1e-8)throw new CadValidationException("The profile has no area.");
        double reach=1;
        foreach(var shape in new[]{profile,from.Face,until.Face})
        {
            var b=shape.GetBoundingBox();
            foreach(var x in new[]{b.Minimum.X,b.Maximum.X})foreach(var y in new[]{b.Minimum.Y,b.Maximum.Y})foreach(var z in new[]{b.Minimum.Z,b.Maximum.Z})
                reach=Math.Max(reach,Math.Abs((new Vector3d(x,y,z)-origin).Dot(direction)));
        }
        reach=reach*1.25+1;
        using var column=Extruded(profile,direction*reach);using var first=Part(from.Face,from.Branch,column,direction,area,"From",token);using var last=Part(until.Face,until.Branch,column,direction,area,"Until",token);
        token.ThrowIfCancellationRequested();
        using var above=Extruded(first,direction*(2*reach));using var below=Extruded(last,direction*(-2*reach));
        // Up to each limit from the plane of the profile.
        using var underFirst=Extruded(first,direction*(-2*reach));using var toFirst=column.Common(underFirst);using var toLast=column.Common(below);
        double start=Volume(toFirst),end=Volume(toLast),budget=Math.Max(1e-7,end*1e-9);
        using var between=below.Common(above);double volume=Volume(between);
        if(start<=budget)throw new CadValidationException("The From surface does not lie in front of the profile plane.");
        if(volume<=budget||Math.Abs(volume-(end-start))>Math.Max(1e-6,end*1e-8))throw new CadValidationException("The From surface has to lie wholly in front of the Until surface over the whole profile.");
        if(!between.GetValidationReport(true,true).IsValid||!between.GetSelfInterferenceReport().IsClear)throw new CadValidationException("The material between the two surfaces is not valid.");
        return Clone(between);
    }
    /// <summary>The part of a limit over the profile on the named side; it has to cover the profile exactly once.</summary>
    private static Shape Part(Shape limit,ExtrusionSurfaceBranch branch,Shape column,Vector3d direction,double area,string role,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var half=Side(limit,branch,direction,role);using var part=(half??limit).Common(column);
        if(Area(part)<=1e-9)throw new CadValidationException($"The {role} surface does not meet the profile on this branch.");
        using var one=Extruded(part,direction);
        double covered=Volume(one);
        if(Math.Abs(covered-area)>Math.Max(1e-7,area*1e-8))
            throw new CadValidationException(covered<area?$"The {role} surface does not cover the whole material profile on this branch ({covered:R} of {area:R} mm²).":$"The {role} surface meets the profile more than once ({covered:R} of {area:R} mm²).");
        using var solid=Extruded(part,direction*Math.Max(1,Math.Sqrt(area)));
        if(!solid.GetValidationReport(true,true).IsValid||!solid.GetSelfInterferenceReport().IsClear)throw new CadValidationException($"The {role} surface folds back along the extrusion direction over the profile.");
        return Clone(part);
    }
    /// <summary>The half of a cylinder or sphere that faces against (near) or along (far) the direction; null for a surface that is met once.</summary>
    private static Shape? Side(Shape limit,ExtrusionSurfaceBranch branch,Vector3d direction,string role)
    {
        using var face=global::OCCT.TopoDSFunctions.Face(limit);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,false);
        Vector3d center,across;
        switch(limit.GetFaceSurfaceSnapshot().SurfaceType)
        {
            case SurfaceType.GeomAbs_Cylinder:
            {
                using var cylinder=surface.Cylinder();using var axis=cylinder.Axis();using var at=axis.Location();using var along=axis.Direction();
                center=new(at.X(),at.Y(),at.Z());var line=new Vector3d(along.X(),along.Y(),along.Z());across=direction-line*direction.Dot(line);break;
            }
            case SurfaceType.GeomAbs_Sphere:{using var sphere=surface.Sphere();using var at=sphere.Location();center=new(at.X(),at.Y(),at.Z());across=direction;break;}
            default:
                if(branch!=ExtrusionSurfaceBranch.Near)throw new CadValidationException($"The {role} surface is met once; choose the near branch.");
                return null;
        }
        if(across.Length<1e-6)throw new CadValidationException($"The {role} cylinder runs along the extrusion direction.");
        // Near is met first: on the side of the axis that lies against the direction.
        var normal=across.Normalized()*(branch==ExtrusionSurfaceBranch.Near?-1:1);
        using var origin=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);using var outward=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);using var plane=new global::OCCT.gp_Pln(origin,outward);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(plane);using var cutting=maker.Face();using var side=new global::OCCT.gp_Pnt(center.X+normal.X,center.Y+normal.Y,center.Z+normal.Z);
        using var halfSpace=new global::OCCT.BRepPrimAPI_MakeHalfSpace(cutting,side);using var solid=halfSpace.Solid();using var kept=new Shape(solid);
        return limit.Common(kept);
    }
    // The prism with canonical side faces (planes and cylinders where they are such): the intersections with them are exact lines and conics.
    private static Shape Extruded(Shape shape,Vector3d by){using var vector=new global::OCCT.gp_Vec(by.X,by.Y,by.Z);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(shape,vector,false,true);return prism.Shape();}
    private static Shape Clone(Shape shape){using var copier=new global::OCCT.BRepBuilderAPI_Copy(shape);return copier.Shape();}
    private static double Area(Shape shape)=>Sum(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,MassPropertyKind.Area);
    private static double Volume(Shape shape)=>Sum(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,MassPropertyKind.Volume);
    private static double Sum(Shape shape,global::OCCT.TopAbs_ShapeEnum kind,MassPropertyKind property)
    {
        var parts=shape.GetSubShapes(kind);
        try{return parts.Sum(p=>Math.Abs(p.InspectAdaptiveProperties(property,1e-11).Properties.Mass));}
        finally{foreach(var p in parts)p?.Dispose();}
    }
}
