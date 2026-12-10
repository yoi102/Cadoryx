using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// Sketched bends (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5). Each bend line is bent in a line frame E: x along the line,
/// y toward the side that stays, z along the sketch face's outward normal, the wall at z ∈ [0, T] and its bend region (BA wide) at
/// y ∈ [−BA, 0], placed against the line by the bend position. That region is cut out of the body, which must then fall into the side
/// that stays (it holds the fixed point) and the side that turns; the region is replaced by the plate's section revolved about the bend
/// axis (z = T + R up, z = −R down), and the side that turns is moved back by BA and turned about the same axis, as the flanges of
/// <see cref="SheetMetalShape"/> are. So the material is kept: unfolding the result with the same K-factor lays the region out again as
/// the BA-wide strip it was. Lines are bent from the fixed side out, each later line moving with the side it lies on. Every step checks
/// the cut region and the made bend by their volumes, exact or refused.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private sealed record SketchedBendFace(Shape Face,bool Planar,Vector3d Point,Vector3d Normal,double Area,bool Bend=false);

    private GeometryResult EvaluateSheetMetalSketchedBend(SheetMetalSketchedBendRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        var (bent,thickness)=SketchedBendShape(recipe,source,token);
        using(bent)
        {
            token.ThrowIfCancellationRequested();
            using var stored=OcctGeometryBridge.StoreShape(bent,assets);
            if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.SketchedBendNotOneSolid","The sketched bend did not make one connected solid.");
            string summary=$"{recipe.Lines.Length} line(s), {recipe.AngleDegrees:0.###}° {recipe.Direction}, R {recipe.BendRadius:0.###}, T {thickness:0.###}, "+
                $"K {recipe.KFactor:0.###}, BA {recipe.Allowance(thickness):0.###}, {recipe.Position}";
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                [new("SHEETMETAL.BENDS",summary),new("HISTORY.UNSUPPORTED","Sketched bend topology history is not composed; reselect final topology explicitly.")]);
        }
    }

    /// <summary>The bent body and the sheet thickness measured on the source.</summary>
    internal static (Shape Shape,double Thickness) SketchedBendShape(SheetMetalSketchedBendRecipe recipe,Shape source,CancellationToken token)
    {
        if(Count(source,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
            throw CadMessage.Failure("Kernel.SketchedBendNeedsOneSolid","A sketched bend bends one solid sheet-metal body.");
        var plane=recipe.Plane;var normal=plane.Rotation.Rotate(Vector3d.UnitZ);
        Vector3d World(Point2d p)=>plane.Apply(new(p.X,p.Y,0));
        var fixedPoint=World(recipe.FixedPoint);
        double t;Vector3d outward;
        var faces=SketchedBendFaces(source,token);
        try
        {
            var largest=faces.Where(f=>f.Planar).OrderByDescending(f=>f.Area).FirstOrDefault();
            t=largest is null?double.PositiveInfinity:SketchedBendThickness(faces,largest);
            if(!double.IsFinite(t))throw CadMessage.Failure("Kernel.SketchedBendNoThickness","The body has no sheet thickness: no flat face lies opposite its largest flat face.");
            bool OnPlane(SketchedBendFace f,Vector3d p)=>f.Planar&&Math.Abs(f.Normal.Dot(normal))>1-1e-9&&Math.Abs((p-f.Point).Dot(f.Normal))<=1e-6;
            if(!faces.Any(f=>OnPlane(f,fixedPoint)))
                throw CadMessage.Failure("Kernel.SketchedBendSketchNotOnFace","The bend sketch must lie on a flat face of the sheet-metal body.");
            using(var vertex=SketchedBendVertex(fixedPoint))
            {
                var home=faces.FirstOrDefault(f=>OnPlane(f,fixedPoint)&&SketchedBendDistance(vertex,f.Face)<=1e-6)??
                    throw CadMessage.Failure("Kernel.SketchedBendFixedPointOff","The fixed point is not on the sketch's face; pick it on the side of the wall that stays.");
                outward=home.Normal;
                if(Math.Abs(SketchedBendThickness(faces,home)-t)>1e-6*Math.Max(1,t))
                    throw CadMessage.Failure("Kernel.SketchedBendNotSheetFace","Draw the bend sketch on the top or bottom face of a wall, not on an edge of the sheet.");
            }
            for(int i=0;i<recipe.Lines.Length;i++)
            {
                var line=recipe.Lines[i];var middle=World(new((line.Start.X+line.End.X)/2,(line.Start.Y+line.End.Y)/2));
                using var vertex=SketchedBendVertex(middle);
                if(!faces.Any(f=>OnPlane(f,middle)&&f.Normal.Dot(outward)>0&&SketchedBendDistance(vertex,f.Face)<=1e-6))
                    throw CadMessage.Failure("Kernel.SketchedBendLineOffFace",$"Bend line {i+1} does not lie on a flat face of the body.",i+1);
            }
        }
        finally{foreach(var f in faces)f.Face.Dispose();}

        double angle=recipe.AngleRadians(),r=recipe.BendRadius,ba=recipe.Allowance(t),start=recipe.RegionStart(t);
        if(ba<=1e-6)throw CadMessage.Failure("Kernel.SketchedBendNoAllowance","With radius 0 and K-factor 0 the bend has no region to bend; give it a radius or a K-factor.");
        bool up=recipe.Direction==SheetMetalBendDirection.Up;
        double axisZ=up?t+r:-r,turn=up?-angle:angle;
        var ordered=SheetMetalSketchedBends.Ordered(recipe);
        var moved=Enumerable.Repeat(RigidTransform3d.Identity,ordered.Length).ToArray();
        var fixedProbe=fixedPoint-outward*(t/2);
        Vector3d Probe(int k)
        {
            var line=ordered[k];
            return moved[k].Apply(World(new((line.Start.X+line.End.X)/2,(line.Start.Y+line.End.Y)/2)))-moved[k].Rotation.Rotate(outward)*(t/2);
        }
        var body=source.Clone();
        try
        {
            for(int i=0;i<ordered.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var line=ordered[i];int number=recipe.Lines.IndexOf(line)+1;var current=moved[i];
                Vector3d a=current.Apply(World(line.Start)),b=current.Apply(World(line.End)),n=current.Rotation.Rotate(outward);
                // The side that turns is the one away from the fixed point, as the sketch shows it.
                double length2d=line.Length;var perpendicular=new Vector3d(-(line.End.Y-line.Start.Y)/length2d,(line.End.X-line.Start.X)/length2d,0);
                double side=(recipe.FixedPoint.X-line.Start.X)*perpendicular.X+(recipe.FixedPoint.Y-line.Start.Y)*perpendicular.Y;
                if(Math.Abs(side)<=1e-6)
                    throw CadMessage.Failure("Kernel.SketchedBendFixedSideUnclear",$"The fixed point does not tell which side of bend line {number} stays; pick it on the wall beside the line, on the side that stays.",number);
                if(side>0)perpendicular=perpendicular*-1;
                var w=current.Rotation.Rotate(plane.Rotation.Rotate(perpendicular));var u=n.Cross(w);
                (a,b)=SketchedBendLineAcross(body,a,b,n,number,token);
                double along=(b-a).Dot(u),length=Math.Abs(along);var origin=along>=0?a:b;
                var frame=DatumConstructions.Frame(origin+w*start-n*t,n,u);
                using var nativeFrame=OcctGeometryBridge.ToNative(frame);
                Shape cut;
                using(var slab=SheetBlock(0,-ba,-t,length,ba,3*t))using(var region=slab.Transformed(nativeFrame))cut=body.Cut(region);
                using(cut)
                {
                    double before=body.InspectVolumeProperties().Mass,after=cut.InspectVolumeProperties().Mass,expected=length*ba*t;
                    if(Math.Abs(before-after-expected)>Math.Max(1e-6,expected*1e-6))
                        throw CadMessage.Failure("Kernel.SketchedBendRegionNotFlat",
                            $"The bend region of line {number} ({ba:0.###} mm wide) is not whole, flat sheet: keep it clear of holes, cutouts, edges and existing bends, and let the line meet the wall's edges square.",number,ba);
                    var pieces=cut.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
                    try
                    {
                        if(pieces.Length<2)
                            throw CadMessage.Failure("Kernel.SketchedBendSidesJoined",$"The two sides of bend line {number} are still joined around a hole or through another wall; the line must split its wall in two.",number);
                        int fixedIndex=Array.FindIndex(pieces,p=>SketchedBendInside(p,fixedProbe));
                        if(fixedIndex<0)
                            throw CadMessage.Failure("Kernel.SketchedBendFixedPointInBend",$"The fixed point lies in the bend region of line {number}; pick it farther from the line.",number);
                        var turning=pieces.Where((_,j)=>j!=fixedIndex).ToArray();
                        double nudge=Math.Min(1e-3,t/4);var middle=(a+b)*0.5;
                        if(!SketchedBendInside(pieces[fixedIndex],middle+w*(start-nudge)-n*(t/2))||!turning.Any(p=>SketchedBendInside(p,middle+w*(start+ba+nudge)-n*(t/2))))
                            throw CadMessage.Failure("Kernel.SketchedBendFixedSideUnclear",$"The fixed point does not tell which side of bend line {number} stays; pick it on the wall beside the line, on the side that stays.",number);
                        // In E the turning side lies beyond y = −BA: moved back by BA, it is turned about the bend axis.
                        var bendMotion=RigidTransform3d.Translate(0,0,axisZ)*new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new(1,0,0),turn))*RigidTransform3d.Translate(0,ba,-axisZ);
                        var motion=frame*bendMotion*frame.Inverse();
                        for(int k=i+1;k<ordered.Length;k++)
                        {
                            var probe=Probe(k);
                            if(turning.Any(p=>SketchedBendInside(p,probe)))moved[k]=motion*moved[k];
                            else if(!SketchedBendInside(pieces[fixedIndex],probe))
                                throw CadMessage.Failure("Kernel.SketchedBendLinesTooClose",$"The bend regions of lines {number} and {recipe.Lines.IndexOf(ordered[k])+1} overlap; move the lines apart.",number,recipe.Lines.IndexOf(ordered[k])+1);
                        }
                        double kept=pieces.Sum(p=>p.InspectVolumeProperties().Mass),bendVolume=length*angle*((r+t)*(r+t)-r*r)/2;
                        var result=pieces[fixedIndex].Clone();
                        try
                        {
                            using(var localBend=SheetBend(length,t,axisZ,turn))using(var bend=localBend.Transformed(nativeFrame))
                            {var fused=result.Fuse(bend);result.Dispose();result=fused;}
                            using var nativeMotion=OcctGeometryBridge.ToNative(motion);
                            foreach(var piece in turning)
                            {
                                token.ThrowIfCancellationRequested();
                                using var placed=piece.Transformed(nativeMotion);var fused=result.Fuse(placed);result.Dispose();result=fused;
                            }
                            using(var unify=global::OCCT.Handle_ShapeUpgrade_UnifySameDomain.Create(result,true,true))
                            {
                                unify.Build();var unified=unify.Shape();
                                if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                            }
                            double actual=result.InspectVolumeProperties().Mass,wanted=kept+bendVolume;
                            if(Math.Abs(actual-wanted)>Math.Max(1e-6,wanted*1e-6))
                                throw CadMessage.Failure("Kernel.SketchedBendCollides",
                                    $"The turned side of line {number} runs into the rest of the body (volume {actual:0.###} vs {wanted:0.###} mm³); change the angle, the direction or the fixed side.",number,actual,wanted);
                            if(Count(result,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
                                throw CadMessage.Failure("Kernel.SketchedBendNotOneSolid","The sketched bend did not make one connected solid.");
                        }
                        catch{result.Dispose();throw;}
                        body.Dispose();body=result;
                    }
                    finally{foreach(var piece in pieces)piece.Dispose();}
                }
            }
            if(!body.GetValidationReport(geometryChecks:true,exact:true).IsValid)
                throw CadMessage.Failure("Kernel.SketchedBendInvalidSolid","The sketched bend made an invalid solid.");
            return (body,t);
        }
        catch{body.Dispose();throw;}
    }

    /// <summary>
    /// Checks that the line from <paramref name="a"/> to <paramref name="b"/> lies on a flat face of <paramref name="body"/> looking along
    /// <paramref name="n"/> and runs across it from edge to edge, and gives the part of it on that face. As in SOLIDWORKS the line may be
    /// drawn longer than its wall: past the wall's edges it is cut back to them, unless it runs on into an existing bend. An end inside
    /// the wall is refused.
    /// </summary>
    private static (Vector3d A,Vector3d B) SketchedBendLineAcross(Shape body,Vector3d a,Vector3d b,Vector3d n,int number,CancellationToken token)
    {
        var faces=SketchedBendFaces(body,token);
        try
        {
            var middle=(a+b)*0.5;
            using var center=SketchedBendVertex(middle);
            var face=faces.FirstOrDefault(f=>f.Planar&&f.Normal.Dot(n)>1-1e-9&&Math.Abs((middle-f.Point).Dot(n))<=1e-6&&SketchedBendDistance(center,f.Face)<=1e-6)??
                throw CadMessage.Failure("Kernel.SketchedBendLineOffFace",$"Bend line {number} does not lie on a flat face of the body.",number);
            using var segment=LineEdge(a,b);
            var edges=face.Face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
            try
            {
                bool clipped=false;
                foreach(var end in new[]{a,b})
                {
                    using var vertex=SketchedBendVertex(end);
                    if(SketchedBendDistance(vertex,face.Face)>1e-6)
                    {
                        if(faces.Any(f=>f.Bend&&SketchedBendDistance(segment,f.Face)<=1e-6))
                            throw CadMessage.Failure("Kernel.SketchedBendLineCrossesBend",$"Bend line {number} runs over an existing bend; a bend line stays on one flat wall.",number);
                        clipped=true;
                    }
                    else if(edges.Length==0||edges.Min(e=>SketchedBendDistance(vertex,e))>1e-6)
                        throw CadMessage.Failure("Kernel.SketchedBendLineNotAcross",$"Bend line {number} must cross its wall from edge to edge.",number);
                }
                if(!clipped)return (a,b);
                // The piece of the line on the face that holds its middle; its ends are where it leaves the face.
                using var common=segment.Common(face.Face);
                var pieces=common.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
                try
                {
                    var piece=pieces.FirstOrDefault(p=>SketchedBendDistance(center,p)<=1e-6)??
                        throw CadMessage.Failure("Kernel.SketchedBendLineNotAcross",$"Bend line {number} must cross its wall from edge to edge.",number);
                    var ends=piece.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
                    try
                    {
                        var points=ends.Select(v=>V(v.GetVertexPoint())).ToArray();
                        var direction=(b-a).Normalized();
                        var first=points.MinBy(p=>(p-a).Dot(direction));var last=points.MaxBy(p=>(p-a).Dot(direction));
                        if(points.Length<2||(last-first).Length<=1e-6)
                            throw CadMessage.Failure("Kernel.SketchedBendLineNotAcross",$"Bend line {number} must cross its wall from edge to edge.",number);
                        return (first,last);
                    }
                    finally{foreach(var end in ends)end.Dispose();}
                }
                finally{foreach(var p in pieces)p.Dispose();}
            }
            finally{foreach(var edge in edges)edge.Dispose();}
        }
        finally{foreach(var f in faces)f.Face.Dispose();}
    }

    private static List<SketchedBendFace> SketchedBendFaces(Shape body,CancellationToken token)
    {
        var shapes=body.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);var result=new List<SketchedBendFace>();
        try
        {
            foreach(var shape in shapes)
            {
                token.ThrowIfCancellationRequested();
                bool planar,bend;
                using(var face=global::OCCT.TopoDSFunctions.Face(shape))using(var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true))
                    {var type=surface.GetType();planar=type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane;bend=type is global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder or global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cone;}
                var center=SurfaceModeling.Evaluate(shape,new(0.5,0.5),normalized:true);
                var normal=center.Normal is {} n?V(n).Normalized():Vector3d.Zero;
                result.Add(new(shape,planar,V(center.Point),normal,planar?shape.InspectProperties(MassPropertyKind.Area).Mass:0,bend));
            }
            return result;
        }
        catch{foreach(var shape in shapes)shape.Dispose();throw;}
    }

    /// <summary>The distance from <paramref name="face"/> to the nearest antiparallel flat face that faces it (as Unfold measures it).</summary>
    private static double SketchedBendThickness(List<SketchedBendFace> faces,SketchedBendFace face)
    {
        double best=double.PositiveInfinity;
        foreach(var c in faces)
        {
            if(!c.Planar||c.Normal.Dot(face.Normal)>-1+1e-6)continue;
            double d=(face.Point-c.Point).Dot(face.Normal);
            if(d<=1e-6||d>=best)continue;
            if(Math.Abs(SketchedBendDistance(face.Face,c.Face)-d)<=1e-6*Math.Max(1,d))best=d;
        }
        return best;
    }

    private static double SketchedBendDistance(Shape a,Shape b)
    {
        using var query=new global::OCCT.BRepExtrema_DistShapeShape(a,b);
        return query.IsDone()&&query.NbSolution()>0?query.Value():double.PositiveInfinity;
    }
    private static Shape SketchedBendVertex(Vector3d p)
    {
        using var point=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);using var maker=new global::OCCT.BRepBuilderAPI_MakeVertex(point);return maker.Shape();
    }
    private static bool SketchedBendInside(Shape solid,Vector3d p)
    {
        using var at=new global::OCCT.gp_Pnt(p.X,p.Y,p.Z);using var classifier=new global::OCCT.BRepClass3d_SolidClassifier(solid,at,1e-7);
        return classifier.State()==global::OCCT.TopAbs_State.TopAbs_IN;
    }
}
