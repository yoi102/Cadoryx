using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using System.Text.Json;
using System.Diagnostics;
using System.Security.Cryptography;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Toolboxes;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.NativeOcct.Surfaces;

namespace Cadoryx.Tests.Surfaces;

[Collection("ModelAgentNativeGates")]
public sealed class FiniteSurfaceFromProductTests
{
    [Theory]
    [InlineData(0,false,false)][InlineData(0,false,true)][InlineData(0,true,false)][InlineData(0,true,true)]
    [InlineData(1,false,false)][InlineData(1,false,true)][InlineData(1,true,false)][InlineData(1,true,true)]
    [InlineData(2,false,false)][InlineData(2,false,true)][InlineData(2,true,false)][InlineData(2,true,true)]
    public async Task RealCommandUndoRedoSaveReopenAndNativeReplayRetainBothLimits(int operation,bool spline,bool hole)
        =>await RunProductLifecycle(operation,spline,hole,false);

    [Theory]
    [InlineData(0,false)][InlineData(1,false)][InlineData(2,false)]
    [InlineData(0,true)][InlineData(1,true)][InlineData(2,true)]
    public async Task BothLimitRolesInSameOriginalGraphSurviveNativeReplayAndPersistence(int operation,bool spline)
        =>await RunProductLifecycle(operation,spline,true,true);

    [Theory]
    [InlineData(0,false,1)][InlineData(1,false,1)][InlineData(2,false,1)]
    [InlineData(0,true,1)][InlineData(1,true,1)][InlineData(2,true,1)]
    [InlineData(0,false,2)][InlineData(1,false,2)][InlineData(2,false,2)]
    [InlineData(0,true,2)][InlineData(1,true,2)][InlineData(2,true,2)]
    public async Task RotatedSharedLimitsRetainCompleteHoledMaterial(int operation,bool spline,int frame)
        =>await RunProductLifecycle(operation,spline,true,true,frame);

    [Theory]
    [InlineData(0,false)][InlineData(1,false)][InlineData(2,false)]
    [InlineData(0,true)][InlineData(1,true)][InlineData(2,true)]
    public async Task NegativeDirectionSharedLimitsRetainCompleteHoledMaterial(int operation,bool spline)
        =>await RunProductLifecycle(operation,spline,true,true,1,true);

    [Theory]
    [InlineData(0,false,"From")][InlineData(1,false,"From")][InlineData(2,false,"From")]
    [InlineData(0,true,"From")][InlineData(1,true,"From")][InlineData(2,true,"From")]
    [InlineData(0,false,"Until")][InlineData(1,false,"Until")][InlineData(2,false,"Until")]
    [InlineData(0,true,"Until")][InlineData(1,true,"Until")][InlineData(2,true,"Until")]
    public async Task IncompleteLimitRejectsAtomicallyWithValidationFeedback(int operation,bool spline,string role)
        =>await RunProductLifecycle(operation,spline,true,false,invalidLimit:role);

