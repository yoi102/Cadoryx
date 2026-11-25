using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;

namespace Cadoryx.Kernel.Occt;

/// <summary>Native evaluation of the whole-body edits: uniform scale and splitting by a plane.</summary>
internal static class OcctBodyEdits
{
    public static Shape Scale(Shape source,double factor,Vector3d center)
    {
        using(source)
        {
            using var point=new global::OCCT.gp_Pnt(center.X,center.Y,center.Z);
            using var transform=new global::OCCT.gp_Trsf();transform.SetScale(point,factor);
            // A scale cannot live in a location: copy the geometry.
            using var maker=new global::OCCT.BRepBuilderAPI_Transform(source,transform,true,false);
            if(!maker.IsDone())throw new CadValidationException("The body could not be scaled.");
            return maker.Shape();
        }
    }

    /// <summary>The kept side of the plane, as an unbounded half space.</summary>
    internal static Shape HalfSpace(RigidTransform3d plane,bool keepPositive)
    {
        var origin=plane.Translation;var normal=plane.Rotation.Rotate(Vector3d.UnitZ).Normalized();
        using var at=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);
        using var direction=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
        using var surface=new global::OCCT.gp_Pln(at,direction);
        using var faceMaker=new global::OCCT.BRepBuilderAPI_MakeFace(surface);
        using var face=faceMaker.Face();
        var side=origin+normal*(keepPositive?1:-1);
        using var reference=new global::OCCT.gp_Pnt(side.X,side.Y,side.Z);
        using var half=new global::OCCT.BRepPrimAPI_MakeHalfSpace(face,reference);
        using var solid=half.Solid();return new Shape(solid);
    }
    public static Shape Split(Shape source,RigidTransform3d plane,bool keepPositive)
    {
        using(source)
        {
            using var space=HalfSpace(plane,keepPositive);
            using var common=new global::OCCT.BRepAlgoAPI_Common(source,space);
            using var progress=new global::OCCT.Message_ProgressRange();
            common.Build(progress);
            if(!common.IsDone())throw new CadValidationException("The body could not be split by this plane.");
            var result=common.Shape();
            if(result.IsNull()){result.Dispose();throw new CadValidationException("The body could not be split by this plane.");}
            // A side with no material (the plane misses the body, after an upstream change say) is an empty result, as other
            // features give, so recompute goes on; the Split command itself refuses a plane that does not cut. Sheets split too.
            return result;
        }
    }
}

public sealed partial class OcctGeometryKernel
{
    /// <summary>Scaling copies every face, edge and vertex one to one; null when that cannot be proved after storage.</summary>
    private static GeometryResult? EvaluateScale(ScaleRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        using var point=new global::OCCT.gp_Pnt(recipe.Center.X,recipe.Center.Y,recipe.Center.Z);
        using var transform=new global::OCCT.gp_Trsf();transform.SetScale(point,recipe.Factor);
        return FinishTraced(recipe.Source,map,ShapeHistoryModeling.Transform(map,transform),assets,token);
    }
    /// <summary>A rigid move keeps every face, edge and vertex one to one.</summary>
    private static GeometryResult? EvaluateMove(TransformRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        using var transform=OcctGeometryBridge.ToNative(recipe.Transform);
        return FinishTraced(recipe.Source,map,ShapeHistoryModeling.Transform(map,transform),assets,token);
    }
    /// <summary>The thin wall of one solid, traced like a shell opened at its caps; null when it is not that solid or cannot be proved.</summary>
    private static GeometryResult? EvaluateThinWall(ThinWallRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        using var accepted=Create(recipe,assets,token);using var map=TopologySnapshot.Create(shape);
        if(map.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)return null;
        var traced=OffsetHistoryModeling.Build(map,-recipe.Thickness,false,OcctWallEdits.Caps(map,recipe.Plane,true),[]);
        return SameOffsetResult(traced,accepted,token)?FinishTraced(recipe.Source,map,traced,assets,token):null;
    }
    /// <summary>The drafted sides of one solid with the native draft history; null when it differs from the accepted draft or cannot be proved.</summary>
    private static GeometryResult? EvaluateSideDraft(SideDraftRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        if(shape.ShapeType()!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)return null;
        using var accepted=Create(recipe,assets,token);using var map=TopologySnapshot.Create(shape);
        var origin=recipe.NeutralPlane.Translation;var normal=recipe.NeutralPlane.Rotation.Rotate(Vector3d.UnitZ).Normalized();
        var sides=OcctWallEdits.Caps(map,recipe.NeutralPlane,false);
        if(sides.Length is 0 or >256)return null;
        LocalFeatureResult built;
        try
        {
            built=FaceDraftRecipe.Create(map,sides.Select(face=>new FaceDraftProgram(face,recipe.AngleRadians,new(normal.X,normal.Y,normal.Z),
                new(origin.X,origin.Y,origin.Z),new(normal.X,normal.Y,normal.Z),DraftPropagation.SelectedFaceOnly))).Build(map);
        }
        catch(InvalidOperationException){return null;}
        return SameOffsetResult(built,accepted,token)?FinishTraced(recipe.Source,map,built,assets,token):null;
    }
    /// <summary>A split that leaves material, with the source followed through it; null for an empty side or an unproved history.</summary>
    private static GeometryResult? EvaluateSplit(SplitRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Topology.All(t=>t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID))return null;
        using var space=OcctBodyEdits.HalfSpace(recipe.Plane,recipe.KeepPositive);using var toolMap=TopologySnapshot.Create(space);
        var built=BooleanHistoryModeling.Build(TopologyBooleanOperation.Common,[map,toolMap]);
        if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid){built.Dispose();return null;}
        using(var kept=TopologySnapshot.Create(built.RequireShape()))
            if(kept.Topology.All(t=>t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)){built.Dispose();return null;}
        return FinishTraced(recipe.Source,map,built,assets,token,[toolMap]);
    }
}

