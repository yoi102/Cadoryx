using System.Collections.Immutable;
using Cadoryx.NativeOcct;
using System.Text.Json;
using Cadoryx.Cli;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests;

public sealed class M6SectionInterferenceTests
{
    [Theory] [InlineData(0,100)] [InlineData(1,80)] [InlineData(2,60)]
    public async Task SectionProducesActualWorldCurvesInEachPlane(int axis,double length)
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using var box=await kernel.EvaluateAsync(new BoxRecipe(10,20,30,RigidTransform3d.Identity),assets);
        var n=axis switch{0=>new Vector3d(1,0,0),1=>new(0,1,0),_=>Vector3d.UnitZ};
        using var result=await kernel.SectionAsync([Instance(box.Geometry,RigidTransform3d.Translate(100,200,300))],new(n,axis switch{0=>105,1=>210,_=>315}),assets);
        Assert.Equal(BodyKind.Wire,result.Geometry.Kind);using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
        var edges=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try{Assert.Equal(4,edges.Length);Assert.Equal(length,edges.Sum(e=>e.InspectLengthProperties().Mass),6);}
        finally{foreach(var edge in edges)edge?.Dispose();}
    }
    [Fact] public async Task ObliqueSectionOfRotatedBodyUsesPlaneNormal()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using var box=await kernel.EvaluateAsync(new BoxRecipe(10,10,10,RigidTransform3d.Identity),assets);
        var rotation=Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/4);var normal=rotation.Rotate(Vector3d.UnitZ);
        using var result=await kernel.SectionAsync([Instance(box.Geometry,new(Vector3d.Zero,rotation))],new(normal,5),assets);
        using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);var edges=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE);
        try{Assert.Equal(40,edges.Sum(e=>e.InspectLengthProperties().Mass),6);}
        finally{foreach(var edge in edges)edge?.Dispose();}
    }
    [Theory] [InlineData("step")] [InlineData("iges")]
    public async Task SectionCommandIsOneUndoableIndependentPartAndRoundTrips(string extension)
    {
        using var files=new TestFiles();using var assets=new DiskAssetStore(files.PathFor("cache"));var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var before=session.Snapshot;var inputs=Inputs(before);
        await session.ExecuteAsync(new CreateSectionCommand(inputs,new(Vector3d.UnitZ,15),"Cut at 15"));
        var section=session.Snapshot.Bodies.Values.Single(b=>b.Geometry.Kind==BodyKind.Wire);var after=session.Snapshot;
        Assert.NotEqual(inputs[0].BodyId,section.Id);Assert.Equal(2,after.Definitions.Values.OfType<PartDefinition>().Count());
        Assert.Empty(after.Features[section.Producer!.Value].Inputs);
        await session.UndoAsync();Assert.Equal(before.StateId,session.Snapshot.StateId);
        await session.RedoAsync();Assert.Equal(after,session.Snapshot);
        var storage=new CadDocumentStorage();await session.SaveAsync(storage,files.PathFor("section.cadoryx"));
        using var loaded=await storage.LoadAsync(files.PathFor("section.cadoryx"),assets);Assert.Equal(section,loaded.Snapshot.Bodies[section.Id]);
        var curvesOnly=after with{Bodies=after.Bodies.ToImmutableDictionary(p=>p.Key,p=>p.Value with{IsVisible=p.Key==section.Id})};
        await kernel.ExportAsync(curvesOnly,assets,files.PathFor("section."+extension));
        using var reimport=await kernel.ImportAsync(files.PathFor("section."+extension),assets);
        Assert.NotEmpty(reimport.Snapshot.Bodies);Assert.All(reimport.Snapshot.Bodies.Values,b=>Assert.Equal(BodyKind.Wire,b.Geometry.Kind));
    }
    [Fact] public async Task SectionRejectsEmptyStaleAndLockedDestinationWithoutPartialCommit()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Box"));
        var before=session.Snapshot;int count=assets.Count;var input=Inputs(before);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new CreateSectionCommand(input,new(Vector3d.UnitZ,100),"Empty")));
        Assert.Same(before,session.Snapshot);Assert.Equal(count,assets.Count);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new CreateSectionCommand([input[0] with{WorldTransform=RigidTransform3d.Translate(1,0,0)}],new(Vector3d.UnitZ,5),"Stale")));
        await session.ExecuteAsync(new EditDocumentCommand("Lock",s=>s with{Layers=s.Layers.ToImmutableDictionary(p=>p.Key,p=>p.Value with{IsLocked=true})}));
        var locked=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new CreateSectionCommand(input,new(Vector3d.UnitZ,5),"Locked")));
        Assert.Same(locked,session.Snapshot);
    }
    [Theory] [InlineData(15,BodyPairRelation.Separated,5,0)] [InlineData(10,BodyPairRelation.Touching,0,0)] [InlineData(5,BodyPairRelation.Interfering,0,500)]
    public async Task NativePairClassificationDistinguishesSeparationContactAndVolume(double translation,BodyPairRelation relation,double distance,double overlap)
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using var box=await kernel.EvaluateAsync(new BoxRecipe(10,10,10,RigidTransform3d.Identity),assets);
        var report=await kernel.CheckInterferenceAsync([Instance(box.Geometry,RigidTransform3d.Identity),Instance(box.Geometry,RigidTransform3d.Translate(translation,0,0))],1e-7,assets);
        var pair=Assert.Single(report.Pairs);Assert.Equal(relation,pair.Relation);Assert.Equal(distance,pair.DistanceMm,5);Assert.Equal(overlap,pair.OverlapVolumeMm3,5);
    }
    [Fact] public async Task ContainmentAndRepeatedInstancesAreNotCollapsedIntoOneDefinition()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using var box=await kernel.EvaluateAsync(new BoxRecipe(10,10,10,RigidTransform3d.Identity),assets);
        using var small=await kernel.EvaluateAsync(new BoxRecipe(2,2,2,RigidTransform3d.Identity),assets);
        var report=await kernel.CheckInterferenceAsync([Instance(box.Geometry,RigidTransform3d.Identity),Instance(small.Geometry,RigidTransform3d.Translate(1,1,1)),Instance(box.Geometry,RigidTransform3d.Translate(20,0,0))],1e-7,assets);
        Assert.Equal(3,report.Pairs.Length);var contained=Assert.Single(report.Pairs.Where(p=>p.Relation==BodyPairRelation.Contained));
        Assert.Equal(8,contained.OverlapVolumeMm3,6);Assert.Equal(2,report.Pairs.Count(p=>p.Relation==BodyPairRelation.Separated));
    }
    [Fact] public async Task BodiesOfSeveralSolidsAreComparedSolidBySolid()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();
        using var box=await kernel.EvaluateAsync(new BoxRecipe(10,10,10,RigidTransform3d.Identity),assets);
        using var large=await kernel.EvaluateAsync(new BoxRecipe(200,50,50,RigidTransform3d.Identity),assets);
        // Two 2 mm cubes, 40 mm apart, as one body: both inside a box, one inside, touching it and clear of it.
        using var native=TwoCubes(40,withLooseFace:false);using var pair=OcctGeometryBridge.StoreShape(native,assets);
        Assert.Equal(BodyKind.Compound,pair.Geometry.Kind);
        async Task<BodyPairFinding> Check(GeometryResult other,RigidTransform3d place)=>Assert.Single((await kernel.CheckInterferenceAsync(
            [Instance(other.Geometry,RigidTransform3d.Identity),Instance(pair.Geometry,place)],1e-7,assets)).Pairs);
        var both=await Check(large,RigidTransform3d.Translate(5,5,5));
        Assert.Equal(BodyPairRelation.Contained,both.Relation);Assert.Equal(16,both.OverlapVolumeMm3,6);
        var one=await Check(box,RigidTransform3d.Translate(5,5,5));
        Assert.Equal(BodyPairRelation.Interfering,one.Relation);Assert.Equal(8,one.OverlapVolumeMm3,6);
        var touching=await Check(box,RigidTransform3d.Translate(10,0,0));
        Assert.Equal(BodyPairRelation.Touching,touching.Relation);Assert.Equal(0,touching.OverlapVolumeMm3,6);
        var clear=await Check(box,RigidTransform3d.Translate(13,0,0));
        Assert.Equal(BodyPairRelation.Separated,clear.Relation);Assert.Equal(3,clear.DistanceMm,6);
        // A body mixing solids with a loose face is still refused.
        using var mixedShape=TwoCubes(40,withLooseFace:true);using var mixed=OcctGeometryBridge.StoreShape(mixedShape,assets);
        Assert.Equal(BodyKind.Compound,mixed.Geometry.Kind);
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.CheckInterferenceAsync(
            [Instance(box.Geometry,RigidTransform3d.Identity),Instance(mixed.Geometry,RigidTransform3d.Identity)],1e-7,assets));
    }
    private static global::OCCT.TopoDS_Shape TwoCubes(double apart,bool withLooseFace)
    {
        using var builder=new global::OCCT.TopoDS_Builder();using var compound=new global::OCCT.TopoDS_Compound();builder.MakeCompound(compound);
        var result=new global::OCCT.TopoDS_Shape(compound);
        foreach(double x in new[]{0,apart})
        {
            using var corner=new global::OCCT.gp_Pnt(x,0,0);using var maker=new global::OCCT.BRepPrimAPI_MakeBox(corner,2,2,2);
            using var solid=maker.Shape();builder.Add(result,solid);
        }
        if(withLooseFace)
        {
            using var corner=new global::OCCT.gp_Pnt(0,100,0);using var maker=new global::OCCT.BRepPrimAPI_MakeBox(corner,2,2,2);
            using var solid=maker.Shape();var faces=solid.GetFaces();builder.Add(result,faces[0]);foreach(var face in faces)face.Dispose();
        }
        return result;
    }
    [Fact] public async Task ReviewLimitsDuplicatesAndCancellationReleaseAssets()
    {
        var kernel=new OcctGeometryKernel();var assets=new MemoryAssetStore();using var box=await kernel.EvaluateAsync(new BoxRecipe(1,1,1,RigidTransform3d.Identity),assets);
        var first=Instance(box.Geometry,RigidTransform3d.Identity);
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.CheckInterferenceAsync([first,first],1e-7,assets));
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.CheckInterferenceAsync(Enumerable.Range(0,33).Select(_=>Instance(box.Geometry,RigidTransform3d.Identity)).ToArray(),1e-7,assets));
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.SectionAsync([first],new(Vector3d.Zero,0),assets));
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>kernel.SectionAsync([first],new(Vector3d.UnitZ,.5),assets,cancellation.Token));
        Assert.Equal(1,assets.Count);
    }
    [Fact] public async Task InterferenceUiLocatesPairAndInvalidatesAfterEditing()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Review"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Box"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(5,0,0)),"Tool"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.Selection.Replace(Inputs(session.Snapshot).Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)));
            await vm.Review.CheckInterferenceAsync();var pair=Assert.Single(vm.Review.InterferenceRows);
            // A click on the row shows the pair at once (2026-12-06), without "Locate".
            Assert.False(vm.Review.IsFiltered);vm.Review.SelectedInterference=pair;Assert.True(vm.Review.IsFiltered);Assert.Equal(2,vm.Selection.Items.Length);Assert.Single(vm.Review.InterferenceRows);
            vm.Review.SelectedInterference=null;vm.Review.SelectedInterference=pair;
            vm.Review.LocateInterferenceCommand.Execute(null);Assert.Equal(2,vm.Selection.Items.Length);Assert.Single(vm.Review.InterferenceRows);
            await session.ExecuteAsync(DocumentEdits.RenameBody(pair.Finding.First.BodyId,"Renamed"));Assert.Empty(vm.Review.InterferenceRows);
            // A new bookmark is numbered; a typed name is kept for that one, and the next is numbered again.
            vm.Camera=new CadCamera(new(0,0,100),Vector3d.Zero,new(0,1,0),.5,100,45,.1,1000,false,true);
            string Mark(int n)=>Cadoryx.Lang.Strings.Strings.ReviewBookmark+" "+n;
            Assert.Equal(Mark(1),vm.Review.BookmarkName);
            await vm.Review.SaveBookmarkCommand.ExecuteAsync(null);Assert.Equal(Mark(2),vm.Review.BookmarkName);
            vm.Review.BookmarkName="Front";await vm.Review.SaveBookmarkCommand.ExecuteAsync(null);Assert.Equal(Mark(3),vm.Review.BookmarkName);
            Assert.Equal(2,vm.Review.BookmarkRows.Count);Assert.Contains(vm.Review.BookmarkRows,b=>b.Name==Mark(1));Assert.Contains(vm.Review.BookmarkRows,b=>b.Name=="Front");
            await session.UndoAsync();await session.UndoAsync();Assert.Empty(vm.Review.BookmarkRows);Assert.Equal(Mark(1),vm.Review.BookmarkName);
        }
        finally{vm.Detach();}
    }
    [Fact] public async Task CliInterferenceReportPreservesInstanceIdentityAndDoesNotOverwrite()
    {
        using var files=new TestFiles();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Audit"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"A"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(5,0,0)),"B"));
        var input=files.PathFor("audit.cadoryx");await session.SaveAsync(new CadDocumentStorage(),input);var output=files.PathFor("audit.json");var errors=new StringWriter();
        Assert.Equal(0,await CadCommandLine.RunAsync(["interference",input,"--output",output],new StringWriter(),errors));
        using var json=JsonDocument.Parse(File.ReadAllText(output));var pairs=json.RootElement.GetProperty("report").GetProperty("pairs");
        Assert.Equal("Interfering",pairs[0].GetProperty("relation").GetString());Assert.Equal(500,pairs[0].GetProperty("overlapVolumeMm3").GetDouble(),5);
        Assert.Equal(1,await CadCommandLine.RunAsync(["interference",input,"--output",output],new StringWriter(),errors));
    }
    private static GeometryInstance Instance(GeometryAssetRef geometry,RigidTransform3d transform)=>new(new(DocumentId.New(),[ComponentSlotId.New()]),BodyId.New(),geometry,transform);
    private static GeometryInstance[] Inputs(DocumentSnapshot snapshot)=>CadScene.FromDocument(snapshot).Items.Select(i=>new GeometryInstance(i.Path,i.BodyId,i.Geometry,i.WorldTransform)).ToArray();
}
