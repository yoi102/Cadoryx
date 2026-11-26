using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Topology;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Shape=global::OCCT.TopoDS_Shape;

namespace Cadoryx.Tests.History;

/// <summary>Faces followed through trimming by a sheet, extending, filling, deforming, replacing a face and stepped drafts; welds and flat patterns.</summary>
public sealed class LaterSurfaceHistoryTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;}
        public Fixture(){Session=new(DocumentSnapshot.Create("Later history"),Assets,Kernel,new InlineSessionDispatcher());}
        public FeatureDefinition Feature(string name)=>Session.Snapshot.Features.Values.Single(x=>x.Name==name);
        public BodyId Body(string name)=>Feature(name).OutputBodyId;
        public async Task<FeatureDefinition> Import(string name,Shape shape)
        {
            using(shape)using(var stored=OcctGeometryBridge.StoreShape(shape,Assets))
                await Session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name,Session.Snapshot.Features.Values.FirstOrDefault()?.PartId));
            return Feature(name);
        }
        /// <summary>The one face of the feature's current result whose bounds pass the test.</summary>
        public ExactTopologySelection Face(string name,Func<ModelBounds,bool>? choose)
        {
            var feature=Feature(name);using var shape=OcctGeometryBridge.ReadShape(feature.Result,Assets);using var map=TopologySnapshot.Create(shape);
            // Without a test, the first face.
            var faces=map.Topology.Where(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;if(choose is null)return true;using var s=map.CopySubshape(t.Selection);return choose(s.GetBoundingBox());});
            var item=choose is null?faces.First():faces.Single();
            return new(Session.Snapshot.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,item.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        }
        public ModelBounds Bounds(HistoryResolution traced)
        {
            var target=traced.Target!;var feature=Session.Snapshot.Features.Values.Single(x=>x.Result.Revision==target.Revision);
            using var shape=OcctGeometryBridge.ReadShape(feature.Result,Assets);using var map=TopologySnapshot.Create(shape);
            using var face=map.CopySubshape(map.Select(target.FullTopologyIndex));return face.GetBoundingBox();
        }
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static Shape Polygon(params (double X,double Y,double Z)[] points)
    {
        using var polygon=new OCCT.BRepBuilderAPI_MakePolygon();foreach(var (x,y,z) in points){using var p=new OCCT.gp_Pnt(x,y,z);polygon.Add(p);}polygon.Close();
        using var wire=polygon.Wire();using var maker=new OCCT.BRepBuilderAPI_MakeFace(wire,true);return maker.Face();
    }
    private static Shape Sewn(params Shape[] faces)
    {
        try{using var sewing=OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);foreach(var face in faces)sewing.Add(face);sewing.Perform();return sewing.SewedShape();}
        finally{foreach(var face in faces)face.Dispose();}
    }
    /// <summary>A 10 mm open box: the bottom and four walls, without a lid.</summary>
    private static Shape OpenBox()=>Sewn(Polygon((0,0,0),(0,10,0),(10,10,0),(10,0,0)),Polygon((0,0,0),(10,0,0),(10,0,10),(0,0,10)),Polygon((10,0,0),(10,10,0),(10,10,10),(10,0,10)),
        Polygon((10,10,0),(0,10,0),(0,10,10),(10,10,10)),Polygon((0,10,0),(0,0,0),(0,0,10),(0,10,10)));
    private static Shape Lid()=>Polygon((0,0,10),(10,0,10),(10,10,10),(0,10,10));
    private static Shape Plane(double z,double from=-5,double to=15)
    {
        using var origin=new OCCT.gp_Pnt(0,0,z);using var normal=new OCCT.gp_Dir(0,0,1);using var plane=new OCCT.gp_Pln(origin,normal);
        using var maker=new OCCT.BRepBuilderAPI_MakeFace(plane,from,to,from,to);return maker.Shape();
    }
    private static Shape ConeWall()
    {
        using var maker=new OCCT.BRepPrimAPI_MakeCone(10,5,5);using var cone=maker.Shape();var faces=cone.GetSubShapes(OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        try{return new Shape(faces.Single(x=>x.GetBoundingBox().Maximum.Z-x.GetBoundingBox().Minimum.Z>1));}finally{foreach(var face in faces)face.Dispose();}
    }
    private static bool Near(double a,double b)=>Math.Abs(a-b)<1e-4;

    /// <summary>What a case selects on its sources, what each selection must resolve to, and the parameter it changes afterwards.</summary>
    private sealed record Scenario(FeatureDefinition Feature,(ExactTopologySelection Selection,HistoryResolutionStatus Status)[] Before,
        ICadDocumentCommand Change,(ExactTopologySelection Selection,HistoryResolutionStatus Status)[] After,bool Deletes,IDisposable? Keep=null);
    public static TheoryData<string> Cases=>["trim-sheet","extend","extend-free","fill","deform","replace-face","stepped-draft"];

    private static async Task<Scenario> Build(Fixture f,string name)
    {
        const HistoryResolutionStatus Resolved=HistoryResolutionStatus.Resolved,Deleted=HistoryResolutionStatus.Deleted;
        async Task<FeatureDefinition> Surface(SurfaceEditOperation operation,string[] inputs,double value,int option)
        {await f.Session.ExecuteAsync(new SurfaceEditCommand(operation,[..inputs.Select(f.Body)],value,option,"Result"));return f.Feature("Result");}
        SurfaceEditRecipe Recipe()=>(SurfaceEditRecipe)f.Feature("Result").Recipe;
        switch(name)
        {
            case "trim-sheet":
            {
                // Three strips side by side; a sheet at x = 6 whose normal points to −x keeps the side x < 6: the middle strip is cut, the last one goes.
                await f.Import("Sheet",Sewn(Polygon((0,0,10),(4,0,10),(4,10,10),(0,10,10)),Polygon((4,0,10),(8,0,10),(8,10,10),(4,10,10)),Polygon((8,0,10),(10,0,10),(10,10,10),(8,10,10))));
                await f.Import("Tool",Polygon((6,-5,0),(6,-5,20),(6,15,20),(6,15,0)));
                var feature=await Surface(SurfaceEditOperation.Trim,["Sheet","Tool"],0,0);
                Assert.Equal(6,feature.Result.Bounds.Max.X,4);
                var a=f.Face("Sheet",b=>b.Maximum.X<4.001);var b=f.Face("Sheet",b=>Near(b.Minimum.X,4));var c=f.Face("Sheet",b=>b.Minimum.X>7.999);
                return new(feature,[(a,Resolved),(b,Resolved),(c,Deleted)],new RecomputeCommand(feature.Id,Recipe() with{Option=1}),[(a,Deleted),(b,Resolved),(c,Resolved)],true);
            }
            case "extend":
            {
                await f.Import("Sheet",Lid());var feature=await Surface(SurfaceEditOperation.Extend,["Sheet"],2,SurfaceEditRecipe.AllSides);
                var face=f.Face("Sheet",_=>true);
                return new(feature,[(face,Resolved)],new RecomputeCommand(feature.Id,Recipe() with{Value=3}),[(face,Resolved)],false);
            }
            case "extend-free":
            {
                await f.Import("Sheet",OpenBox());var feature=await Surface(SurfaceEditOperation.Extend,["Sheet"],3,SurfaceEditRecipe.FreeBoundary);
                var bottom=f.Face("Sheet",b=>b.Maximum.Z<.001);var wall=f.Face("Sheet",b=>b.Maximum.X<.001);
                return new(feature,[(bottom,Resolved),(wall,Resolved)],new RecomputeCommand(feature.Id,Recipe() with{Value=4}),[(bottom,Resolved),(wall,Resolved)],false);
            }
            case "fill":
            {
                await f.Import("Sheet",ConeWall());var feature=await Surface(SurfaceEditOperation.Fill,["Sheet"],0,1);
                var wall=f.Face("Sheet",_=>true);
                return new(feature,[(wall,Resolved)],new RecomputeCommand(feature.Id,Recipe() with{Value=1}),[(wall,Resolved)],false);
            }
            case "deform":
            {
                await f.Import("Sheet",Lid());var feature=await Surface(SurfaceEditOperation.Deform,["Sheet"],3,0);
                var face=f.Face("Sheet",_=>true);
                return new(feature,[(face,Resolved)],new RecomputeCommand(feature.Id,Recipe() with{Value=2}),[(face,Resolved)],false);
            }
            case "replace-face":
            {
                await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Cube"));
                await f.Import("New top",Plane(13));var feature=await Surface(SurfaceEditOperation.ReplaceFace,["Cube","New top"],0,-1);
                Assert.Equal(1300,feature.Result.VolumeMm3,3);
                var top=f.Face("Cube",b=>b.Minimum.Z>9.999);var side=f.Face("Cube",b=>b.Maximum.X<.001);var bottom=f.Face("Cube",b=>b.Maximum.Z<.001);
                var sheet=f.Face("New top",_=>true);
                // The sheet is moved down: the cube is cut back to it, and what was picked on the cube still follows.
                using var plane=Plane(7);var lower=OcctGeometryBridge.StoreShape(plane,f.Assets);
                return new(feature,[(top,Deleted),(side,Resolved),(bottom,Resolved),(sheet,Resolved)],new RecomputeCommand(f.Feature("New top").Id,new ImportedRecipe(lower.Geometry)),
                    [(top,Deleted),(side,Resolved),(bottom,Resolved),(sheet,HistoryResolutionStatus.Stale)],true,lower);
            }
            default:
            {
                await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,20,30,RigidTransform3d.Identity),"Block"));
                double a=5*Math.PI/180,b=12*Math.PI/180,c=2*Math.PI/180;
                await f.Session.ExecuteAsync(BodyEditCommands.SideDraft(f.Body("Block"),RigidTransform3d.Identity,a,[new(10,b),new(20,c)]));
                var feature=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is SideDraftRecipe);
                var bottom=f.Face("Block",x=>x.Maximum.Z<.001);var top=f.Face("Block",x=>x.Minimum.Z>29.999);var side=f.Face("Block",x=>x.Maximum.X<.001);
                // A side runs through every step, so it has an image in each and is not followed by itself.
                var changed=(SideDraftRecipe)feature.Recipe with{AngleRadians=3*Math.PI/180};
                return new(feature,[(bottom,Resolved),(top,Resolved),(side,HistoryResolutionStatus.Generated)],new RecomputeCommand(feature.Id,changed),
                    [(bottom,Resolved),(top,Resolved)],false);
            }
        }
    }

    [Theory,MemberData(nameof(Cases))]
    public async Task PickedFacesFollowAcrossAParameterChangeAndSaving(string name)
    {
        await using var f=new Fixture();var scenario=await Build(f,name);var feature=f.Session.Snapshot.Features[scenario.Feature.Id];
        Assert.NotNull(feature.TopologyHistory);feature.TopologyHistory.ValidateFor(feature);f.Session.Snapshot.Validate();
        var traced=new List<HistoryResolution>();
        foreach(var (selection,status) in scenario.Before)
        {
            var result=await Kernel.TraceExactAsync(f.Session.Snapshot,selection,feature.Id,f.Assets);
            if(status==HistoryResolutionStatus.Generated)Assert.True(result.Status is HistoryResolutionStatus.Generated or HistoryResolutionStatus.Ambiguous,$"{name}: {result}");
            else Assert.True(status==result.Status,$"{name} #{selection.FullTopologyIndex}: {result}");
            // A deleted face is stale with its reason and the feature it stopped at.
            if(status==HistoryResolutionStatus.Deleted){Assert.Equal("HISTORY.DELETED",result.Diagnostic);Assert.Equal(feature.Id,result.StoppedAt);Assert.Null(result.Target);}
            traced.Add(result);
        }
        // Edges follow only where a native record reaches them: a face rebuilt from its own surface (extend, deform) and a drafted piece have new edges.
        var history0=feature.TopologyHistory;
        int edges=history0.Entries.Where(e=>e.SourceArgument==0&&e.SourceKind==HistoryShapeKind.Edge).Select(e=>e.SourceIndex).Distinct()
            .Count(i=>TopologyHistoryReduction.Resolve(history0,0,i,HistoryShapeKind.Edge).Status==HistoryResolutionStatus.Resolved);
        Assert.Equal(name switch{"trim-sheet"=>6,"extend-free"=>4,"fill"=>3,"replace-face"=>8,_=>0},edges);
        if(!scenario.Deletes)Assert.DoesNotContain(feature.TopologyHistory.Entries,e=>e.SourceKind==HistoryShapeKind.Face&&e.Evolution==TopologyEvolution.Deleted);
        // Where the followed faces went.
        var first=traced[scenario.Before.ToList().FindIndex(p=>p.Status==HistoryResolutionStatus.Resolved)];var at=f.Bounds(first);
        switch(name)
        {
            case "trim-sheet":Assert.Equal(0,at.Minimum.X,4);Assert.Equal(4,at.Maximum.X,4);Assert.Equal(6,f.Bounds(traced[1]).Maximum.X,4);break;
            case "extend":Assert.Equal(-2,at.Minimum.X,3);Assert.Equal(12,at.Maximum.Y,3);break;
            case "extend-free":Assert.Equal(0,at.Maximum.Z,4);Assert.Equal(13,f.Bounds(traced[1]).Maximum.Z,4);break;
            case "fill":Assert.Equal(10,at.Maximum.X,3);Assert.Equal(5,at.Maximum.Z,3);break;
            case "deform":Assert.Equal(13,at.Maximum.Z,4);break;
            case "replace-face":Assert.Equal(13,f.Bounds(traced[1]).Maximum.Z,4);Assert.Equal(0,f.Bounds(traced[2]).Maximum.Z,4);Assert.Equal(13,f.Bounds(traced[3]).Minimum.Z,4);break;
            default:Assert.Equal(0,at.Maximum.Z,6);Assert.Equal(30,f.Bounds(traced[1]).Minimum.Z,6);break;
        }
        using var files=new TestFiles();var path=files.PathFor(name+".cadoryx");var storage=new CadDocumentStorage();await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal(ExtendedModelingCapability.LaterSurfaceHistoryVersion,manifest.ApplicationVersion);Assert.Contains(ExtendedModelingCapability.LaterSurfaceHistory,manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,f.Assets))
            for(int i=0;i<scenario.Before.Length;i++)Assert.Equal(traced[i],await Kernel.TraceExactAsync(loaded.Snapshot,scenario.Before[i].Selection,feature.Id,f.Assets));
        // The same history again from a parameter change.
        using(scenario.Keep)await f.Session.ExecuteAsync(scenario.Change);var changed=f.Session.Snapshot.Features[feature.Id];
        Assert.False(changed.IsStale);Assert.NotEqual(feature.Result,changed.Result);Assert.NotNull(changed.TopologyHistory);
        foreach(var (selection,status) in scenario.After)
            Assert.Equal(status,(await Kernel.TraceExactAsync(f.Session.Snapshot,selection,feature.Id,f.Assets)).Status);
        await f.Session.UndoAsync();
        Assert.Equal(traced[0],await Kernel.TraceExactAsync(f.Session.Snapshot,scenario.Before[0].Selection,feature.Id,f.Assets));
        // A map that is not what the native operations give is refused when the trace replays them.
        var history=feature.TopologyHistory;var entry=history.Entries.First(e=>e.Evolution is TopologyEvolution.Modified or TopologyEvolution.Unchanged);
        var forged=history with{Entries=[..history.Entries.Select(e=>e==entry?e with{Evolution=e.Evolution==TopologyEvolution.Modified?TopologyEvolution.Unchanged:TopologyEvolution.Modified}:e)]};
        var snapshot=f.Session.Snapshot with{Features=f.Session.Snapshot.Features.SetItem(feature.Id,feature with{TopologyHistory=forged})};
        Assert.Equal("HISTORY.NATIVE_REPLAY_MISMATCH",(await Kernel.TraceExactAsync(snapshot,scenario.Before[0].Selection,feature.Id,f.Assets)).Diagnostic);
        // Without its declaration (an older reader would not know it) the file is refused.
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.LaterSurfaceHistory)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,f.Assets));
    }

    /// <summary>Files without the new histories keep the version and declarations they had; a declaration without such a history is refused.</summary>
    [Fact]
    public async Task OlderFilesStayAsTheyWere()
    {
        await using var f=new Fixture();await f.Import("Sheet",Lid());
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(8,30,10,RigidTransform3d.Translate(-1,-10,5)),"Tool",f.Feature("Sheet").PartId));
        await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Trim,[f.Body("Sheet"),f.Body("Tool")],0,0,"Trimmed"));
        Assert.NotNull(f.Feature("Trimmed").TopologyHistory);
        using var files=new TestFiles();var storage=new CadDocumentStorage();var path=files.PathFor("solid-trim.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Equal("0.7.22",manifest.ApplicationVersion);
        Assert.Contains(ExtendedModelingCapability.SurfaceHistory,manifest.RequiredCapabilities);Assert.DoesNotContain(ExtendedModelingCapability.LaterSurfaceHistory,manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,f.Assets))
            Assert.Equal(f.Feature("Trimmed").TopologyHistory!.Entries.AsEnumerable(),loaded.Snapshot.Features[f.Feature("Trimmed").Id].TopologyHistory!.Entries.AsEnumerable());
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add(ExtendedModelingCapability.LaterSurfaceHistory)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,f.Assets));
        // An extended sheet as older builds wrote it, without history, opens with none.
        await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Extend,[f.Body("Trimmed")],1,SurfaceEditRecipe.AllSides,"Grown"));
        var grown=f.Feature("Grown");Assert.NotNull(grown.TopologyHistory);
        var old=f.Session.Snapshot with{Features=f.Session.Snapshot.Features.SetItem(grown.Id,grown with{TopologyHistory=null})};
        var oldPath=files.PathFor("old-extend.cadoryx");await storage.SaveAsync(old,f.Assets,oldPath);
        Assert.Equal("0.7.22",CadoryxArchive.Manifest(oldPath).ApplicationVersion);Assert.DoesNotContain(ExtendedModelingCapability.LaterSurfaceHistory,CadoryxArchive.Manifest(oldPath).RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(oldPath,f.Assets))Assert.Null(loaded.Snapshot.Features[grown.Id].TopologyHistory);
    }

    /// <summary>A flat pattern is built anew: no face of the folded part has an image of its own, so it carries no history and the trace says so.</summary>
    [Fact]
    public async Task AFlatPatternRefusesToFollow()
    {
        await using var f=new Fixture();
        var folded=new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[new(0,20),new(2,20)],RigidTransform3d.Identity);
        await f.Import("Folded",Kernel.SheetMetalShape(folded,CancellationToken.None));
        var command=new SurfaceEditCommand(SurfaceEditOperation.Unfold,[f.Body("Folded")],0.44,0,"Flat");await f.Session.ExecuteAsync(command);
        var flat=f.Feature("Flat");Assert.Null(flat.TopologyHistory);
        Assert.Contains(command.Diagnostics,d=>d.Code=="HISTORY.UNSUPPORTED"&&d.Message.Contains("flat pattern",StringComparison.Ordinal));
        var picked=f.Face("Folded",null);
        var traced=await Kernel.TraceExactAsync(f.Session.Snapshot,picked,flat.Id,f.Assets);
        Assert.Equal(HistoryResolutionStatus.Unsupported,traced.Status);Assert.Contains("MISSING_HISTORY",traced.Diagnostic,StringComparison.Ordinal);Assert.Equal(flat.Id,traced.StoppedAt);
    }

    /// <summary>
    /// A weld adds a bead body and leaves both welded bodies, their features and their results as they were, so what is picked on them stays the
    /// same exact selection; nothing on them is carried into the bead.
    /// </summary>
    [Fact]
    public async Task AWeldLeavesWhatIsPickedOnTheWeldedBodies()
    {
        await using var f=new Fixture();
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100,100,10,RigidTransform3d.Identity),"Plate"));
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,60,50,RigidTransform3d.Translate(40,20,10)),"Wall",f.Feature("Plate").PartId));
        var plate=f.Feature("Plate");var top=f.Face("Plate",b=>b.Minimum.Z>9.999);var before=f.Session.Snapshot;
        await f.Session.ExecuteAsync(new AddFilletWeldCommand(f.Body("Plate"),f.Body("Wall"),5,"Weld"));
        var after=f.Session.Snapshot;var weld=f.Feature("Weld");
        Assert.Equal(new[]{plate.Id,f.Feature("Wall").Id},weld.Inputs.AsEnumerable());Assert.Null(weld.TopologyHistory);
        Assert.Equal(before.Bodies[plate.OutputBodyId],after.Bodies[plate.OutputBodyId]);Assert.Equal(plate.Result,after.Features[plate.Id].Result);
        async Task StillThere(DocumentSnapshot snapshot)
        {
            var body=snapshot.Bodies[plate.OutputBodyId];Assert.Equal((top.Revision,top.Asset),(body.Geometry.Revision,body.Geometry.AssetId));
            var resolved=await Kernel.ResolveDrawingTopologyAsync(snapshot,snapshot.EnumerateOccurrences().Single().Path,body.Id,top.FullTopologyIndex,top.Fingerprint,f.Assets);
            Assert.Equal(plate.Id,resolved.FeatureId);Assert.Equal(top.Revision,resolved.Revision);
            var traced=await Kernel.TraceExactAsync(snapshot,top,weld.Id,f.Assets);
            Assert.Equal(HistoryResolutionStatus.Unsupported,traced.Status);Assert.Contains("MISSING_HISTORY",traced.Diagnostic,StringComparison.Ordinal);
        }
        await StillThere(after);
        // Moving the wall recomputes the weld only.
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Feature("Wall").Id,new BoxRecipe(10,60,50,RigidTransform3d.Translate(20,20,10))));
        Assert.NotEqual(weld.Result,f.Feature("Weld").Result);await StillThere(f.Session.Snapshot);
        using var files=new TestFiles();var path=files.PathFor("weld.cadoryx");var storage=new CadDocumentStorage();await f.Session.SaveAsync(storage,path);
        using var loaded=await storage.LoadAsync(path,f.Assets);await StillThere(loaded.Snapshot);
    }
}
