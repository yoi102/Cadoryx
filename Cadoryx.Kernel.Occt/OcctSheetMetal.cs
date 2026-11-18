using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;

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
        if(stored.Geometry.Kind!=BodyKind.Solid)throw new CadValidationException("Sheet metal did not produce one connected solid.");
        var table=recipe.BendTable();
        var summary=string.Join("; ",table.Select(b=>$"#{b.Flange} edge {b.Edge}: {b.AngleDegrees:0.###}°, BA {b.Allowance:0.###}, BD {(double.IsFinite(b.Deduction)?b.Deduction.ToString("0.###"):"—")}"));
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
            [new("SHEETMETAL.BENDS",table.Length==0?"No bends.":summary),
             new("HISTORY.UNSUPPORTED","Sheet metal topology history is not composed; reselect final topology explicitly.")]);
    }

    internal Shape SheetMetalShape(SheetMetalRecipe recipe,CancellationToken token)
    {
        double t=recipe.Thickness,r=recipe.BendRadius;bool ccw=SheetMetalRecipe.SignedArea(recipe.Profile)>0;
        var parts=new List<Shape>();
        try
        {
            using(var plate=Create(new ExtrudeRecipe(new SketchProfile(recipe.Profile),t,RigidTransform3d.Identity),new MemoryAssetStore(),token))parts.Add(plate.Clone());
            double expected=Math.Abs(SheetMetalRecipe.SignedArea(recipe.Profile))*t;
            foreach(var (flange,bend) in recipe.Flanges.Zip(recipe.BendTable()))
            {
                token.ThrowIfCancellationRequested();
                int n=recipe.Profile.Length;var a=recipe.Profile[flange.Edge];var b=recipe.Profile[(flange.Edge+1)%n];
                // Interior is on the left of a→b for a counter-clockwise outline, otherwise on the left of b→a.
                // Insets are measured along the outline direction, so they swap with the edge.
                double start=flange.StartInset,end=flange.EndInset;
                if(!ccw){(a,b)=(b,a);(start,end)=(end,start);}
                double length=recipe.FlangeSpan(flange);
                var frame=new RigidTransform3d(new(a.X,a.Y,0),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.Atan2(b.Y-a.Y,b.X-a.X)))*RigidTransform3d.Translate(start,0,0);
                Shape Framed(Shape s){using(s){using var native=OcctGeometryBridge.ToNative(frame);return s.Transformed(native);}}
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
            var result=parts[0].Clone();
            foreach(var part in parts.Skip(1))
            {
                token.ThrowIfCancellationRequested();
                var fused=result.Fuse(part);result.Dispose();result=fused;
            }
            try
            {
                using(var unify=new global::OCCT.ShapeUpgrade_UnifySameDomain(result,true,true))
                {
                    unify.Build();var unified=unify.Shape();
                    if(!unified.IsNull()){result.Dispose();result=unified;}else unified.Dispose();
                }
                double actual=result.InspectVolumeProperties().Mass;
                if(Math.Abs(actual-expected)>Math.Max(1e-6,expected*1e-6))
                    throw new CadValidationException($"Flanges collide with each other or the base (volume {actual:0.###} vs {expected:0.###} mm³); add reliefs or shorten them.");
                return result;
            }
            catch{result.Dispose();throw;}
        }
        finally{foreach(var part in parts)part.Dispose();}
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
