using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:IExtrusionLimitResolver
{
    public Task<IReadOnlyList<ExactPlanarLimit>> EnumeratePlanarLimitsAsync(DocumentSnapshot document,IAssetStore assets,CancellationToken token=default)=>
        Run<IReadOnlyList<ExactPlanarLimit>>(()=>
        {
            var result=new List<ExactPlanarLimit>();
            foreach(var body in document.Bodies.Values)
            {
                if(body.Producer is not {} id||!document.Features.TryGetValue(id,out var feature)||feature.IsStale||feature.IsSuppressed)continue;
                using var shape=OcctGeometryBridge.ReadShape(body.Geometry,assets);using var map=TopologySnapshot.Create(shape);
                foreach(var item in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
                {
                    token.ThrowIfCancellationRequested();using var face=map.CopySubshape(item.Selection);
                    if(face.GetFaceSurfaceSnapshot().SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)continue;
                    result.Add(new(new(document.Id,id,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,item.Selection.Index,
                        HistoryShapeKind.Face,HistoryAdapterVersion),feature.Result));
                    if(result.Count>10000)throw CadMessage.Failure("Kernel.ExtrusionLimitFacesTooMany","Limit face inventory is too large; isolate the modeling part.");
                }
            }
            return result;
        },token);
    private GeometryResult EvaluateExtrusion(ExtrudeRecipe recipe,IAssetStore assets,CancellationToken token,Shape? sourceOverride=null)
    {
        var options=recipe.Options!;
        RequireSupportedFiniteSurfaceAuthor(options);
        using var source=sourceOverride?.Clone()??(options.Source is {} input?OcctGeometryBridge.ReadShape(input,assets):null);
        if(source is not null)
        {
            using var map=TopologySnapshot.Create(source);
            if(map.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
                throw CadMessage.Failure("Kernel.ExtrusionSelectOneTarget","Select exactly one solid target for extrusion.");
        }
        if(options.Termination==ExtrusionTermination.FiniteSurface)return options.Operation==ExtrusionOperation.NewBody?
            EvaluateFiniteSurfaceNewBody(recipe,assets,token):EvaluateFiniteSurfaceExtrusion(recipe,source!,assets,token);
        if(options.Side==ExtrusionSide.TwoSides&&(options.Termination!=ExtrusionTermination.Distance||options.BackwardTermination!=ExtrusionTermination.Distance))
            return EvaluateTwoSidedUpTo(recipe,source,assets,token);
        RigidTransform3d? limit=options.LimitPlane;
        if(options.LimitFace is {} selection)
        {
            using var shape=OcctGeometryBridge.ReadShape(options.LimitGeometry!,assets);
            using var map=TopologySnapshot.Create(shape);
            if(!IsTopologySelectionAdapter(selection.AdapterVersion)||selection.Fingerprint!=map.Fingerprint||
                selection.FullTopologyIndex>=map.Topology.Count||map.Topology[selection.FullTopologyIndex].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)
                throw CadMessage.Failure("Kernel.ExtrusionLimitFaceChanged","The selected limit face changed. Reselect it explicitly.");
            using var face=map.CopySubshape(map.Select(selection.FullTopologyIndex));
            var surface=face.GetFaceSurfaceSnapshot();
            if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)throw CadMessage.Failure("Kernel.ExtrusionLimitMustBePlanar","The limit must be a planar face.");
            double Mid(double first,double last)=>double.IsFinite(first)&&double.IsFinite(last)?(first+last)/2:
                throw CadMessage.Failure("Kernel.ExtrusionFaceNoFiniteDomain","The selected face has no finite parameter domain.");
            var evaluated=face.EvaluateFace(Mid(surface.FirstUParameter,surface.LastUParameter),Mid(surface.FirstVParameter,surface.LastVParameter));
            var normal=new Vector3d(evaluated.Normal.X,evaluated.Normal.Y,evaluated.Normal.Z).Normalized();
            limit=new(new(evaluated.Point.X,evaluated.Point.Y,evaluated.Point.Z),NormalRotation(normal));
        }
        var direction=recipe.Placement.Rotation.Rotate(Vector3d.UnitZ)*(options.Side==ExtrusionSide.Negative?-1:1);
        // Up to vertex: the plane through the authored point, normal to the extrusion direction.
        if(options.Termination==ExtrusionTermination.Vertex)limit=new(options.LimitPlane!.Value.Translation,NormalRotation(direction));
        if(options.Termination==ExtrusionTermination.Next)return EvaluateUpToNext(recipe,source!,direction,assets,token);
        double start=0,length=recipe.Distance;
        if(options.Termination==ExtrusionTermination.Distance)
        {
            if(options.Side==ExtrusionSide.Negative)start=-length;
            if(options.Side==ExtrusionSide.Symmetric)start=-length/2;
            if(options.Side==ExtrusionSide.TwoSides){start=-options.Backward;length+=options.Backward;}
        }
        else if(options.Termination==ExtrusionTermination.Through)
        {
            // Bounds only enclose a finite directional cutter; its start remains the authored profile plane.
            var extent=Corners(source!).Select(p=>recipe.Placement.Inverse().Apply(p).Z).ToArray();
            length=options.Side==ExtrusionSide.Negative?Math.Max(0,-extent.Min())+1:
                options.Side==ExtrusionSide.Symmetric?2*Math.Max(Math.Abs(extent.Min()),Math.Abs(extent.Max()))+2:Math.Max(0,extent.Max())+1;
            start=options.Side==ExtrusionSide.Negative?-length:options.Side==ExtrusionSide.Symmetric?-length/2:0;
        }
        else
        {
            var plane=limit!.Value;var normal=plane.Rotation.Rotate(Vector3d.UnitZ);
            if(normal.Dot(direction)<0){plane=new(plane.Translation,plane.Rotation*Quaterniond.FromAxisAngle(new(1,0,0),Math.PI));normal=normal*-1;}
            double dot=normal.Dot(direction);
            if(dot<1e-8)throw CadMessage.Failure("Kernel.ExtrusionDirectionParallelLimit","Extrusion direction is parallel to its limit plane.");
            using var profile=OcctSketchProfileGeometry.CreateFace(recipe.Profile,false);
            using var placement=OcctGeometryBridge.ToNative(recipe.Placement);using var face=profile.Transformed(placement);
            length=Corners(face).Max(p=>(plane.Translation-p).Dot(normal)/dot)+1;
            if(!double.IsFinite(length)||length<=1e-6||length>1_000_000)throw CadMessage.Failure("Kernel.ExtrusionLimitBehindProfile","The limit plane is behind or too far from the profile.");
            if(options.Side==ExtrusionSide.Negative)start=-length;
            limit=plane;
        }
        if(length<=1e-6||length>2_000_000)throw CadMessage.Failure("Kernel.ExtrusionExtentOutOfBounds","Extrusion extent is outside supported bounds.");
        token.ThrowIfCancellationRequested();
        using var tool=Create(new ExtrudeRecipe(recipe.Profile,length,recipe.Placement*RigidTransform3d.Translate(0,0,start)),assets,token);
        Shape? clipped=null;
        try
        {
            if(limit is {} plane)
            {
                using var beyond=BeyondPlane(tool,plane);
                // Prove the entire authored outer profile starts before the plane, including curved boundaries.
                using var profile=OcctSketchProfileGeometry.CreateFace(recipe.Profile,false);
                using var placement=OcctGeometryBridge.ToNative(recipe.Placement);using var face=profile.Transformed(placement);
                using var excluded=face.Common(beyond);
                double area=face.InspectProperties(MassPropertyKind.Area).Mass;
                if(FaceArea(excluded)>Math.Max(1e-8,area*1e-9))
                    throw CadMessage.Failure("Kernel.ExtrusionLimitPrecedesProfile","The limit plane intersects or precedes the starting profile.");
                clipped=tool.Cut(beyond);
            }
            token.ThrowIfCancellationRequested();var effective=clipped??tool;
            using var result=options.Operation switch{ExtrusionOperation.Fuse=>source!.Fuse(effective),ExtrusionOperation.Cut=>source!.Cut(effective),_=>effective.Clone()};
            using var check=TopologySnapshot.Create(result);
            if(check.Topology.All(t=>t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID))throw CadMessage.Failure("Kernel.ExtrusionMustLeaveValidSolid","Extrusion must leave valid solid material.");
            double after=result.InspectVolumeProperties().Mass;
            if(source is not null)
            {
                if(check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.ExtrusionMustLeaveOneTarget","Extrusion must leave exactly one target solid.");
                double before=source.InspectVolumeProperties().Mass;
                double change=options.Operation==ExtrusionOperation.Cut?before-after:after-before;
                if(change<=Math.Max(1e-9,before*1e-12))throw CadMessage.Failure("Kernel.ExtrusionDidNotChangeTarget","Extrusion did not change the target material.");
            }
            if(ExtrusionWithHistory(recipe,source,effective,after,assets,token) is {} traced)return traced;
            using var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:recipe.Profile.RequiresExactRegionInspection);
            if(stored.Geometry.Kind is not (BodyKind.Solid or BodyKind.Compound)||after<=1e-9)
                throw CadMessage.Failure("Kernel.ExtrusionInvalidSolidGeometry","Extrusion did not produce valid solid geometry.");
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),source is null?[]:[new("HISTORY.UNSUPPORTED",
                "Extrusion and target boolean history are not composed; reselect final topology explicitly.")]);
        }
        finally{clipped?.Dispose();}
    }
    /// <summary>
    /// Up to next: sweep a cutter well past the target, then keep only the pieces of
    /// (cutter ∩ target) for Cut, or (cutter − target) for Fuse, that are nearest to the profile.
    /// The kept region therefore ends on the first target boundary it meets, curved or not.
    /// </summary>
    private GeometryResult EvaluateUpToNext(ExtrudeRecipe recipe,Shape source,Vector3d direction,IAssetStore assets,CancellationToken token)
    {
        using var pieces=NextPieces(recipe,source,recipe.Options!.Side==ExtrusionSide.Negative,assets,token);
        return FinishUpTo(recipe,source,pieces,assets,token);
    }
    /// <summary>
    /// Two-sided extrusion where either side stops up to next or up to a vertex: each side is built as its own tool
    /// (a distance or vertex sweep, or the up-to-next pieces), the two tools are united and applied once.
    /// </summary>
    private GeometryResult EvaluateTwoSidedUpTo(ExtrudeRecipe recipe,Shape? source,IAssetStore assets,CancellationToken token)
    {
        var options=recipe.Options!;
        using var forward=SideTool(recipe,source,false,options.Termination,recipe.Distance,options.LimitPlane,assets,token);
        using var backward=SideTool(recipe,source,true,options.BackwardTermination,options.Backward,options.BackwardLimit,assets,token);
        token.ThrowIfCancellationRequested();
        using var tool=forward.Fuse(backward);
        return FinishUpTo(recipe,source,tool,assets,token);
    }
    private Shape SideTool(ExtrudeRecipe recipe,Shape? source,bool negative,ExtrusionTermination termination,double distance,
        RigidTransform3d? vertex,IAssetStore assets,CancellationToken token)
    {
        if(termination==ExtrusionTermination.Next)return NextPieces(recipe,source!,negative,assets,token);
        double length=distance;
        if(termination==ExtrusionTermination.Vertex)
        {
            // The profile plane is normal to the axis, so the plane through the vertex is reached after exactly this length.
            var axis=recipe.Placement.Rotation.Rotate(Vector3d.UnitZ)*(negative?-1:1);
            length=(vertex!.Value.Translation-recipe.Placement.Translation).Dot(axis);
            if(!double.IsFinite(length)||length<=1e-6||length>1_000_000)
                throw negative?CadMessage.Failure("Kernel.BackwardVertexBehindProfile","The backward vertex is behind or too far from the profile."):
                    CadMessage.Failure("Kernel.VertexBehindProfile","The vertex is behind or too far from the profile.");
        }
        return Create(new ExtrudeRecipe(recipe.Profile,length,recipe.Placement*RigidTransform3d.Translate(0,0,negative?-length:0)),assets,token);
    }
    /// <summary>The up-to-next region on one side of the profile, as a compound of the kept solids.</summary>
    private Shape NextPieces(ExtrudeRecipe recipe,Shape source,bool negative,IAssetStore assets,CancellationToken token)
    {
        var options=recipe.Options!;
        var extent=Corners(source).Select(p=>recipe.Placement.Inverse().Apply(p).Z*(negative?-1:1)).ToArray();
        double length=Math.Max(0,extent.Max())+1;
        if(length>2_000_000)throw CadMessage.Failure("Kernel.ExtrusionExtentOutOfBounds","Extrusion extent is outside supported bounds.");
        using var tool=Create(new ExtrudeRecipe(recipe.Profile,length,recipe.Placement*RigidTransform3d.Translate(0,0,negative?-length:0)),assets,token);
        using var profile=OcctSketchProfileGeometry.CreateFace(recipe.Profile,false);
        using var placement=OcctGeometryBridge.ToNative(recipe.Placement);using var face=profile.Transformed(placement);
        using var endPlacement=OcctGeometryBridge.ToNative(recipe.Placement*RigidTransform3d.Translate(0,0,negative?-length:length));
        using var endFace=profile.Transformed(endPlacement);
        using var pieces=options.Operation==ExtrusionOperation.Cut?tool.Common(source):tool.Cut(source);
        var solids=pieces.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        try
        {
            static double Distance(Shape a,Shape b)
            {
                using var query=new global::OCCT.BRepExtrema_DistShapeShape(a,b);
                return query.IsDone()&&query.NbSolution()>0?query.Value():double.PositiveInfinity;
            }
            var measured=solids.Where(x=>x.InspectVolumeProperties().Mass>1e-9).Select(x=>(Solid:x,Distance:Distance(face,x))).ToArray();
            if(measured.Length==0)throw CadMessage.Failure("Kernel.UpToNextNoTargetMaterial","Up to next found no target material in the extrusion direction.");
            double nearest=measured.Min(x=>x.Distance);double tolerance=Math.Max(1e-6,length*1e-9);
            var kept=measured.Where(x=>x.Distance<=nearest+tolerance).Select(x=>x.Solid).ToArray();
            if(options.Operation==ExtrusionOperation.Fuse&&kept.Any(x=>Distance(endFace,x)<=tolerance))
                throw CadMessage.Failure("Kernel.UpToNextNoTargetFace","Up to next found no target face ahead of the profile.");
            token.ThrowIfCancellationRequested();
            using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();
            builder.MakeCompound(compound);foreach(var solid in kept)builder.Add(compound,solid);
            return compound;
        }
        finally{foreach(var solid in solids)solid?.Dispose();}
    }
    private static GeometryResult FinishUpTo(ExtrudeRecipe recipe,Shape? source,Shape tool,IAssetStore assets,CancellationToken token)
    {
        var options=recipe.Options!;token.ThrowIfCancellationRequested();
        using var result=options.Operation switch{ExtrusionOperation.Cut=>source!.Cut(tool),ExtrusionOperation.Fuse=>source!.Fuse(tool),_=>tool.Clone()};
        using var check=TopologySnapshot.Create(result);
        int solids=check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);
        double after=result.InspectVolumeProperties().Mass;
        if(source is null?solids==0||after<=1e-9:solids!=1)throw CadMessage.Failure("Kernel.ExtrusionMustLeaveOneTarget","Extrusion must leave exactly one target solid.");
        if(source is not null)
        {
            double before=source.InspectVolumeProperties().Mass;
            if((options.Operation==ExtrusionOperation.Cut?before-after:after-before)<=Math.Max(1e-9,before*1e-12))
                throw CadMessage.Failure("Kernel.ExtrusionDidNotChangeTarget","Extrusion did not change the target material.");
        }
        if(ExtrusionWithHistory(recipe,source,tool,after,assets,token) is {} traced)return traced;
        using var stored=OcctGeometryBridge.StoreShape(result,assets,adaptiveVolume:recipe.Profile.RequiresExactRegionInspection);
        return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),source is null?[]:[new("HISTORY.UNSUPPORTED",
            "Extrusion and target boolean history are not composed; reselect final topology explicitly.")]);
    }
    /// <summary>
    /// The same fuse or cut with the faces, edges and vertices of the target followed through it. Null when the operation depends on more
    /// than its target, or the native history cannot be proved; the caller then keeps the result without history.
    /// </summary>
    private static GeometryResult? ExtrusionWithHistory(ExtrudeRecipe recipe,Shape? source,Shape tool,double volume,IAssetStore assets,CancellationToken token)
    {
        var options=recipe.Options!;
        if(source is null||options.Operation is not (ExtrusionOperation.Fuse or ExtrusionOperation.Cut)||recipe.AssetInputs.Count()!=1||recipe.Profile.RequiresExactRegionInspection)return null;
        using var map=TopologySnapshot.Create(source);using var toolMap=TopologySnapshot.Create(tool);
        var built=BooleanHistoryModeling.Build(options.Operation==ExtrusionOperation.Fuse?TopologyBooleanOperation.Fuse:TopologyBooleanOperation.Cut,[map,toolMap]);
        if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid||Math.Abs(built.RequireShape().InspectVolumeProperties().Mass-volume)>Math.Max(1e-6,volume*1e-9)){built.Dispose();return null;}
        return FinishTraced(options.Source!,map,built,assets,token,[toolMap]);
    }
    private static Vector3d[] Corners(Shape shape)
    {
        var box=shape.GetBoundingBox();
        return (from x in new[]{box.Minimum.X,box.Maximum.X} from y in new[]{box.Minimum.Y,box.Maximum.Y}
                from z in new[]{box.Minimum.Z,box.Maximum.Z} select new Vector3d(x,y,z)).ToArray();
    }
    private static Shape BeyondPlane(Shape tool,RigidTransform3d plane)
    {
        var points=Corners(tool).Select(plane.Inverse().Apply).ToArray();
        double minX=points.Min(p=>p.X)-1,minY=points.Min(p=>p.Y)-1;
        using var boxMaker=new global::OCCT.BRepPrimAPI_MakeBox(points.Max(p=>p.X)-minX+1,points.Max(p=>p.Y)-minY+1,Math.Max(1,points.Max(p=>p.Z)+1));
        using var box=boxMaker.Shape();
        using var transform=OcctGeometryBridge.ToNative(plane*RigidTransform3d.Translate(minX,minY,0));
        return box.Transformed(transform);
    }
    private static Quaterniond NormalRotation(Vector3d normal)
    {
        if(normal.Z<-1+1e-12)return Quaterniond.FromAxisAngle(new(1,0,0),Math.PI);
        double norm=Math.Sqrt(2*(1+normal.Z));return new(-normal.Y/norm,normal.X/norm,0,(1+normal.Z)/norm);
    }
    private static double FaceArea(Shape shape)
    {
        var faces=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try{return faces.Sum(f=>f.InspectProperties(MassPropertyKind.Area).Mass);}
        finally{foreach(var face in faces)face?.Dispose();}
    }
}