/// <summary>Side draft, thin wall and thicken: the extrusion options and surface thickening of other CAD applications.</summary>
internal static class OcctWallEdits
{
    private static (Vector3d Origin,Vector3d Normal) Plane(RigidTransform3d frame)=>(frame.Translation,frame.Rotation.Rotate(Vector3d.UnitZ).Normalized());
    // A cap is a planar face parallel to the plane; every other face of an extrusion is a side.
    private static bool IsCap(global::OCCT.TopoDS_Face face,Vector3d normal)
    {
        var surface=face.GetFaceSurfaceSnapshot();
        if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)return false;
        static double Mid(double a,double b)=>double.IsFinite(a)&&double.IsFinite(b)?(a+b)/2:0;
        var n=face.EvaluateFace(Mid(surface.FirstUParameter,surface.LastUParameter),Mid(surface.FirstVParameter,surface.LastVParameter)).Normal;
        double length=Math.Sqrt(n.X*n.X+n.Y*n.Y+n.Z*n.Z);
        return length>0&&Math.Abs(Math.Abs((n.X*normal.X+n.Y*normal.Y+n.Z*normal.Z)/length)-1)<1e-9;
    }
    private static List<global::OCCT.TopoDS_Face> Faces(Shape shape)
    {
        var faces=new List<global::OCCT.TopoDS_Face>();
        using var explorer=new global::OCCT.TopExp_Explorer(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
        for(;explorer.More();explorer.Next()){using var current=explorer.Current();faces.Add(global::OCCT.TopoDSFunctions.Face(current));}
        return faces;
    }

    /// <summary>The planar faces parallel to the plane, or every other face.</summary>
    internal static TopologySelection[] Caps(TopologySnapshot map,RigidTransform3d frame,bool caps)
    {
        var (_,normal)=Plane(frame);
        return map.Topology.Where(t=>
        {
            if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;
            using var member=map.CopySubshape(t.Selection);using var face=global::OCCT.TopoDSFunctions.Face(member);return IsCap(face,normal)==caps;
        }).Select(t=>t.Selection).ToArray();
    }
    public static Shape SideDraft(Shape source,RigidTransform3d neutral,double angle)
    {
        using(source)
        {
            var (origin,normal)=Plane(neutral);var faces=Faces(source);
            try
            {
                var sides=faces.Where(f=>!IsCap(f,normal)).ToArray();
                if(sides.Length==0)throw new CadValidationException("The body has no side faces to draft.");
                using var at=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);using var n=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
                using var plane=new global::OCCT.gp_Pln(at,n);
                using var draft=new global::OCCT.BRepOffsetAPI_DraftAngle(source);
                foreach(var face in sides)
                {
                    draft.Add(face,n,angle,plane,true);
                    if(!draft.AddDone())throw new CadValidationException("This draft angle cannot be applied to every side face; try a smaller angle.");
                }
                draft.Build();
                if(!draft.IsDone())throw new CadValidationException("The draft could not be built; try a smaller angle.");
                return draft.Shape();
            }
            finally{foreach(var f in faces)f.Dispose();}
        }
    }

    public static Shape ThinWall(Shape source,RigidTransform3d frame,double thickness)
    {
        using(source)
        {
            var (_,normal)=Plane(frame);var faces=Faces(source);
            try
            {
                var caps=faces.Where(f=>IsCap(f,normal)).Cast<Shape>().ToArray();
                if(caps.Length==0)throw new CadValidationException("The body has no end faces to open for a thin wall.");
                // The thick-solid algorithm needs the solid itself, not a compound holding it.
                using var solids=new global::OCCT.TopExp_Explorer(source,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
                if(!solids.More())throw new CadValidationException("A thin wall needs a solid body.");
                using var solid=solids.Current();
                try{return solid.MakeThickSolid(caps,-thickness);}
                catch(InvalidOperationException){throw new CadValidationException("The wall is too thick for this profile; try a thinner wall.");}
            }
            finally{foreach(var f in faces)f.Dispose();}
        }
    }

    public static Shape Thicken(Shape source,double thickness)
    {
        using(source)
        {
            // Join-based thickening (sharp edges meet by intersection), then OCCT shape healing.
            using var offset=new global::OCCT.BRepOffset_MakeOffset();
            offset.Initialize(source,thickness,1e-7,global::OCCT.BRepOffset_Mode.BRepOffset_Skin,false,false,global::OCCT.GeomAbs_JoinType.GeomAbs_Intersection,true,false);
            using(var progress=new global::OCCT.Message_ProgressRange())offset.MakeOffsetShape(progress);
            if(!offset.IsDone())throw new CadValidationException($"The surface cannot be thickened by {thickness:0.###} mm (OCCT offset error {offset.Error()}).");
            using var raw=offset.Shape();
            // Thickening leaves tolerance and orientation defects that OCCT's own shape healing repairs.
            using var fix=global::OCCT.Handle_ShapeFix_Shape.Create(raw);
            fix.SetPrecision(1e-7);fix.SetMaxTolerance(1e-4);
            using(var progress=new global::OCCT.Message_ProgressRange())fix.Perform(progress);
            var healed=fix.Shape();
            if(!NativeBrep.IsValid(healed)){healed.Dispose();throw new CadValidationException($"Thickening by {thickness:0.###} mm gives a self-intersecting solid here; try a smaller thickness or the other side.");}
            return healed;
        }
    }
}
