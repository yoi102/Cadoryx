using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
namespace Cadoryx.Kernel.Occt;

public sealed partial class OcctGeometryKernel
{
    private GeometryResult EvaluateHole(HoleRecipe recipe,IAssetStore assets,CancellationToken token)
    {
        if(!recipe.AdditionalPositions.IsDefaultOrEmpty)
        {
            var current=recipe.Source;
            var owned=new List<GeometryResult>();
            try
            {
                foreach(var pos in recipe.AllPositions)
                {
                    token.ThrowIfCancellationRequested();
                    var single=recipe with{Source=current,Position=pos,AdditionalPositions=[]};
                    var step=EvaluateHole(single,assets,token);
                    owned.Add(step);
                    current=step.Geometry;
                }
                var final=owned[^1];
                int nativeStages=owned.Count*(recipe.Head==HoleHead.Plain?1:2);
                return FinishComposedDrilling(final,owned.Select(o=>o.TopologyHistory).ToArray(),assets,token,nativeStages);
            }
            finally{foreach(var item in owned)item.Dispose();}
        }
        if(recipe.Thread?.Representation==ThreadHoleRepresentation.Modeled)
            return threadExecutor is {} executor?executor.EvaluateAsync(recipe,assets,token).GetAwaiter().GetResult():EvaluateModeledThreadHole(recipe,assets,token);
        // 2026-12-09: a slot or a tapered pilot is one exact cutter (OcctShapedHoles.cs).
        if(IsShapedHole(recipe))return EvaluateShapedHole(recipe,assets,token);
        using var shape=OcctGeometryBridge.ReadShape(recipe.Source,assets);
        using var source=TopologySnapshot.Create(shape);
        if(source.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)
            throw CadMessage.Failure("Kernel.HoleNeedsOneSolid","A hole requires exactly one solid target.");
        var point=recipe.Frame.Apply(new(recipe.Position.X,recipe.Position.Y,0));
        var direction=recipe.Frame.Rotation.Rotate(new(0,0,-1));
        var drillingRotation=recipe.Frame.Rotation*Quaterniond.FromAxisAngle(new(1,0,0),Math.PI);
        LocalFeatureResult Drill(TopologySnapshot target,double radius,bool through,double depth)
        {
            token.ThrowIfCancellationRequested();
            var operation=LocalFeatures.Hole(target,new(through?LocalHoleMode.ThroughAll:LocalHoleMode.Blind,
                new(point.X,point.Y,point.Z),new(direction.X,direction.Y,direction.Z),radius,Last:depth));
            try
            {
                if(!operation.Diagnostics.AlgorithmDone)throw CadMessage.Failure("Kernel.HoleIncomplete","Hole did not complete. Check entry, direction and blind depth.");
                var result=operation.RequireShape();
                using var check=TopologySnapshot.Create(result);
                if(check.Topology.Count(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)!=1)throw CadMessage.Failure("Kernel.HoleMustLeaveExactlyOneSolid","A hole must leave exactly one solid.");
                using var targetShape=target.CopyShape();
                double before=targetShape.InspectVolumeProperties().Mass,after=result.InspectVolumeProperties().Mass;
                if(!double.IsFinite(after)||after<=1e-9||before-after<=Math.Max(1e-9,before*1e-12))
                    throw CadMessage.Failure("Kernel.HoleRemovedNothing","Hole did not remove material or destroyed its target.");
                // Native through modes can cut the full axis even behind the origin. Independently prove
                // the actual removed volume equals a finite cutter in the authored drilling direction.
                // Bounds only enclose this cutter; they never infer blind depth, bottom faces or identity.
                double height=depth;
                if(through)
                {
                    var box=targetShape.GetBoundingBox();height=1;
                    foreach(double x in new[]{box.Minimum.X,box.Maximum.X})foreach(double y in new[]{box.Minimum.Y,box.Maximum.Y})foreach(double z in new[]{box.Minimum.Z,box.Maximum.Z})
                        height=Math.Max(height,(new Vector3d(x,y,z)-point).Length+1);
                }
                using var cylinderMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(radius,height);
                using var cylinder=cylinderMaker.Shape();
                using var transform=OcctGeometryBridge.ToNative(new(point,drillingRotation));using var cutter=cylinder.Transformed(transform);
                using var common=targetShape.Common(cutter);double expected=Math.Abs(common.InspectVolumeProperties().Mass);
                if(expected<=1e-9||Math.Abs(before-after-expected)>Math.Max(1e-6,expected*1e-7))
                    throw CadMessage.Failure("Kernel.NativeHoleDiffers","Native hole removal differs from the authored entry, direction or depth.");
                return operation;
            }
            catch{operation?.Dispose();throw;}
        }
        if(recipe.Head==HoleHead.Plain)
        {
            var operation=Drill(source,recipe.Diameter/2,recipe.Through,recipe.Depth);
            return FinishLocal(recipe.Source,source,operation,assets,token);
        }
        return EvaluateComposedHole(recipe,assets,token);
    }
}
