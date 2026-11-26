using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using System.Collections.Immutable;
using Cadoryx.Kernel.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel:IFaceEditResolver
{
    private static readonly FeatureModelingOptions FaceEditOptions=new(){FuzzyTolerance=1e-7,NonDestructive=true,RepairInputs=false,UnifyResult=true};
    public async Task<Vector3d> InspectPlanarFaceAsync(DocumentSnapshot snapshot,ExactTopologySelection face,IAssetStore assets,CancellationToken token=default)
    {
        if(face.Kind!=HistoryShapeKind.Face)throw CadMessage.Failure("Kernel.FaceEditSelectPlanarFace","Select an exact planar face.");
        await ConfirmAsync(snapshot,face,assets,token).ConfigureAwait(false);
        if(snapshot.Features[face.FeatureId].IsSuppressed)throw CadMessage.Failure("Kernel.FaceEditRestoreSource","Restore the source before choosing its face.");
        return await Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(snapshot.Features[face.FeatureId].Result,assets);using var solid=CopyOffsetSolid(shape,token);
            using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,[face]);var members=shape.GetFaces();
            try{return NativePlanarNormal(ExactFaceMember(shape,members,face.FullTopologyIndex));}finally{foreach(var member in members)member?.Dispose();}
        },token).ConfigureAwait(false);
    }
    public Task ConfirmFaceEditRecipeAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken token=default)
    {
        if(recipe is not (PlanarPushPullRecipe or DefeatureRecipe))throw CadMessage.Failure("Kernel.FaceEditRecipeExpected","Expected a face-edit recipe.");recipe.Validate();
        return Run(()=>
        {
            using var shape=OcctGeometryBridge.ReadShape(FaceFeatureRecipes.Source(recipe),assets);using var accepted=CopyOffsetSolid(shape,token);
            using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,FaceFeatureRecipes.Faces(recipe));var members=shape.GetFaces();
            try
            {
                foreach(var face in FaceFeatureRecipes.Faces(recipe))_=ExactFaceMember(shape,members,face.FullTopologyIndex);
                if(recipe is PlanarPushPullRecipe r)ConfirmPlanarNormal(NativePlanarNormal(ExactFaceMember(shape,members,r.Face.FullTopologyIndex)),r.OutwardNormal);
                return true;
            }
            finally{foreach(var member in members)member?.Dispose();}
        },token);
    }
    private static Shape ExactFaceMember(Shape source,IReadOnlyList<Shape> members,int index)
    {
        var exact=members.Where(face=>NativeTopologyEditing.FindTopologyIndex(source,face)==index).ToArray();
        if(exact.Length!=1)throw CadMessage.Failure("Kernel.FaceNotUniqueNativeMember","Face is not a unique native member of the exact source.");return exact[0];
    }
    private static Vector3d NativePlanarNormal(Shape face)
    {
        var surface=face.GetFaceSurfaceSnapshot();if(surface.SurfaceType!=global::OCCT.GeomAbs_SurfaceType.GeomAbs_Plane)throw CadMessage.Failure("Kernel.PushPullNeedsPlaneFace","Finite planar push/pull requires a plane face; curved surfaces need their own operation.");
        // EvaluateFace applies the face orientation, so this is the solid's outward normal.
        var point=face.EvaluateFace((surface.FirstUParameter+surface.LastUParameter)/2,(surface.FirstVParameter+surface.LastVParameter)/2);
        var normal=new Vector3d(point.Normal.X,point.Normal.Y,point.Normal.Z);normal.Validate();return normal.Normalized();
    }
    private static void ConfirmPlanarNormal(Vector3d actual,Vector3d expected)
    {if((actual-expected).Length>1e-10)throw CadMessage.Failure("Kernel.PlanarFaceNormalDiffers","Planar face normal differs from the reviewed native direction. Reselect explicitly.");}
    private GeometryResult EvaluatePlanarPushPull(PlanarPushPullRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var accepted=CopyOffsetSolid(shape,token);
        using var source=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(source,[recipe.Face]);var members=shape.GetFaces();
        try
        {
            var face=ExactFaceMember(shape,members,recipe.Face.FullTopologyIndex);ConfirmPlanarNormal(NativePlanarNormal(face),recipe.OutwardNormal);
            var d=recipe.OutwardNormal*recipe.Distance;using var vector=new global::OCCT.gp_Vec(d.X,d.Y,d.Z);using var prism=face.Extrude(vector);using var tool=TopologySnapshot.Create(prism);
            var built=BooleanHistoryModeling.Build(recipe.Distance>0?TopologyBooleanOperation.Fuse:TopologyBooleanOperation.Cut,[source,tool]);
            try
            {
                using var valid=CopyOffsetSolid(built.RequireShape(),token);double before=AuthoringMeasure(shape,MassPropertyKind.Volume),after=AuthoringMeasure(valid,MassPropertyKind.Volume);
                using var overlapShape=shape.Common(valid);double overlap=AuthoringMeasure(overlapShape,MassPropertyKind.Volume),epsilon=Math.Max(1e-6,before*1e-7);
                if(recipe.Distance>0?(after-before<=epsilon||Math.Abs(overlap-before)>epsilon):(before-after<=epsilon||Math.Abs(overlap-after)>epsilon))
                    throw CadMessage.Failure("Kernel.PushPullNoChangeOrDisconnected","Face push/pull did not change material in its authored direction or returned disconnected material.");
                using(var unchanged=TopologySnapshot.Create(shape))if(unchanged.Fingerprint!=source.Fingerprint)throw CadMessage.Failure("Kernel.PushPullMutatedSource","Native face push/pull mutated its source representation.");
                return FinishLocal(recipe.Source,source,built,assets,token,[tool]);
            }
            catch{built?.Dispose();throw;}
        }
        finally{foreach(var member in members)member?.Dispose();}
    }
    /// <summary>
    /// Offsets only the selected faces (BRepOffset per-face values, the rest stay at 0) so they move along their own normals; neighbours are
    /// intersected with the moved faces. Works for any surface type. The volume must change in the authored direction.
    /// </summary>
    private GeometryResult EvaluateFaceOffset(FaceOffsetRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        if(recipe.Move is not null)return EvaluateFaceMove(recipe,assets,token);
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var accepted=CopyOffsetSolid(shape,token);
        using var map=TopologySnapshot.Create(shape);ConfirmFaceFeatureMap(map,recipe.Faces);var members=shape.GetFaces();
        try
        {
            using var offset=new global::OCCT.BRepOffset_MakeOffset();
            offset.Initialize(shape,0,1e-7,global::OCCT.BRepOffset_Mode.BRepOffset_Skin,false,false,global::OCCT.GeomAbs_JoinType.GeomAbs_Intersection,false,false);
            foreach(var selection in recipe.Faces)
            {
                using var face=global::OCCT.TopoDSFunctions.Face(ExactFaceMember(shape,members,selection.FullTopologyIndex));
                offset.SetOffsetOnFace(face,recipe.Distance);
            }
            token.ThrowIfCancellationRequested();
            using(var progress=new global::OCCT.Message_ProgressRange())offset.MakeOffsetShape(progress);
            if(!offset.IsDone())throw CadMessage.Failure("Kernel.FaceOffsetFailed",$"The faces cannot be offset by {recipe.Distance:0.###} mm here (OCCT offset error {offset.Error()}); try a smaller distance.",recipe.Distance,offset.Error());
            using var raw=offset.Shape();
            using var valid=CopyOffsetSolid(raw,token);
            double before=AuthoringMeasure(shape,MassPropertyKind.Volume),after=AuthoringMeasure(valid,MassPropertyKind.Volume),epsilon=Math.Max(1e-6,before*1e-7);
            if(recipe.Distance>0?after-before<=epsilon:before-after<=epsilon)
                throw CadMessage.Failure("Kernel.FaceOffsetNoChange","Face offset did not change material in its authored direction.");
            var moved=new CadDiagnostic("FACE.OFFSET",FormattableString.Invariant($"Moved {recipe.Faces.Length} faces by {recipe.Distance:0.###} mm; volume {before:0.###} → {after:0.###} mm³."));
            var traced=OffsetHistoryModeling.Build(map,0,true,[],recipe.Faces.Select(f=>(map.Select(f.FullTopologyIndex),recipe.Distance)).ToArray());
            if(SameOffsetResult(traced,valid,token)&&FinishTraced(recipe.Source,map,traced,assets,token,null,moved) is {} finished)return finished;
            using var stored=OcctGeometryBridge.StoreShape(valid,assets);
            if(stored.Geometry.Kind!=BodyKind.Solid)throw CadMessage.Failure("Kernel.FaceOffsetNotOneSolid","Face offset did not leave one solid.");
            return new(stored.Geometry,GeometryAssetLease.Acquire(stored.Geometry,assets),
                [moved,
                 new("HISTORY.UNSUPPORTED","Face offset topology history is not composed; reselect final topology explicitly.")]);
        }
        finally{foreach(var member in members)member?.Dispose();}
    }
    private GeometryResult EvaluateDefeature(DefeatureRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        using var source=OcctGeometryBridge.ReadShape(recipe.Source,assets);using var accepted=CopyOffsetSolid(source,token);using var map=TopologySnapshot.Create(source);
        ConfirmFaceFeatureMap(map,recipe.Faces);var members=source.GetFaces();
        try
        {
            foreach(var face in recipe.Faces)_=ExactFaceMember(source,members,face.FullTopologyIndex);
            var selections=recipe.Faces.Select(face=>map.Select(face.FullTopologyIndex)).ToArray();
            using var built=DefeatureHistoryModeling.Build(map,selections,FaceEditOptions.UnifyResult);
            if(!built.Diagnostics.AlgorithmDone||!built.Diagnostics.ShapeIsValid)
                throw CadMessage.Failure("Kernel.NativeFaceRemovalIncomplete","Native face removal did not complete: "+built.Diagnostics.Message,built.Diagnostics.Message);
            var removed=recipe.Faces.Select(face=>face.FullTopologyIndex).ToImmutableArray();
            foreach(var index in removed)
            {
                var rows=built.History.Where(row=>row.Source is {} origin&&origin.ArgumentIndex==0&&origin.TopologyIndex==index).ToArray();
                if(rows.Length==0||rows.Any(row=>row.Kind!=LocalFeatureHistoryKind.Deleted||row.Shape is not null||row.ResultTopologyIndex is not null))
                    throw CadMessage.Failure("Kernel.FaceRemovalHistoryUnconfirmed","Native full-subshape history did not confirm removal of every selected face; partial and no-op results are rejected.");
            }
            using var valid=CopyOffsetSolid(built.RequireShape(),token);using var final=TopologySnapshot.Create(valid);
            if(final.Fingerprint==map.Fingerprint)throw CadMessage.Failure("Kernel.FaceRemovalNoChange","Face removal produced no verified geometric change.");
            using(var unchanged=TopologySnapshot.Create(source))if(unchanged.Fingerprint!=map.Fingerprint)throw CadMessage.Failure("Kernel.FaceRemovalMutatedSource","Native face removal mutated its source representation.");
            return FinishLocal(recipe.Source,map,built,assets,token,defeatureEvidence:new(removed));
        }
        finally{foreach(var member in members)member?.Dispose();}
    }
}
