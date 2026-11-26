using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Folded sheet metal and its flat pattern. Each flange is built in an edge frame E
/// (x along the edge, y toward the material, z up): the straight continuation of the plate
/// beyond the edge is rotated about the bend axis, and the bend itself revolves the plate's end face.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateSheetMetal(SheetMetalRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var local=SheetMetalShape(recipe,token);
        token.ThrowIfCancellationRequested();
        using var placement=OcctGeometryBridge.ToNative(recipe.Placement);using var placed=local.Transformed(placement);
        using var stored=OcctGeometryBridge.StoreShape(placed,assets);
        if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.SheetMetalNotOneSolid","Sheet metal did not produce one connected solid.");
        var table=recipe.BendTable();
        var summary=string.Join("; ",table.Select(b=>$"#{b.Flange} edge {b.Edge}: {b.AngleDegrees:0.###}°, BA {b.Allowance:0.###}{(b.IsConical?$" to {b.EndAllowance:0.###}":"")}, BD {(double.IsFinite(b.Deduction)?b.Deduction.ToString("0.###"):"—")}"));
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("SHEETMETAL.BENDS",table.Length==0?"No bends.":summary),
             ..(recipe.Flat&&recipe.Flanges.Any(f=>recipe.Arc(f.Edge) is not null)?new CadDiagnostic[]{new("SHEETMETAL.FLAT",
                 "Flanges on curved edges are flattened as annular strips of width BA + L; formed flanges are not developable, so these strips are approximate.")}:[]),
             new("HISTORY.UNSUPPORTED","Sheet metal topology history is not composed; reselect final topology explicitly.")]);
    }

    internal Shape SheetMetalShape(SheetMetalRecipe recipe,CancellationToken token)
    {
        double t=recipe.Thickness,r=recipe.BendRadius;bool ccw=recipe.OutlineSignedArea>0;
        var parts=new List<Shape>();
        try
        {
            using(var plate=Create(new ExtrudeRecipe(recipe.HasCutouts||recipe.HasArcs?recipe.BaseProfile:new SketchProfile(recipe.Profile),t,RigidTransform3d.Identity),new MemoryAssetStore(),token))parts.Add(plate.Clone());
            double expected=recipe.BaseArea*t;
            foreach(var (flange,bend) in recipe.Flanges.Zip(recipe.BendTable()))
            {
                token.ThrowIfCancellationRequested();
                int n=recipe.Profile.Length;var a=recipe.Profile[flange.Edge];var b=recipe.Profile[(flange.Edge+1)%n];
                // Interior is on the left of a→b for a counter-clockwise outline, otherwise on the left of b→a.
                // Insets are measured along the outline direction, so they swap with the edge.
                double start=flange.StartInset,end=flange.EndInset;
                if(!ccw){(a,b)=(b,a);(start,end)=(end,start);}
                double length=recipe.FlangeSpan(flange);
                if(recipe.CcwArc(flange.Edge) is {} arc){expected+=CurvedFlange(recipe,flange,bend,arc,a,start,parts);continue;}
                var frame=new RigidTransform3d(new(a.X,a.Y,0),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.Atan2(b.Y-a.Y,b.X-a.X)))*RigidTransform3d.Translate(start,0,0);
                Shape Framed(Shape s){using(s){using var native=OcctGeometryBridge.ToNative(frame);return s.Transformed(native);}}
                if(flange.HasRadii){expected+=OwnRadiusFlange(recipe,flange,Framed,parts);continue;}
                if(recipe.Flat)
                {
                    parts.Add(Framed(SheetBox(0,-bend.FlatWidth,length,bend.FlatWidth,t)));
                    expected+=bend.FlatWidth*length*t;continue;
                }
                double angle=flange.AngleDegrees*Math.PI/180;bool up=flange.Direction==SheetMetalBendDirection.Up;
                var axisPoint=new Vector3d(0,0,up?t+r:-r);
                // Up: the outward (−y) side turns toward +z, i.e. a negative rotation about +x.
                var rotation=Quaterniond.FromAxisAngle(new Vector3d(1,0,0),up?-angle:angle);
                var bendTransform=RigidTransform3d.Translate(axisPoint.X,axisPoint.Y,axisPoint.Z)*new RigidTransform3d(Vector3d.Zero,rotation)*
                    RigidTransform3d.Translate(-axisPoint.X,-axisPoint.Y,-axisPoint.Z);
                using(var straight=SheetBox(0,-flange.Length,length,flange.Length,t))
                using(var native=OcctGeometryBridge.ToNative(bendTransform))
                    parts.Add(Framed(straight.Transformed(native)));
                parts.Add(Framed(SheetBend(length,t,axisPoint.Z,up?-angle:angle)));
                expected+=flange.Length*length*t+length*angle*((r+t)*(r+t)-r*r)/2;
            }
            // Corner closures: the first wall runs on past the corner by R + T, the second runs back by R, so they meet at the walls.
            var table=recipe.BendTable();
            foreach(var (first,second) in recipe.ClosedCorners())
            {
                var f1=recipe.Flanges[first];var f2=recipe.Flanges[second];
                var (a1,b1)=recipe.CcwEdge(f1.Edge);var (a2,b2)=recipe.CcwEdge(f2.Edge);
                double span=recipe.EdgeLength(f1.Edge);bool up=f1.Direction==SheetMetalBendDirection.Up;
                Shape At(Point2d a,Point2d b,Shape s)
                {
                    using(s){using var native=OcctGeometryBridge.ToNative(new RigidTransform3d(new(a.X,a.Y,0),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.Atan2(b.Y-a.Y,b.X-a.X))));return s.Transformed(native);}
                }
                double turn=recipe.CornerTurn((first,second));
                if(SheetMetalRecipe.IsRightCorner(turn))
                {
                    if(recipe.Flat)
                    {
                        parts.Add(At(a1,b1,SheetBlock(span,-table[first].FlatWidth,0,r+t,f1.Length,t)));
                        if(r>0)parts.Add(At(a2,b2,SheetBlock(-r,-table[second].FlatWidth,0,r,f2.Length,t)));
                    }
                    else
                    {
                        parts.Add(At(a1,b1,SheetBlock(span,-(r+t),up?t+r:-r-f1.Length,r+t,t,f1.Length)));
                        if(r>0)parts.Add(At(a2,b2,SheetBlock(-r,-(r+t),up?t+r:-r-f2.Length,r,t,f2.Length)));
                    }
                    expected+=((r+t)*f1.Length+r*f2.Length)*t;
                }
                else
                {
                    // Mitre on the corner bisector: at outward offset s a wall runs on by s·tan(turn/2). The flat tabs carry the same
                    // material as a straight strip of the mid-thickness width (R + T/2)·tan(turn/2).
                    double k=Math.Tan(turn/2);
                    if(recipe.Flat)
                    {
                        parts.Add(At(a1,b1,SheetBlock(span,-table[first].FlatWidth,0,(r+t/2)*k,f1.Length,t)));
                        parts.Add(At(a2,b2,SheetBlock(-(r+t/2)*k,-table[second].FlatWidth,0,(r+t/2)*k,f2.Length,t)));
                    }
                    else
                    {
                        parts.Add(At(a1,b1,MitreTab(span,1,r,t,k,up?t+r:-r-f1.Length,f1.Length)));
                        parts.Add(At(a2,b2,MitreTab(0,-1,r,t,k,up?t+r:-r-f2.Length,f2.Length)));
                    }
                    expected+=k*((r+t)*(r+t)-r*r)/2*(f1.Length+f2.Length);
                }
            }
            var result=parts[0].Clone();
            foreach(var part in parts.Skip(1))
            {
                token.ThrowIfCancellationRequested();
                var fused=result.Fuse(part);result.Dispose();result=fused;
            }
            try
            {
                using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                }
                double actual=result.InspectVolumeProperties().Mass;
                if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                    throw CadMessage.Failure("Kernel.FlangesCollide",$"Flanges collide with each other or the base (volume {actual:0.###} vs {expected:0.###} mm³); add reliefs or shorten them.",actual,expected);
                return result;
            }
            catch{result.Dispose();throw;}
        }
        finally{foreach(var part in parts)part.Dispose();}
    }

    /// <summary>
    /// A flange whose bend has its own radii. The plate end face turns about the cone axis, which lies in its plane, so bend and wall are exact; the
    /// bend opens flat into a sector about the apex of its neutral cone. Returns the volume the part adds.
    /// </summary>
    private static double OwnRadiusFlange(SheetMetalRecipe recipe,SheetMetalFlange flange,Func<Shape,Shape> framed,List<Shape> parts)
    {
        double t=recipe.Thickness;var bend=recipe.Bend(flange);double length=bend.Length;
        if(recipe.Flat)
        {
            if(!bend.IsConical){double width=bend.AllowanceAt(0)+flange.Length;parts.Add(framed(SheetBox(0,-width,length,width,t)));return width*length*t;}
            // The outward side is −y, so the wall turns clockwise about an apex on the left and counter-clockwise about one on the right.
            double apex=bend.FlatApex,turn=Math.Abs(bend.FlatTurn);var sense=apex<length/2?-1:1;
            using(var straight=SheetBox(0,-flange.Length,length,flange.Length,t))
            {
                var place=RigidTransform3d.Translate(apex,0,0)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,sense*turn))*RigidTransform3d.Translate(-apex,0,0);
                using var native=OcctGeometryBridge.ToNative(place);parts.Add(framed(straight.Transformed(native)));
            }
            using var plate=SheetBox(0,-1,length,1,t);using var section=YFace(plate,0);
            using var origin=new global::OCCT.gp_Pnt(apex,0,0);using var up=new global::OCCT.gp_Dir(0,0,sense);using var about=new global::OCCT.gp_Ax1(origin,up);
            using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(section,about,turn);parts.Add(framed(revol.Shape()));
            return (bend.FlatArea+flange.Length*length)*t;
        }
        bool upward=flange.Direction==SheetMetalBendDirection.Up;
        // The axis runs at the inner radius above (or below) the plate, rising by the slope of the radius.
        var start=new Vector3d(0,0,upward?t+bend.Start:-bend.Start);
        var axis=new Vector3d(Math.Cos(bend.Tilt),0,(upward?1:-1)*Math.Sin(bend.Tilt));double angle=upward?-bend.Turn:bend.Turn;
        var turned=RigidTransform3d.Translate(start.X,start.Y,start.Z)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(axis,angle))*RigidTransform3d.Translate(-start.X,-start.Y,-start.Z);
        using(var straight=SheetBox(0,-flange.Length,length,flange.Length,t))using(var native=OcctGeometryBridge.ToNative(turned))parts.Add(framed(straight.Transformed(native)));
        using(var plate=SheetBox(0,-1,length,1,t))using(var section=YFace(plate,0))
        {
            using var origin=new global::OCCT.gp_Pnt(start.X,start.Y,start.Z);using var direction=new global::OCCT.gp_Dir(Math.Sign(angle)*axis.X,0,Math.Sign(angle)*axis.Z);
            using var about=new global::OCCT.gp_Ax1(origin,direction);using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(section,about,Math.Abs(angle));parts.Add(framed(revol.Shape()));
        }
        return flange.Length*length*t+bend.Volume;
    }

    private static Shape YFace(Shape solid,double y)
    {
        var faces=solid.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try{return faces.Single(f=>{var box=f.GetBoundingBox();return Math.Abs(box.Maximum.Y-y)<1e-3&&Math.Abs(box.Minimum.Y-y)<1e-3;}).Clone();}
        finally{foreach(var face in faces)face.Dispose();}
    }

    /// <summary>
    /// A flange on a circular edge: the straight flange's cross-section (plate end face, bend and wall, or the flat strip) is revolved
    /// about the vertical axis through the arc centre, so it follows the edge exactly. Returns the volume the part adds.
    /// </summary>
    private static double CurvedFlange(SheetMetalRecipe recipe,SheetMetalFlange flange,SheetMetalBend bend,SheetMetalArc arc,Point2d a,double start,List<Shape> parts)
    {
        double t=recipe.Thickness,r=recipe.BendRadius,rho=arc.Radius;bool convex=arc.Angle>0;
        double sweep=recipe.FlangeSpan(flange)/rho;
        var sections=new List<Shape>();
        try
        {
            if(recipe.Flat){using var strip=SheetBox(0,-bend.FlatWidth,1,bend.FlatWidth,t);sections.Add(EndFace(strip));}
            else
            {
                double angle=flange.AngleDegrees*Math.PI/180;bool up=flange.Direction==SheetMetalBendDirection.Up;
                double axisZ=up?t+r:-r;
                var bendTransform=RigidTransform3d.Translate(0,0,axisZ)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new Vector3d(1,0,0),up?-angle:angle))*
                    RigidTransform3d.Translate(0,0,-axisZ);
                using(var straight=SheetBox(0,-flange.Length,1,flange.Length,t))using(var native=OcctGeometryBridge.ToNative(bendTransform))
                using(var placed=straight.Transformed(native))sections.Add(EndFace(placed));
                using(var bendSolid=SheetBend(1,t,axisZ,up?-angle:angle))sections.Add(EndFace(bendSolid));
            }
            // In the edge frame y points into the material; the section must stay on its side of the arc centre.
            double minY=sections.Min(s=>s.GetBoundingBox().Minimum.Y),maxY=sections.Max(s=>s.GetBoundingBox().Maximum.Y);
            if(convex?rho-maxY<=1e-6:rho+minY<=1e-6)
                throw CadMessage.Failure("Kernel.CurvedFlangePastArcCentre",$"The flange on curved edge {flange.Edge} reaches past the arc centre; use a larger radius or a shorter flange.",flange.Edge);
            double rx=a.X-arc.Center.X,ry=a.Y-arc.Center.Y;var (tx,ty)=convex?(-ry,rx):(ry,-rx);double turn=convex?1:-1;
            var place=RigidTransform3d.Translate(arc.Center.X,arc.Center.Y,0)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(Vector3d.UnitZ,turn*start/rho))*
                RigidTransform3d.Translate(-arc.Center.X,-arc.Center.Y,0)*new RigidTransform3d(new(a.X,a.Y,0),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.Atan2(ty,tx)));
            using var transform=OcctGeometryBridge.ToNative(place);
            using var origin=new global::OCCT.gp_Pnt(arc.Center.X,arc.Center.Y,0);using var direction=new global::OCCT.gp_Dir(0,0,turn);
            using var axis=new global::OCCT.gp_Ax1(origin,direction);
            double volume=0;
            foreach(var section in sections)
            {
                using var placedSection=section.Transformed(transform);
                using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(placedSection,axis,sweep);var solid=revol.Shape();
                volume+=solid.InspectVolumeProperties().Mass;parts.Add(solid);
            }
            return recipe.Flat?recipe.FlatStripArea(flange,bend.FlatWidth)*t:volume;
        }
        finally{foreach(var section in sections)section.Dispose();}
    }

    /// <summary>The planar end face of a unit-length flange piece at x = 0.</summary>
    private static Shape EndFace(Shape solid)
    {
        var faces=solid.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try
        {
            var end=faces.Single(f=>{var box=f.GetBoundingBox();return box.Maximum.X<0.5&&box.Minimum.X>-0.5;});
            return end.Clone();
        }
        finally{foreach(var face in faces)face.Dispose();}
    }

    /// <summary>A mitred wall run-on in the edge frame: from x = <paramref name="x"/> along <paramref name="sense"/>, the wall offsets
    /// y ∈ [−(R+T), −R] reach s·k, cut by the bisector; extruded over the wall height.</summary>
    private static Shape MitreTab(double x,int sense,double r,double t,double k,double z,double height)
    {
        var corners=new[]{(x,-r),(x+sense*r*k,-r),(x+sense*(r+t)*k,-(r+t)),(x,-(r+t))};
        var points=corners.Select(c=>new global::OCCT.gp_Pnt(c.Item1,c.Item2,z)).ToArray();
        try
        {
            using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();foreach(var p in points)polygon.Add(p);polygon.Close();
            using var wire=polygon.Wire();using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);using var face=maker.Face();
            using var vector=new global::OCCT.gp_Vec(0,0,height);using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector);return prism.Shape();
        }
        finally{foreach(var p in points)p.Dispose();}
    }
    private static Shape SheetBlock(double x,double y,double z,double dx,double dy,double dz)
    {
        using var corner=new global::OCCT.gp_Pnt(x,y,z);using var maker=new global::OCCT.BRepPrimAPI_MakeBox(corner,dx,dy,dz);return maker.Shape();
    }
    private static Shape SheetBox(double x,double y,double dx,double dy,double dz)
    {
        using var corner=new global::OCCT.gp_Pnt(x,y,0);using var maker=new global::OCCT.BRepPrimAPI_MakeBox(corner,dx,dy,dz);return maker.Shape();
    }

    /// <summary>Revolves the plate end face (y = 0, x ∈ [0,length], z ∈ [0,t]) about the bend axis parallel to x.</summary>
    private static Shape SheetBend(double length,double t,double axisZ,double angle)
    {
        using var p1=new global::OCCT.gp_Pnt(0,0,0);using var p2=new global::OCCT.gp_Pnt(length,0,0);
        using var p3=new global::OCCT.gp_Pnt(length,0,t);using var p4=new global::OCCT.gp_Pnt(0,0,t);
        using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon(p1,p2,p3,p4,true);using var wire=polygon.Wire();
        using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);using var face=faceMaker.Face();
        using var origin=new global::OCCT.gp_Pnt(0,0,axisZ);using var direction=new global::OCCT.gp_Dir(angle<0?-1:1,0,0);
        using var axis=new global::OCCT.gp_Ax1(origin,direction);
        using var revol=new global::OCCT.BRepPrimAPI_MakeRevol(face,axis,Math.Abs(angle));return revol.Shape();
    }
}
