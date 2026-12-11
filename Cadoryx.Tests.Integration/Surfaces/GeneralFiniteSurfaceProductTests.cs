using Cadoryx.NativeOcct;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using System.Text.Json;
using Cadoryx.IO;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.NativeOcct.Surfaces;
using Cadoryx.NativeOcct.Topology;


namespace Cadoryx.Tests.Surfaces;

[Collection("ModelAgentNativeGates")]
public sealed class GeneralFiniteSurfaceProductTests
{
    public static IEnumerable<object[]> Cases()
    {
        foreach(bool spline in new[]{false,true})
        foreach(string scenario in new[]{"valid","folded","undersized"})
        foreach(bool newBody in new[]{false,true})
        foreach(bool hole in new[]{false,true})
            yield return new object[]{spline,scenario,newBody,hole};
    }
    [Xunit.Theory]
    [Xunit.MemberData(nameof(Cases))]
    public async Task GeneralSurfaceCommandsPreserveMaterialHistoryAndPersistence(bool spline,string scenario,bool newBody,bool hole)
    {
        string folder=Path.Combine(Path.GetTempPath(),"Cadoryx.GeneralSurface",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        bool passed=false;
        try
        {
        string[] args=[Path.Combine(folder,"result.json")];
        var rows=new List<object>();
    var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
    await using(var session=new CadDocumentSession(DocumentSnapshot.Create("General surface"),assets,kernel,new InlineSessionDispatcher()))
    {
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,5,RigidTransform3d.Identity),"Target"));
        var target=session.Snapshot.Bodies.Values.Single();
        var sourceFeature=session.Snapshot.Features[target.Producer!.Value];
        using var source=OcctGeometryBridge.ReadShape(target.Geometry,assets);
        using var sourceMap=TopologySnapshot.Create(source);
        var sourceFaces=source.GetFaces();
        ExactTopologySelection support;
        try
        {
            var face=sourceFaces.Single(f=>f.GetBoundingBox().Minimum.Z>4.999);
            support=new(session.Snapshot.Id,sourceFeature.Id,target.Geometry.Revision,target.Geometry.AssetId,
                sourceMap.Fingerprint,NativeTopologyEditing.FindTopologyIndex(source,face),HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        }
        finally{foreach(var f in sourceFaces)f.Dispose();}
        int uCount=scenario=="folded"?4:3;
        var poles=Enumerable.Range(0,uCount).SelectMany(u=>Enumerable.Range(0,3).Select(v=>
            scenario=="folded"?new ModelPoint(new[]{0d,20,-10,10}[u],5*v,12+u):new ModelPoint(5*u,5*v,12+.2*u*v))).ToArray();
        var definition=spline?FreeformSurfaceDefinition.BSpline(uCount,3,poles,[0,1],[uCount,uCount],[0,1],[3,3],uCount-1,2):FreeformSurfaceDefinition.Bezier(uCount,3,poles);
        using var fullStop=FreeformAuthoring.CreateSurfaceFace(definition,1e-7);
        using var stop=scenario=="undersized"?FreeformAuthoring.TrimSurface(fullStop,new(0,.2,0,.2),1e-7):fullStop.Clone();
        using var stored=OcctGeometryBridge.StoreShape(stop,assets);
        await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"General stop",target.PartId));
        var stopFeature=session.Snapshot.Features.Values.Single(f=>f.Name=="General stop");
        var inventory=await kernel.EnumerateSurfaceLimitsAsync(session.Snapshot,assets);
        var limit=inventory.Single(l=>l.Selection.FeatureId==stopFeature.Id);
        Require(limit.Kind==ExtrusionSurfaceKind.General,"Inventory family differs");
        var profile=new SketchProfile([new(3,3),new(7,3),new(7,7),new(3,7)]);
        if(hole)profile=profile with{PolygonHoles=[[new(4,4),new(6,4),new(6,6),new(4,6)]]};
        var recipe=new ExtrudeRecipe(profile,0,RigidTransform3d.Translate(0,0,5),
            new(Operation:newBody?ExtrusionOperation.NewBody:ExtrusionOperation.Fuse,Source:newBody?null:target.Geometry,Termination:ExtrusionTermination.FiniteSurface,
                LimitFace:limit.Selection,LimitGeometry:limit.Geometry,SupportFace:newBody?null:support,SurfaceBranch:ExtrusionSurfaceBranch.Near));
        var before=session.Snapshot;
        if(scenario!="valid")
        {
            int assetCount=assets.Count;var historyUsage=session.HistoryUsage;long generation=session.Generation;
            bool refused=false;string? reason=null;
            try{await session.ExecuteAsync(new AddExtrusionCommand(recipe,"Reject general surface",target.PartId,newBody?null:target.Id));}
            catch(CadValidationException error){refused=true;reason=error.Message;}
            Require(refused&&ReferenceEquals(before,session.Snapshot)&&assets.Count==assetCount&&
                session.HistoryUsage==historyUsage&&session.Generation==generation,"General negative changed document/history/assets");
            rows.Add(new{spline,scenario,newBody,hole,atomicRejection=true,reason});
            stored.Dispose();await session.DisposeAsync();Require(assets.Count==0,"Negative retained assets");
            passed=true;
            return;
        }
        await session.ExecuteAsync(new AddExtrusionCommand(recipe,"General Until",target.PartId,newBody?null:target.Id));
        var after=session.Snapshot;var result=after.Features.Values.Single(f=>f.Name=="General Until");
        double expected=(newBody?0:500)+(hole?86.4:115.2);
        Require(Math.Abs(result.Result.VolumeMm3-expected)<=1e-7,"Product volume differs from integral");
        if(newBody)Require(after.Bodies.Count==before.Bodies.Count+1&&after.Bodies[target.Id]==target,"New body consumed original");
        await session.UndoAsync();Require(ReferenceEquals(before,session.Snapshot),"Undo differs");
        await session.RedoAsync();Require(ReferenceEquals(after,session.Snapshot),"Redo differs");
        int retained=assets.Count;bool rejected=false;
        try{await session.ExecuteAsync(new RecomputeCommand(result.Id,recipe with{Options=recipe.Options! with{SurfaceBranch=ExtrusionSurfaceBranch.Far}}));}
        catch(CadValidationException){rejected=true;}
        Require(rejected&&ReferenceEquals(after,session.Snapshot)&&assets.Count==retained,"Far rejection changed document");
        var storage=new CadDocumentStorage(datumResolver:kernel);
        string saved=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!,$"{spline}-{newBody}-{hole}.cadoryx");
        await session.SaveAsync(storage,saved);
        using(var reopened=await storage.LoadAsync(saved,assets))
        {
            reopened.Snapshot.Validate();
            var restored=reopened.Snapshot.Features[result.Id];
            string originalAuthor=JsonSerializer.Serialize((ExtrudeRecipe)result.Recipe);
            string restoredAuthor=JsonSerializer.Serialize((ExtrudeRecipe)restored.Recipe);
            File.WriteAllText(saved+".author-comparison.json",JsonSerializer.Serialize(new{originalAuthor,restoredAuthor,
                originalResult=result.Result,restoredResult=restored.Result},new JsonSerializerOptions{WriteIndented=true}));
            Require(restoredAuthor==originalAuthor&&JsonSerializer.Serialize(restored.Result)==JsonSerializer.Serialize(result.Result),"General author changed on reopen");
            await kernel.ConfirmFiniteSurfaceExtrusionAsync((ExtrudeRecipe)restored.Recipe,restored.Result,assets);
        }
        rows.Add(new{spline,scenario,newBody,hole,expected,volume=result.Result.VolumeMm3,inventoryGeneral=true,undoRedo=true,farAtomicRejection=true,
            saved,reopenExact=true,nativeAuthorReplay=true});
        using var currentStop=OcctGeometryBridge.ReadShape(session.Snapshot.Features[stopFeature.Id].Result,assets);
        using var shift=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(0,0,1));
        using var shiftedStop=currentStop.Transformed(shift);
        using var shiftedAsset=OcctGeometryBridge.StoreShape(shiftedStop,assets);
        await session.ExecuteAsync(new RecomputeCommand(stopFeature.Id,new ImportedRecipe(shiftedAsset.Geometry)));
        var invalidated=session.Snapshot;
        Require(invalidated.Features[result.Id].IsStale&&invalidated.Features[result.Id].Result==result.Result,
            "Moving original limit must freeze the prior result and invalidate its exact reference");
        int afterMoveAssets=assets.Count;bool oldReferenceRejected=false;
        try{await session.ExecuteAsync(new RecomputeCommand(result.Id,recipe));}
        catch(CadValidationException){oldReferenceRejected=true;}
        Require(oldReferenceRejected&&ReferenceEquals(invalidated,session.Snapshot)&&assets.Count==afterMoveAssets,
            "Stale general surface selection must not silently rebind or mutate document");
    }
    Require(assets.Count==0,"Session retained assets");
    passed=true;
        }
        finally{if(passed&&Directory.Exists(folder))try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    private static void Require(bool value,string message)=>Xunit.Assert.True(value,message);
}