    private static async Task RunProductLifecycle(int operation,bool spline,bool hole,bool sharedGraph,int frame=0,bool negative=false,string? invalidLimit=null)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        string folder=Path.Combine(Environment.GetEnvironmentVariable("CADORYX_FROM_PRODUCT_ARTIFACTS")??
            Path.Combine(AppContext.BaseDirectory,"from-product-artifacts"),$"{operation}-{spline}-{hole}-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        await using(var session=new CadDocumentSession(DocumentSnapshot.Create("FromUntil product"),assets,kernel,new InlineSessionDispatcher()))
        {
            var outer=frame switch
            {
                1=>new RigidTransform3d(new(17,-9,3),Quaterniond.FromEulerDegrees(18,27,-35)),
                2=>new RigidTransform3d(new(500,-40,80),Quaterniond.FromAxisAngle(new(1,0,0),Math.PI)),
                _=>RigidTransform3d.Identity
            };
            Bounds3d LocalBounds(Shape face)
            {
                using var inverse=OcctGeometryBridge.ToNative(outer.Inverse());using var local=face.Transformed(inverse);
                var b=local.GetBoundingBox();return new(new(b.Minimum.X,b.Minimum.Y,b.Minimum.Z),new(b.Maximum.X,b.Maximum.Y,b.Maximum.Z));
            }
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,5,
                outer*(negative?RigidTransform3d.Translate(0,0,-5):RigidTransform3d.Identity)),"Target"));
            var target=session.Snapshot.Bodies.Values.Single();
            async Task<FeatureDefinition> Limit(string name,double z)
            {
                var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new ModelPoint(5*u,5*v,(negative?-1:1)*(z+.2*u*v)))).ToArray();
                using var shape=FreeformAuthoring.CreateSurfaceFace(spline?
                    FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2):FreeformSurfaceDefinition.Bezier(3,3,poles));
                using var domain=name==invalidLimit?FreeformAuthoring.TrimSurface(shape,new(0,.2,0,.2),1e-7):shape.Clone();
                using var transform=OcctGeometryBridge.ToNative(outer);using var placed=domain.Transformed(transform);
                using var stored=OcctGeometryBridge.StoreShape(placed,assets);
                await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name,target.PartId));
                return session.Snapshot.Features.Values.Single(f=>f.Name==name);
            }
            var first=await Limit("From",2);var last=await Limit("Until",7);
            if(sharedGraph)
            {
                using var firstShape=OcctGeometryBridge.ReadShape(first.Result,assets);
                using var lastShape=OcctGeometryBridge.ReadShape(last.Result,assets);
                using var graph=NativeConstructionFixtures.CreateCompound([firstShape,lastShape]);
                using var stored=OcctGeometryBridge.StoreShape(graph,assets);
                await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),"Shared limit graph",target.PartId));
                first=last=session.Snapshot.Features.Values.Single(f=>f.Name=="Shared limit graph");
            }
            var from=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,first.Id,assets,f=>negative?LocalBounds(f).Min.Z>-4:LocalBounds(f).Max.Z<4);
            var until=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,last.Id,assets,f=>negative?LocalBounds(f).Max.Z<-6:LocalBounds(f).Min.Z>6);
            if(sharedGraph)
            {
                Assert.Equal(from.FeatureId,until.FeatureId);
                Assert.NotEqual(from.FullTopologyIndex,until.FullTopologyIndex);
            }
            var support=FiniteSurfaceExtrusionTests.Pick(session.Snapshot,target.Producer!.Value,assets,f=>negative?LocalBounds(f).Min.Z>-1e-6:LocalBounds(f).Max.Z<1e-6);
            var profile=new SketchProfile([new(3,3),new(7,3),new(7,7),new(3,7)]);
            if(hole)profile=profile with{PolygonHoles=[[new(4,4),new(6,4),new(6,6),new(4,6)]]};
            var op=(ExtrusionOperation)operation;
            var recipe=new ExtrudeRecipe(profile,0,outer,new(Side:negative?ExtrusionSide.Negative:ExtrusionSide.Positive,Operation:op,
                Source:op==ExtrusionOperation.NewBody?null:target.Geometry,Termination:ExtrusionTermination.FiniteSurface,
                LimitFace:until,LimitGeometry:last.Result,SupportFace:op==ExtrusionOperation.NewBody?null:support,
                SurfaceBranch:ExtrusionSurfaceBranch.Near,FromSurface:new(from,first.Result,ExtrusionSurfaceBranch.Near)));
            Assert.True(kernel.Supports(recipe));var before=session.Snapshot;
            if(invalidLimit is not null)
            {
                int assetCount=assets.Count;long generation=session.Generation;var history=session.HistoryUsage;
                var error=await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(
                    new AddExtrusionCommand(recipe,"Reject incomplete span",target.PartId,op==ExtrusionOperation.NewBody?null:target.Id)));
                Assert.False(string.IsNullOrWhiteSpace(error.Message));
                Assert.Contains("whole material profile",error.Message);
                Assert.Same(before,session.Snapshot);Assert.Equal(generation,session.Generation);
                Assert.Equal(history,session.HistoryUsage);Assert.Equal(assetCount,assets.Count);
                ObserveNative(folder);
                File.WriteAllText(Path.Combine(folder,"rejection.json"),JsonSerializer.Serialize(new{operation,spline,invalidLimit,atomic=true,error.Message,pid=Environment.ProcessId}));
                await session.DisposeAsync();Assert.Equal(0,assets.Count);return;
            }
            await session.ExecuteAsync(new AddExtrusionCommand(recipe,"Authored span",target.PartId,op==ExtrusionOperation.NewBody?null:target.Id));
            var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is ExtrudeRecipe);
            double area=hole?12:16,expected=operation switch{0=>5*area,1=>500+2.2*area,_=>500-2.8*area};
            Assert.InRange(Math.Abs(expected-feature.Result.VolumeMm3),0,1e-6);
            Assert.False(feature.IsStale);Assert.Null(feature.TopologyHistory);session.Snapshot.Validate();
            var authored=Assert.IsType<ExtrudeRecipe>(feature.Recipe);
            Assert.Equal(recipe.Options!.FromSurface,authored.Options!.FromSurface);
            Assert.Equal(until,authored.Options.LimitFace);
            await kernel.ConfirmFiniteSurfaceExtrusionAsync(authored,feature.Result,assets);
            var after=session.Snapshot;await session.UndoAsync();Assert.Same(before,session.Snapshot);
            await session.RedoAsync();Assert.Same(after,session.Snapshot);
            var storage=new CadDocumentStorage(surfaceExtrusionResolver:kernel);string path=Path.Combine(folder,"span.cadoryx");
            await session.SaveAsync(storage,path);
            using(var loaded=await storage.LoadAsync(path,assets))
            {
                loaded.Snapshot.Validate();var reopened=loaded.Snapshot.Features[feature.Id];
                Assert.False(reopened.IsStale);Assert.Equal(feature.Result,reopened.Result);
                var saved=Assert.IsType<ExtrudeRecipe>(reopened.Recipe);
                Assert.Equal(authored.Options,saved.Options);
                await kernel.ConfirmFiniteSurfaceExtrusionAsync(saved,reopened.Result,assets);
            }
            bool extended=operation==0&&!spline&&!hole&&frame==0;
            if(extended)
            {
                var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
                try
                {
                    var toolStable=session.Snapshot;
                    var author=JsonSerializer.SerializeToNode(CadModelAuthoring.Author(toolStable,feature))!;
                    author["section"]!["profile"]=JsonSerializer.SerializeToNode(CadModelJson.Write(new SketchProfile([new(4,4),new(6,4),new(6,6),new(4,6)])));
                    using var edit=JsonDocument.Parse(JsonSerializer.Serialize(new{action="edit",id=feature.Id.ToString(),revision=feature.Result.Revision.ToString(),authorJson=author.ToJsonString()}));
                    await CadModelAuthoring.ApplyAsync(document,new(toolStable.Id,toolStable.StateId),edit.RootElement,false,CancellationToken.None);
                    var edited=session.Snapshot.Features[feature.Id];Assert.False(edited.IsStale);
                    Assert.InRange(Math.Abs(edited.Result.VolumeMm3-20),0,1e-6);
                    Assert.Equal(authored.Options!.FromSurface,Assert.IsType<ExtrudeRecipe>(edited.Recipe).Options!.FromSurface);
                    await session.UndoAsync();Assert.Same(toolStable,session.Snapshot);
                }
                finally{document.Detach();}
                using(var foreign=await kernel.EvaluateAsync(new BoxRecipe(2,2,expected/4,RigidTransform3d.Translate(1000,0,0)),assets))
                {
                    Assert.InRange(Math.Abs(foreign.Geometry.VolumeMm3-expected),0,1e-7);
                    await Assert.ThrowsAsync<CadValidationException>(()=>kernel.ConfirmFiniteSurfaceExtrusionAsync(authored,foreign.Geometry,assets));
                }
                var stable=session.Snapshot;
                using(var original=OcctGeometryBridge.ReadShape(first.Result,assets))
                using(var moved=original.Translated(0,0,.25))
                using(var changed=OcctGeometryBridge.StoreShape(moved,assets))
                    await session.ExecuteAsync(new RecomputeCommand(first.Id,new ImportedRecipe(changed.Geometry)));
                var frozen=session.Snapshot.Features[feature.Id];Assert.True(frozen.IsStale);Assert.Equal(feature.Result,frozen.Result);
                Assert.Equal(authored.Options!.FromSurface,Assert.IsType<ExtrudeRecipe>(frozen.Recipe).Options!.FromSurface);
                string frozenPath=Path.Combine(folder,"frozen-after-from-edit.cadoryx");await session.SaveAsync(storage,frozenPath);
                using(var loaded=await storage.LoadAsync(frozenPath,assets))
                {Assert.True(loaded.Snapshot.Features[feature.Id].IsStale);Assert.Equal(feature.Result,loaded.Snapshot.Features[feature.Id].Result);}
                await session.UndoAsync();Assert.Same(stable,session.Snapshot);Assert.False(session.Snapshot.Features[feature.Id].IsStale);
                ObserveNative(folder);
            }
            if(sharedGraph)ObserveNative(folder);
            File.WriteAllText(Path.Combine(folder,"result.json"),JsonSerializer.Serialize(new{operation,spline,hole,sharedGraph,frame,negative,expected,
                actual=feature.Result.VolumeMm3,from=from.FeatureId,until=until.FeatureId,undoRedo=true,saveReopen=true,nativeReplay=true,
                foreignReplayRejected=extended,sourceRevisionFreezeChecked=extended,structuredNativeEditChecked=extended,pid=Environment.ProcessId}));
        }
        Assert.Equal(0,assets.Count);
    }
    private static void ObserveNative(string folder)
    {
        string? receipt=Environment.GetEnvironmentVariable("CADORYX_FROM_PRODUCT_EXPECTED_PAYLOAD");
        if(receipt is null)return; // Ordinary runs remain portable; acceptance requires this independent observation.
        using var sdk=JsonDocument.Parse(File.ReadAllText(receipt));
        Assert.Contains(sdk.RootElement.GetProperty("state").GetString(),new[]{
            "FINAL91_EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN",
            "EXACT_LOCAL_PACKAGES_INDEPENDENTLY_RECEIVED_APPLICATION_NOT_RUN"});
        Assert.Equal(sdk.RootElement.GetProperty("nativeAbi").GetString(),NativeRuntime.Info.AbiFingerprint);
        Assert.Equal(sdk.RootElement.GetProperty("bridgeVersion").GetString(),NativeRuntime.Info.PackageVersion);
        var hashes=sdk.RootElement.GetProperty("native62").EnumerateArray().ToDictionary(x=>x.GetProperty("name").GetString()!,x=>x.GetProperty("sha256").GetString()!,StringComparer.OrdinalIgnoreCase);
        using var process=Process.GetCurrentProcess();
        var modules=process.Modules.Cast<ProcessModule>().Where(m=>hashes.ContainsKey(m.ModuleName)).Select(m=>new{
            name=m.ModuleName,path=m.FileName,sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m.FileName)))}).ToArray();
        Assert.Equal(62,modules.Length);
        foreach(var module in modules)
        {
            Assert.Equal(hashes[module.name],module.sha256);
            Assert.Equal(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"occt")),Path.GetDirectoryName(module.path),ignoreCase:true);
        }
        foreach(var row in sdk.RootElement.GetProperty("managed13").EnumerateArray())
            Assert.Equal(row.GetProperty("sha256").GetString(),Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,row.GetProperty("name").GetString()!)))));
        File.WriteAllText(Path.Combine(folder,"actual-native.json"),JsonSerializer.Serialize(new{pid=process.Id,observed=modules.Length,modules,managed13=true,independentlySelected=true}));
    }
}
