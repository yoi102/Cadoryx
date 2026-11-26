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
/// Cones, tori, surfaces of revolution and of extrusion, offset surfaces and the far side of freeform surfaces are not cut by a half-space: the column
/// over the profile is split by the face itself, and the pieces tell which part of the face is met first (near) or last (far) along every line.
/// </summary>
internal static class OcctAnalyticSpan
{
    public static bool Is(Shape limit)
    {
        var type=limit.GetFaceSurfaceSnapshot().SurfaceType;
        return type is SurfaceType.GeomAbs_Cylinder or SurfaceType.GeomAbs_Sphere||type==SurfaceType.GeomAbs_Plane&&!StraightEdges(limit)||General(limit);
    }
    /// <summary>The kinds that are cut by splitting the column with the face.</summary>
    public static bool General(Shape limit)=>limit.GetFaceSurfaceSnapshot().SurfaceType is SurfaceType.GeomAbs_Cone or SurfaceType.GeomAbs_Torus or
        SurfaceType.GeomAbs_SurfaceOfRevolution or SurfaceType.GeomAbs_SurfaceOfExtrusion or SurfaceType.GeomAbs_OffsetSurface;
    private static bool Freeform(Shape limit)=>limit.GetFaceSurfaceSnapshot().SurfaceType is SurfaceType.GeomAbs_BezierSurface or SurfaceType.GeomAbs_BSplineSurface;
    /// <summary>A Bézier or B-spline surface with weights; the coefficient proof refuses these.</summary>
    private static bool Rational(Shape limit)
    {
        using var face=global::OCCT.TopoDSFunctions.Face(limit);using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,false);
        switch(surface.GetType())
        {
            case SurfaceType.GeomAbs_BSplineSurface:{using var spline=surface.BSpline();return spline.IsURational()||spline.IsVRational();}
            case SurfaceType.GeomAbs_BezierSurface:{using var bezier=surface.Bezier();return bezier.IsURational()||bezier.IsVRational();}
            default:return false;
        }
    }
    /// <summary>Whether a limit on its branch goes this way: the kinds above, and also rational freeform surfaces and the far side of every freeform surface.</summary>
    public static bool Routes(Shape limit,ExtrusionSurfaceBranch branch)=>Is(limit)||Freeform(limit)&&(branch==ExtrusionSurfaceBranch.Far||Rational(limit));
    private static bool Splits(Shape limit,ExtrusionSurfaceBranch branch)=>General(limit)||Freeform(limit)&&(branch==ExtrusionSurfaceBranch.Far||Rational(limit));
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
        double area=Area(profile);if(area<=1e-8)throw CadMessage.Failure("Kernel.SpanProfileNoArea","The profile has no area.");
        double reach=1;
        foreach(var shape in new[]{profile,from.Face,until.Face})
        {
            var b=shape.GetBoundingBox();
            foreach(var x in new[]{b.Minimum.X,b.Maximum.X})foreach(var y in new[]{b.Minimum.Y,b.Maximum.Y})foreach(var z in new[]{b.Minimum.Z,b.Maximum.Z})
                reach=Math.Max(reach,Math.Abs((new Vector3d(x,y,z)-origin).Dot(direction)));
        }
        reach=reach*1.25+1;
        using var column=new Column(profile,direction*reach);
        var fromPart=Part(from.Face,from.Branch,column,direction,area,"From",token);using var first=fromPart.Part;var untilPart=Part(until.Face,until.Branch,column,direction,area,"Until",token);using var last=untilPart.Part;
        token.ThrowIfCancellationRequested();
        if(fromPart.Splits||untilPart.Splits)return Between(column,direction,reach,area,(first,fromPart.Splits),(last,untilPart.Splits),token);
        using var above=Extruded(first,direction*(2*reach));using var below=Extruded(last,direction*(-2*reach));
        // Up to each limit from the plane of the profile.
        using var underFirst=Extruded(first,direction*(-2*reach));using var toFirst=column.Solid.Common(underFirst);using var toLast=column.Solid.Common(below);
        double start=Volume(toFirst),end=Volume(toLast),budget=Math.Max(1e-7,end*1e-9);
        using var between=below.Common(above);double volume=Volume(between);
        if(start<=budget)throw CadMessage.Failure("Kernel.SpanFromNotInFront","The From surface does not lie in front of the profile plane.");
        if(volume<=budget||Math.Abs(volume-(end-start))>Math.Max(1e-6,end*1e-8))throw CadMessage.Failure("Kernel.SpanFromNotBeforeUntil","The From surface has to lie wholly in front of the Until surface over the whole profile.");
        if(!between.GetValidationReport(true,true).IsValid||!between.GetSelfInterferenceReport().IsClear)throw CadMessage.Failure("Kernel.SpanMaterialInvalid","The material between the two surfaces is not valid.");
        return Clone(between);
    }
    /// <summary>
    /// The same equalities when a limit is split: the region up to it is the part of the column below its part, from splitting the column with that part;
    /// the region up to any other limit is as above, and the material is the region up to the Until limit less the region up to the From limit.
    /// </summary>
    private static Shape Between(Column column,Vector3d direction,double reach,double area,(Shape Part,bool Splits) first,(Shape Part,bool Splits) last,CancellationToken token)
    {
        Shape Region(Shape part,bool splits,string role)
        {
            if(splits)return Below(column,part,direction,area,role,token);
            using var under=Extruded(part,direction*(-2*reach));return column.Solid.Common(under);
        }
        using var toFirst=Region(first.Part,first.Splits,"From");using var toLast=Region(last.Part,last.Splits,"Until");
        double start=Volume(toFirst),end=Volume(toLast),budget=Math.Max(1e-7,end*1e-9);
        if(start<=budget)throw CadMessage.Failure("Kernel.SpanFromNotInFront","The From surface does not lie in front of the profile plane.");
        token.ThrowIfCancellationRequested();
        using var between=toLast.Cut(toFirst);double volume=Volume(between);
        if(volume<=budget||Math.Abs(volume-(end-start))>Math.Max(1e-6,end*1e-8))throw CadMessage.Failure("Kernel.SpanFromNotBeforeUntil","The From surface has to lie wholly in front of the Until surface over the whole profile.");
        if(!between.GetValidationReport(true,true).IsValid||!between.GetSelfInterferenceReport().IsClear)throw CadMessage.Failure("Kernel.SpanMaterialInvalid","The material between the two surfaces is not valid.");
        return Clone(between);
    }
    /// <summary>
    /// The part of a limit over the profile on the named side; it has to cover the profile exactly once. The near side of a freeform face that meets the
    /// profile more than once is taken from the split column instead (what is met first); whether that happened is returned with the part. Every freeform
    /// part also has to meet each line of the column in one piece (see <see cref="Below"/>), so a fold is refused whichever way the part was taken.
    /// </summary>
    /// <summary>The name of a limit ("From" or "Until") as it appears in a refusal, translated with it.</summary>
    private static CadMessage Role(string role)=>role=="From"?new CadMessage("Kernel.SpanRoleFrom","From"):new CadMessage("Kernel.SpanRoleUntil","Until");
    private static (Shape Part,bool Splits) Part(Shape limit,ExtrusionSurfaceBranch branch,Column column,Vector3d direction,double area,string role,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        bool splits=Splits(limit,branch);
        using var half=splits?null:Side(limit,branch,direction,role);var part=splits?Sheet(limit,branch,column,role,token):(half??limit).Common(column.Solid);
        try
        {
            if(Area(part)<=1e-9)throw CadMessage.Failure("Kernel.SpanSurfaceMissesProfile",$"The {role} surface does not meet the profile on this branch.",Role(role));
            double covered;using(var one=Extruded(part,direction))covered=Volume(one);
            double budget=Math.Max(1e-7,area*1e-8);
            if(!splits&&Freeform(limit)&&covered>area+budget)
            {
                var sheet=Sheet(limit,branch,column,role,token);part.Dispose();part=sheet;splits=true;using var one=Extruded(part,direction);covered=Volume(one);
            }
            if(Math.Abs(covered-area)>budget)
                throw covered<area?CadMessage.Failure("Kernel.SpanSurfaceUndercoversProfile",$"The {role} surface does not cover the whole material profile on this branch ({covered:R} of {area:R} mm²).",Role(role),covered,area):
                    CadMessage.Failure("Kernel.SpanSurfaceMeetsProfileTwice",$"The {role} surface meets the profile more than once ({covered:R} of {area:R} mm²).",Role(role),covered,area);
            // The covering above is signed and the prism check below misses folds shallower than its height: a freeform part taken as it lies in the
            // column must also pass the one-piece equality of the split route. Only the check is added; the material is still built as before.
            if(!splits&&Freeform(limit))using(Below(column,part,direction,area,role,token)){}
            using var solid=Extruded(part,direction*Math.Max(1,Math.Sqrt(area)));
            if(!solid.GetValidationReport(true,true).IsValid||!solid.GetSelfInterferenceReport().IsClear)throw CadMessage.Failure("Kernel.SpanSurfaceFoldsBack",$"The {role} surface folds back along the extrusion direction over the profile.",Role(role));
            return(Clone(part),splits);
        }
        finally{part.Dispose();}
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
                if(branch!=ExtrusionSurfaceBranch.Near)throw CadMessage.Failure("Kernel.SpanSurfaceMetOnceNearBranch",$"The {role} surface is met once; choose the near branch.",Role(role));
                return null;
        }
        if(across.Length<1e-6)throw CadMessage.Failure("Kernel.SpanCylinderAlongDirection",$"The {role} cylinder runs along the extrusion direction.",Role(role));
        // Near is met first: on the side of the axis that lies against the direction.
        var normal=across.Normalized()*(branch==ExtrusionSurfaceBranch.Near?-1:1);
        using var origin=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);using var outward=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);using var plane=new global::OCCT.gp_Pln(origin,outward);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(plane);using var cutting=maker.Face();using var side=new global::OCCT.gp_Pnt(center.X+normal.X,center.Y+normal.Y,center.Z+normal.Z);
        using var halfSpace=new global::OCCT.BRepPrimAPI_MakeHalfSpace(cutting,side);using var solid=halfSpace.Solid();using var kept=new Shape(solid);
        return limit.Common(kept);
    }

    /// <summary>
    /// The part of a limit that is met first (near) or last (far) along the direction, from splitting the column with the face. Every piece of the column
    /// lies at the profile (bottom), at the far end (top) or in between (middle); a piece at both ends means that a line of the column misses the face.
    /// Every part of the face lies between two pieces: bottom|top where the face is met once, bottom|middle and middle|top where it is met twice. Anything
    /// else is refused: middle|middle (met more than twice), once and twice together (the direction is tangent to the face over the profile), a part of
    /// the face inside a piece (the face ends over the profile). The parts keep the face's own surface; their edges on the column are OCCT's intersections.
    /// </summary>
    private static Shape Sheet(Shape limit,ExtrusionSurfaceBranch branch,Column column,string role,CancellationToken token)
    {
        using var split=new Pieces(column,limit,role,token);
        var sides=split.ToolFaces.Select(split.Sides).ToArray();
        if(sides.Any(s=>s.Length is 1 or >2))throw CadMessage.Failure("Kernel.SpanSurfaceOnColumnBoundary",$"The {role} surface lies on the boundary of the material column.",Role(role));
        var met=sides.Where(s=>s.Length==2).Select(s=>(A:split.Kind(s[0]),B:split.Kind(s[1]))).Select(k=>k.A<=k.B?k:(A:k.B,B:k.A)).ToArray();
        if(met.Length==0)throw CadMessage.Failure("Kernel.SpanSurfaceMissesProfile",$"The {role} surface does not meet the profile on this branch.",Role(role));
        if(met.Any(k=>k==(Level.Middle,Level.Middle)))
            throw CadMessage.Failure("Kernel.SpanSurfaceMetMoreThanTwice",$"The {role} surface is met more than twice along the extrusion direction over the profile; neither its near nor its far part is determined.",Role(role));
        if(met.Any(k=>k.A==k.B))throw CadMessage.Failure("Kernel.SpanSurfaceFoldsBack",$"The {role} surface folds back along the extrusion direction over the profile.",Role(role));
        bool once=met.Any(k=>k==(Level.Bottom,Level.Top)),twice=met.Any(k=>k!=(Level.Bottom,Level.Top));
        if(once&&twice)throw CadMessage.Failure("Kernel.SpanDirectionTangentToSurface",$"The extrusion direction is tangent to the {role} surface over the profile: it is met once over part of the profile and twice over the rest.",Role(role));
        if(once&&branch==ExtrusionSurfaceBranch.Far)throw CadMessage.Failure("Kernel.SpanSurfaceMetOnceOverProfile",$"The {role} surface is met once over the profile; choose the near branch.",Role(role));
        var wanted=branch==ExtrusionSurfaceBranch.Near?Level.Bottom:Level.Top;
        var chosen=split.ToolFaces.Where((_,i)=>sides[i].Length==2&&(split.Kind(sides[i][0])==wanted||split.Kind(sides[i][1])==wanted)).ToArray();
        return Compound(chosen);
    }
    /// <summary>The pieces of the column below a part that has passed the checks: those at the profile, none of which may reach the far end.</summary>
    /// <remarks>
    /// That every line along the direction meets this region in one piece, from the profile up to the part, is the equality below: the region with a slab
    /// of depth e under the profile, less its copy moved by e along the direction, has the volume e × area. Where a line met the region in more than one
    /// piece (the part folds back), every gap between the pieces would add up to e more.
    /// </remarks>
    private static Shape Below(Column column,Shape part,Vector3d direction,double area,string role,CancellationToken token)
    {
        using var split=new Pieces(column,part,role,token);
        var low=Enumerable.Range(0,split.Solids.Length).Where(i=>split.Kind(i)==Level.Bottom).Select(i=>split.Solids[i]).ToArray();
        if(low.Length==0)throw CadMessage.Failure("Kernel.SpanSurfaceDoesNotSeparate",$"The {role} surface does not separate the profile from the far end of the material column.",Role(role));
        var region=low.Length==1?Clone(low[0]):Compound(low);
        try
        {
            token.ThrowIfCancellationRequested();
            double depth=Math.Sqrt(area)/8;var by=direction*depth;
            using var slab=Extruded(column.Bottom,by*-1);using var extended=region.Fuse(slab);using var moved=extended.Translated(by.X,by.Y,by.Z);using var overlap=extended.Common(moved);
            double whole=Volume(extended),excess=whole-Volume(overlap)-depth*area;
            if(Math.Abs(excess)>Math.Max(1e-6,whole*1e-8))
                throw CadMessage.Failure("Kernel.SpanSurfaceFoldsBackPieces",$"The {role} surface folds back along the extrusion direction over the profile: a line along the direction meets the material up to it in more than one piece ({excess:R} mm³).",Role(role),excess);
            return region;
        }
        catch{region.Dispose();throw;}
    }
    private enum Level{Bottom,Middle,Top}
    /// <summary>The column split by a tool: the pieces, which of them touch the profile or the far end, and the parts of the tool's faces.</summary>
    private sealed class Pieces:IDisposable
    {
        private readonly List<Shape> owned=[];private readonly Shape[][] faces;private readonly Level[] kinds;
        public Shape[] Solids{get;}
        public List<Shape> ToolFaces{get;}
        public Pieces(Column column,Shape tool,string role,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var arguments=new global::OCCT.NCollection_List_TopoDS_Shape();using var tools=new global::OCCT.NCollection_List_TopoDS_Shape();
            using(arguments.Append(column.Solid))using(tools.Append(tool)){}
            using var splitter=new global::OCCT.BRepAlgoAPI_Splitter();splitter.SetArguments(arguments);splitter.SetTools(tools);splitter.SetNonDestructive(true);splitter.SetRunParallel(false);
            splitter.Build();
            if(!splitter.IsDone()||splitter.HasErrors())throw CadMessage.Failure("Kernel.SpanColumnNotSplit",$"The material column could not be split by the {role} surface.",Role(role));
            using var result=splitter.Shape();
            Solids=result.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);owned.AddRange(Solids);
            if(Solids.Length>256)throw CadMessage.Failure("Kernel.SpanColumnTooManyPieces",$"The {role} surface splits the material column into too many pieces.",Role(role));
            List<Shape> Images(Shape shape)
            {
                var images=new List<Shape>();
                foreach(var face in shape.GetFaces())
                {
                    owned.Add(face);
                    using var modified=splitter.Modified(face);
                    if(modified.Size()==0){if(!splitter.IsDeleted(face))images.Add(face);continue;}
                    for(int i=1;i<=modified.Size();i++){var image=modified.Value(i);owned.Add(image);images.Add(image);}
                }
                return images;
            }
            var bottom=Images(column.Bottom);var top=Images(column.Top);ToolFaces=Images(tool);
            faces=Solids.Select(s=>s.GetFaces()).ToArray();foreach(var f in faces)owned.AddRange(f);
            if(faces.Sum(f=>f.Length)>20000||ToolFaces.Count>4096)throw CadMessage.Failure("Kernel.SpanColumnTooManyFaces",$"The {role} surface splits the material column into too many faces.",Role(role));
            if(faces.Any(f=>f.Any(x=>x.Orientation()==global::OCCT.TopAbs_Orientation.TopAbs_INTERNAL)))
                throw CadMessage.Failure("Kernel.SpanSurfaceEndsInsideColumn",$"The {role} surface ends inside the column; it does not cover the whole material profile on this branch.",Role(role));
            kinds=new Level[Solids.Length];
            for(int i=0;i<Solids.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                bool low=faces[i].Any(f=>bottom.Any(b=>b.IsSame(f))),high=faces[i].Any(f=>top.Any(t=>t.IsSame(f)));
                if(low&&high)throw CadMessage.Failure("Kernel.SpanSurfaceMissedByLine",$"The {role} surface does not cover the whole material profile on this branch: a line along the direction misses it.",Role(role));
                kinds[i]=low?Level.Bottom:high?Level.Top:Level.Middle;
            }
        }
        public Level Kind(int piece)=>kinds[piece];
        /// <summary>The pieces on whose boundary a part of the tool lies.</summary>
        public int[] Sides(Shape toolFace)=>Enumerable.Range(0,Solids.Length).Where(i=>faces[i].Any(f=>f.IsSame(toolFace))).ToArray();
        public void Dispose(){foreach(var s in owned)s?.Dispose();}
    }
    /// <summary>The column over the profile with its two caps.</summary>
    private sealed class Column:IDisposable
    {
        private readonly global::OCCT.BRepPrimAPI_MakePrism maker;private readonly global::OCCT.gp_Vec vector;
        public Shape Solid{get;}public Shape Bottom{get;}public Shape Top{get;}
        public Column(Shape profile,Vector3d by)
        {
            vector=new global::OCCT.gp_Vec(by.X,by.Y,by.Z);maker=new global::OCCT.BRepPrimAPI_MakePrism(profile,vector,false,true);
            Solid=maker.Shape();Bottom=maker.FirstShape();Top=maker.LastShape();
        }
        public void Dispose(){Solid.Dispose();Bottom.Dispose();Top.Dispose();maker.Dispose();vector.Dispose();}
    }
    private static Shape Compound(IReadOnlyList<Shape> shapes)
    {
        using var value=new global::OCCT.TopoDS_Compound();using var builder=new global::OCCT.TopoDS_Builder();builder.MakeCompound(value);
        using(var alias=new Shape(value))foreach(var shape in shapes)builder.Add(alias,shape);
        return new Shape(value);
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
