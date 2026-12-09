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
/// Slots and tapered pilots (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2). Each is one exact cutter in the hole's frame (planes,
/// cylinders and cones only), cut from the body and proved by the volume it removed against the cutter's own overlap with the body. No
/// topology history is composed for them (HISTORY.UNSUPPORTED): faces of the result are picked again after an upstream change.
/// </summary>
public sealed partial class OcctGeometryKernel
{
    private static bool IsShapedHole(HoleRecipe recipe)=>recipe.IsSlot||recipe.Thread?.Tapered==true;
    private GeometryResult EvaluateShapedHole(HoleRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        recipe.Validate();
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        if(source.GetTopologySummary().UniqueCounts.SolidCount!=1)throw CadMessage.Failure("Kernel.HoleNeedsOneSolid","A hole requires exactly one solid target.");
        // The hole's local frame: the entry plane is z = 0, the hole goes towards -Z, a slot lies along X.
        var entry=recipe.Frame.Apply(new(recipe.Position.X,recipe.Position.Y,0));
        var frame=new RigidTransform3d(entry,recipe.Frame.Rotation*Quaterniond.FromAxisAngle(new(0,0,1),recipe.SlotAngle));
        double depth=recipe.Depth;
        if(recipe.Through)
        {
            // Bounds only enclose the cutter; they are no measured depth.
            using var inverse=OcctGeometryBridge.ToNative(frame.Inverse());using var local=source.Transformed(inverse);
            depth=Math.Max(0,-local.GetBoundingBox().Minimum.Z)+1;
        }
        token.ThrowIfCancellationRequested();
        double r=recipe.Diameter/2,c=recipe.IsSlot?(recipe.SlotLength-recipe.Diameter)/2:0;
        var parts=new List<Shape>();
        try
        {
            if(recipe.Thread?.Tapered==true)
            {
                double bottom=r-depth*HoleStandardRules.TaperPerLength/2;
                if(bottom<=1e-3)throw CadMessage.Failure("Kernel.TaperedPilotCloses","The tapered pilot closes inside the part; make it shallower or the part thinner.");
                using var coneMaker=new global::OCCT.BRepPrimAPI_MakeCone(bottom,r,depth);using var cone=coneMaker.Shape();
                parts.Add(Placed(cone,new(new(0,0,-depth),Quaterniond.Identity)));
            }
            else parts.Add(Stadium(c,r,-depth,0));
            if(recipe.Head==HoleHead.Counterbore)parts.Add(Stadium(c,recipe.HeadDiameter/2,-recipe.HeadDepth,0));
            else if(recipe.Head==HoleHead.Countersink)parts.AddRange(CountersunkStadium(c,recipe.HeadDiameter/2,r,recipe.RecessDepth));
            token.ThrowIfCancellationRequested();
            using var localCutter=Fused(parts);
            using var transform=OcctGeometryBridge.ToNative(frame);using var cutter=localCutter.Transformed(transform);
            using var cut=source.Cut(cutter);
            token.ThrowIfCancellationRequested();
            if(cut.GetTopologySummary().UniqueCounts.SolidCount!=1)throw CadMessage.Failure("Kernel.HoleMustLeaveExactlyOneSolid","A hole must leave exactly one solid.");
            if(!cut.GetValidationReport(geometryChecks:true,exact:true).IsValid)
                throw CadMessage.Failure("Kernel.ShapedHoleInvalid","The slot or tapered hole produced invalid geometry.");
            double before=Math.Abs(source.InspectVolumeProperties().Mass),after=Math.Abs(cut.InspectVolumeProperties().Mass);
            using var common=source.Common(cutter);double expected=Math.Abs(common.InspectVolumeProperties().Mass);
            if(!double.IsFinite(after)||after<=1e-9||expected<=1e-9||before-after<=Math.Max(1e-9,before*1e-12))
                throw CadMessage.Failure("Kernel.HoleRemovedNothing","Hole did not remove material or destroyed its target.");
            if(Math.Abs(before-after-expected)>Math.Max(1e-6,expected*1e-7))
                throw CadMessage.Failure("Kernel.NativeHoleDiffers","Native hole removal differs from the authored entry, direction or depth.");
            using var stored=OcctGeometryBridge.StoreShape(cut,assets);
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),[new("HISTORY.UNSUPPORTED",
                "A slot or tapered hole is cut as one exact solid. No original-to-final topology map is composed; select final topology explicitly.")]);
        }
        finally{foreach(var part in parts)part.Dispose();}
    }

    private static Shape Placed(Shape shape,RigidTransform3d at){using var transform=OcctGeometryBridge.ToNative(at);return shape.Transformed(transform);}
    private static Shape Fused(List<Shape> parts)
    {
        var result=parts[0].Clone();
        foreach(var part in parts.Skip(1)){var next=result.Fuse(part);result.Dispose();result=next;}
        return result;
    }

    /// <summary>A straight slot's prism between <paramref name="bottom"/> and <paramref name="top"/>: its round ends centred at ±c on X.</summary>
    private static Shape Stadium(double c,double radius,double bottom,double top)
    {
        double height=top-bottom;
        if(c<=0)
        {
            using var cylinderMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(radius,height);using var cylinder=cylinderMaker.Shape();
            return Placed(cylinder,new(new(0,0,bottom),Quaterniond.Identity));
        }
        var edges=new List<Shape>();
        try
        {
            using(var a=new global::OCCT.gp_Pnt(-c,-radius,bottom))using(var b=new global::OCCT.gp_Pnt(c,-radius,bottom))edges.Add(Segment(a,b));
            edges.Add(HalfCircle(c,radius,bottom,new(0,-1,0)));
            using(var a=new global::OCCT.gp_Pnt(c,radius,bottom))using(var b=new global::OCCT.gp_Pnt(-c,radius,bottom))edges.Add(Segment(a,b));
            edges.Add(HalfCircle(-c,radius,bottom,new(0,1,0)));
            using var wireMaker=new global::OCCT.BRepBuilderAPI_MakeWire();
            foreach(var edge in edges){using var native=global::OCCT.TopoDSFunctions.Edge(edge);wireMaker.Add(native);}
            if(!wireMaker.IsDone())throw CadMessage.Failure("Kernel.SlotOutlineNotClosed","The slot outline could not be closed.");
            using var wire=wireMaker.Wire();using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
            if(!faceMaker.IsDone())throw CadMessage.Failure("Kernel.SlotOutlineNotClosed","The slot outline could not be closed.");
            using var face=faceMaker.Face();using var vector=new global::OCCT.gp_Vec(0,0,height);
            using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector,false,true);return prism.Shape();
        }
        finally{foreach(var edge in edges)edge.Dispose();}
    }
    private static Shape Segment(global::OCCT.gp_Pnt a,global::OCCT.gp_Pnt b)
    {
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(a,b);
        if(!maker.IsDone())throw CadMessage.Failure("Kernel.SlotOutlineNotClosed","The slot outline could not be closed.");
        return maker.Edge();
    }
    /// <summary>The half circle round the end at x = <paramref name="x"/>, from the side <paramref name="from"/> points to, counter-clockwise.</summary>
    private static Shape HalfCircle(double x,double radius,double z,Vector3d from)
    {
        using var center=new global::OCCT.gp_Pnt(x,0,z);using var axis=new global::OCCT.gp_Dir(0,0,1);using var start=new global::OCCT.gp_Dir(from.X,from.Y,from.Z);
        using var frame=new global::OCCT.gp_Ax2(center,axis,start);using var circle=new global::OCCT.gp_Circ(frame,radius);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeEdge(circle,0,Math.PI);
        if(!maker.IsDone())throw CadMessage.Failure("Kernel.SlotOutlineNotClosed","The slot outline could not be closed.");
        return maker.Edge();
    }
    /// <summary>
    /// A countersunk slot's recess from <paramref name="outer"/> at z = 0 to <paramref name="inner"/> at z = -depth: a cone at each end and
    /// the two planes of the V between them.
    /// </summary>
    private static IEnumerable<Shape> CountersunkStadium(double c,double outer,double inner,double depth)
    {
        foreach(double x in new[]{-c,c})
        {
            using var coneMaker=new global::OCCT.BRepPrimAPI_MakeCone(inner,outer,depth);using var cone=coneMaker.Shape();
            yield return Placed(cone,new(new(x,0,-depth),Quaterniond.Identity));
        }
        if(c<=0)yield break;
        using var polygon=new global::OCCT.BRepBuilderAPI_MakePolygon();
        foreach(var (y,z) in new[]{(-outer,0.0),(-inner,-depth),(inner,-depth),(outer,0.0)}){using var p=new global::OCCT.gp_Pnt(-c,y,z);polygon.Add(p);}
        polygon.Close();using var wire=polygon.Wire();using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(wire,true);
        if(!faceMaker.IsDone())throw CadMessage.Failure("Kernel.SlotOutlineNotClosed","The slot outline could not be closed.");
        using var face=faceMaker.Face();using var vector=new global::OCCT.gp_Vec(2*c,0,0);
        using var prism=new global::OCCT.BRepPrimAPI_MakePrism(face,vector,false,true);yield return prism.Shape();
    }
}
