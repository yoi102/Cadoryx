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
            if(!maker.IsDone())throw CadMessage.Failure("Kernel.BodyScaleFailed","The body could not be scaled.");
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
            if(!common.IsDone())throw CadMessage.Failure("Kernel.BodySplitByPlaneFailed","The body could not be split by this plane.");
            var result=common.Shape();
            if(result.IsNull()){result.Dispose();throw CadMessage.Failure("Kernel.BodySplitByPlaneFailed","The body could not be split by this plane.");}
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
        if(!recipe.Steps.IsEmpty)return EvaluateSteppedDraft(recipe,assets,token);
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
    /// <summary>A stepped draft of one solid with the records of its pieces and joins; null when that solid is not there or the records cannot be read.</summary>
    private static GeometryResult? EvaluateSteppedDraft(SideDraftRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)return null;
        LocalFeatureResult built;
        try{built=MappedHistoryModeling.Build([map],inputs=>OcctWallEdits.SteppedDraftMapped(inputs[0],recipe,token));}
        catch(Exception error) when(error is InvalidOperationException or ArgumentException&&error is not CadValidationException){return null;}
        return FinishTraced(recipe.Source,map,built,assets,token);
    }
    /// <summary>A thickened sheet whose faces are followed to where the native offset and the healing after it leave them; null when that cannot be proved.</summary>
    private static GeometryResult? EvaluateThicken(ThickenRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        var built=MappedHistoryModeling.Build([map],inputs=>OcctWallEdits.ThickenMapped(inputs[0],recipe.Thickness));
        try
        {
            using var accepted=Create(recipe,assets,token);
            if(!SameOffsetResult(built,accepted,token))return null;
            var owned=built;built=null;
            return FinishTraced(recipe.Source,map,owned,assets,token);
        }
        finally{built?.Dispose();}
    }
    /// <summary>A split that leaves material, with the source followed through it; null for an empty side or an unproved history.</summary>
    private static GeometryResult? EvaluateSplit(SplitRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var map=TopologySnapshot.Create(shape);
        if(map.Topology.All(t=>t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID))return null;
        using var space=OcctBodyEdits.HalfSpace(recipe.Plane,recipe.KeepPositive);using var toolMap=TopologySnapshot.Create(space);
        var built=BooleanHistoryModeling.Build(TopologyBooleanOperation.Common,[map,toolMap]);
        try
        {
            if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid)return null;
            using(var kept=TopologySnapshot.Create(built.RequireShape()))
                if(kept.Topology.All(t=>t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID))return null;
            var owned=built;built=null;
            return FinishTraced(recipe.Source,map,owned,assets,token,[toolMap]);
        }
        finally{built?.Dispose();}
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
        using(source){var drafted=SideDraftTraced(source,neutral,angle,out var step);step.Dispose();return drafted;}
    }
    /// <summary>The draft with its native record (BRepOffsetAPI_DraftAngle reports a drafted face as generated).</summary>
    private static Shape SideDraftTraced(Shape source,RigidTransform3d neutral,double angle,out HistoryStep step)
    {
        var (origin,normal)=Plane(neutral);var faces=Faces(source);
        try
        {
            var sides=faces.Where(f=>!IsCap(f,normal)).ToArray();
            if(sides.Length==0)throw CadMessage.Failure("Kernel.DraftNoSideFaces","The body has no side faces to draft.");
            using var at=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);using var n=new global::OCCT.gp_Dir(normal.X,normal.Y,normal.Z);
            using var plane=new global::OCCT.gp_Pln(at,n);
            var draft=new global::OCCT.BRepOffsetAPI_DraftAngle(source);
            try
            {
                foreach(var face in sides)
                {
                    draft.Add(face,n,angle,plane,true);
                    if(!draft.AddDone())throw CadMessage.Failure("Kernel.DraftAngleNotApplicable","This draft angle cannot be applied to every side face; try a smaller angle.");
                }
                draft.Build();
                if(!draft.IsDone())throw CadMessage.Failure("Kernel.DraftBuildFailed","The draft could not be built; try a smaller angle.");
                var drafted=draft.Shape();
                try{step=HistoryStep.Of(draft,source).Owns(draft);return drafted;}
                catch{drafted.Dispose();throw;}
            }
            catch{draft.Dispose();throw;}
        }
        finally{foreach(var f in faces)f.Dispose();}
    }
    /// <summary>The kept side of the plane, as <see cref="OcctBodyEdits.Split"/> keeps it, with the Boolean's record.</summary>
    private static Shape SplitTraced(Shape source,RigidTransform3d plane,bool keepPositive,out HistoryStep step)
    {
        using var space=OcctBodyEdits.HalfSpace(plane,keepPositive);
        var common=new global::OCCT.BRepAlgoAPI_Common(source,space);
        try
        {
            using(var progress=new global::OCCT.Message_ProgressRange())common.Build(progress);
            if(!common.IsDone())throw CadMessage.Failure("Kernel.BodySplitByPlaneFailed","The body could not be split by this plane.");
            var result=common.Shape();
            if(result.IsNull()){result.Dispose();throw CadMessage.Failure("Kernel.BodySplitByPlaneFailed","The body could not be split by this plane.");}
            step=HistoryStep.Of(common,source,space).Owns(common);return result;
        }
        catch{common.Dispose();throw;}
    }

    /// <summary>The body cut at the step heights, every piece drafted about its own plane, and joined again.</summary>
    public static Shape SteppedDraft(Shape source,SideDraftRecipe recipe,CancellationToken token)
    {
        using(source)using(var mapped=SteppedDraftMapped(source,recipe,token))return new Shape(mapped.Shape);
    }
    /// <summary>
    /// The stepped draft with the records of every piece (copy, the cuts at its step heights, its draft) and of the fuses that join them. A side
    /// face runs through every piece, so it has an image in each: it is not followed by itself.
    /// </summary>
    internal static MappedShape SteppedDraftMapped(Shape source,SideDraftRecipe recipe,CancellationToken token)
    {
        {
            var (_,normal)=Plane(recipe.NeutralPlane);
            using(var whole=TopologySnapshot.Create(source))if(whole.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.SteppedDraftNeedsOneSolid","A stepped draft needs one solid.");
            RequirePrismatic(source,normal);
            RigidTransform3d At(double height)=>recipe.NeutralPlane with{Translation=recipe.NeutralPlane.Translation+normal*height};
            var starts=new[]{double.NegativeInfinity}.Concat(recipe.Steps.Select(s=>s.Height)).ToArray();var angles=new[]{recipe.AngleRadians}.Concat(recipe.Steps.Select(s=>s.AngleRadians)).ToArray();
            Shape? result=null;double leaned=0,expected=0;
            var branches=new List<HistoryStep>();var joins=new List<HistoryStep>();
            try
            {
                for(int i=0;i<starts.Length;i++)
                {
                    token.ThrowIfCancellationRequested();double height=i==0?0:starts[i];
                    var copier=new global::OCCT.BRepBuilderAPI_Copy(source);var piece=copier.Shape();var branch=HistoryStep.Of(copier,source).Owns(copier);
                    Shape? drafted=null;
                    try
                    {
                        void Cut(double at,bool above){var cut=SplitTraced(piece,At(at),above,out var step);piece.Dispose();piece=cut;branch=branch.Then(step);}
                        if(i>0)Cut(starts[i],true);if(i+1<starts.Length)Cut(starts[i+1],false);
                        using var solids=new global::OCCT.TopExp_Explorer(piece,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
                        if(!solids.More())throw CadMessage.Failure("Kernel.DraftStepOutsideBody","A draft step lies outside the body.");
                        using var solid=solids.Current();solids.Next();if(solids.More())throw CadMessage.Failure("Kernel.DraftStepSplitsBody","A draft step cuts the body into separate pieces.");
                        double angle=angles[i];var neutral=At(height);
                        if(recipe.Continuous&&Math.Abs(leaned)>1e-12)
                        {
                            if(Math.Abs(angle)<1e-9)throw CadMessage.Failure("Kernel.SteppedDraftUprightAfterLean","A continuous stepped draft cannot go on upright after a lean; give the step a small angle or use ledges.");
                            // The undrafted wall is where this lean would have started: that plane keeps its section.
                            neutral=At(height-leaned/Math.Tan(angle));
                        }
                        if(Math.Abs(angle)<1e-9)drafted=new Shape(solid);
                        else
                        {
                            using var upright=new Shape(solid);drafted=SideDraftTraced(upright,neutral,angle,out var step);branch=branch.Then(step);
                        }
                        if(!NativeBrep.IsValid(drafted))throw CadMessage.Failure("Kernel.DraftStepInvalidPiece","A draft step gives an invalid piece; try smaller angles.");
                        expected+=Volume(drafted);
                        if(i+1<starts.Length)leaned+=(starts[i+1]-height)*Math.Tan(angle);
                        if(result is null)result=new Shape(drafted);
                        else{var fused=NativeHistoryOperations.Boolean(TopologyBooleanOperation.Fuse,result,drafted,out var join);joins.Add(join);result.Dispose();result=fused;}
                    }
                    finally{branches.Add(branch);drafted?.Dispose();piece.Dispose();}
                }
                using var check=TopologySnapshot.Create(result!);
                if(check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1||Math.Abs(Volume(result!)-expected)>Math.Max(1e-6,expected*1e-8))
                    throw CadMessage.Failure("Kernel.DraftStepsNotJoined","The draft steps do not join into one solid; try smaller angles.");
                var history=HistoryStep.Union(branches);branches.Clear();
                foreach(var join in joins)history=history.Then(join);
                joins.Clear();
                var done=history.Map(result!);result=null;return done;
            }
            finally{result?.Dispose();foreach(var step in branches.Concat(joins))step.Dispose();}
        }
    }
    private static double Volume(Shape shape)=>Math.Abs(Cadoryx.NativeOcct.Measurement.NativeVolumeProperties.InspectVolumeProperties(shape).Mass);
    /// <summary>Every side runs along the normal, so that the section is the same at every height between the caps it touches.</summary>
    private static void RequirePrismatic(Shape source,Vector3d normal)
    {
        var faces=Faces(source);
        try
        {
            foreach(var face in faces.Where(f=>!IsCap(f,normal)))
            {
                using var surface=global::OCCT.Handle_BRepAdaptor_Surface.Create(face,true);double u1=surface.FirstUParameter(),u2=surface.LastUParameter(),v1=surface.FirstVParameter(),v2=surface.LastVParameter();
                for(int i=0;i<=8;i++)for(int j=0;j<=2;j++)
                {
                    var n=face.EvaluateFace(u1+(u2-u1)*i/8,v1+(v2-v1)*j/2).Normal;double length=Math.Sqrt(n.X*n.X+n.Y*n.Y+n.Z*n.Z);
                    if(length>0&&Math.Abs(n.X*normal.X+n.Y*normal.Y+n.Z*normal.Z)/length>1e-7)throw CadMessage.Failure("Kernel.SteppedDraftNeedsStraightSides","A stepped draft needs sides that run straight along the pull direction.");
                }
            }
        }
        finally{foreach(var f in faces)f.Dispose();}
    }

    public static Shape ThinWall(Shape source,RigidTransform3d frame,double thickness)
    {
        using(source)
        {
            var (_,normal)=Plane(frame);var faces=Faces(source);
            try
            {
                var caps=faces.Where(f=>IsCap(f,normal)).Cast<Shape>().ToArray();
                if(caps.Length==0)throw CadMessage.Failure("Kernel.ThinWallNoEndFaces","The body has no end faces to open for a thin wall.");
                // The thick-solid algorithm needs the solid itself, not a compound holding it.
                using var solids=new global::OCCT.TopExp_Explorer(source,global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHAPE);
                if(!solids.More())throw CadMessage.Failure("Kernel.ThinWallNeedsSolid","A thin wall needs a solid body.");
                using var solid=solids.Current();
                try{return solid.MakeThickSolid(caps,-thickness);}
                catch(InvalidOperationException){throw CadMessage.Failure("Kernel.ThinWallTooThick","The wall is too thick for this profile; try a thinner wall.");}
            }
            finally{foreach(var f in faces)f.Dispose();}
        }
    }

    public static Shape Thicken(Shape source,double thickness)
    {
        using(source)using(var mapped=ThickenMapped(source,thickness))return new Shape(mapped.Shape);
    }
    internal static MappedShape ThickenMapped(Shape source,double thickness)
    {
        var offset=new global::OCCT.BRepOffset_MakeOffset();var fix=default(global::OCCT.Handle_ShapeFix_Shape);
        try
        {
            // Join-based thickening (sharp edges meet by intersection), then OCCT shape healing.
            offset.Initialize(source,thickness,1e-7,global::OCCT.BRepOffset_Mode.BRepOffset_Skin,false,false,global::OCCT.GeomAbs_JoinType.GeomAbs_Intersection,true,false);
            using(var progress=new global::OCCT.Message_ProgressRange())offset.MakeOffsetShape(progress);
            if(!offset.IsDone())throw CadMessage.Failure("Kernel.ThickenFailed",$"The surface cannot be thickened by {thickness:0.###} mm (OCCT offset error {offset.Error()}).",thickness,offset.Error());
            using var raw=offset.Shape();
            // Thickening leaves tolerance and orientation defects that OCCT's own shape healing repairs.
            fix=global::OCCT.Handle_ShapeFix_Shape.Create(raw);
            fix.SetPrecision(1e-7);fix.SetMaxTolerance(1e-4);
            using(var progress=new global::OCCT.Message_ProgressRange())fix.Perform(progress);
            var healed=fix.Shape();
            if(!NativeBrep.IsValid(healed)){healed.Dispose();throw CadMessage.Failure("Kernel.ThickenSelfIntersects",$"Thickening by {thickness:0.###} mm gives a self-intersecting solid here; try a smaller thickness or the other side.",thickness);}
            var context=fix.Context();
            IReadOnlyList<Shape> Follow(global::OCCT.NCollection_List_TopoDS_Shape list)
            {
                using(list)
                {
                    var result=new List<Shape>();
                    for(int i=1;i<=list.Size();i++){using var member=list.Value(i);result.Add(context.Apply(member));}
                    return result;
                }
            }
            // The sheet itself stays one side of the solid: a face the offset does not report is its own image, unless healing replaced it.
            return new MappedShape(healed,s=>{var changed=Follow(offset.Modified(s));return changed.Count>0?changed:[context.Apply(s)];},s=>Follow(offset.Generated(s))).Owns(context,fix,offset);
        }
        catch{fix?.Dispose();offset.Dispose();throw;}
    }
}
