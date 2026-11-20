using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Shape=global::OCCT.TopoDS_Shape;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Surfaces;

public sealed class SurfaceEditTests
{
    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public OcctGeometryKernel Kernel {get;}=new();
        public CadDocumentSession Session {get;}
        public Fixture()=>Session=new(DocumentSnapshot.Create("Surfaces"),Assets,Kernel,new InlineSessionDispatcher());
        public async Task<CadBody> Import(Shape shape,string name)
        {
            using var stored=OcctGeometryBridge.StoreShape(shape,Assets);
            await Session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(stored.Geometry),name));
            return Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
        }
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    private static Shape Box(double x=10,double y=10,double z=10,double ox=0)
    {
        using var maker=new global::OCCT.BRepPrimAPI_MakeBox(x,y,z);using var box=maker.Shape();
        using var at=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(ox,0,0));return box.Transformed(at);
    }
    /// <summary>Box faces split into the top (max Z) face and the other five.</summary>
    private static (Shape Top,Shape[] Others) Faces()
    {
        using var box=Box();var faces=box.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var top=faces.Single(f=>f.GetBoundingBox().Minimum.Z>9.999);
        return (top,faces.Where(f=>!ReferenceEquals(f,top)).ToArray());
    }
    private static Shape Compound(IEnumerable<Shape> shapes)
    {
        using var builder=new global::OCCT.BRep_Builder();var compound=new global::OCCT.TopoDS_Compound();builder.MakeCompound(compound);
        foreach(var shape in shapes)builder.Add(compound,shape);return compound;
    }
    private static Shape Sewn(IEnumerable<Shape> shapes)
    {
        using var sewing=global::OCCT.Handle_BRepBuilderAPI_Sewing.Create(1e-6);foreach(var shape in shapes)sewing.Add(shape);
        sewing.Perform();return sewing.SewedShape();
    }

    [Fact]
    public async Task SewingClosesSheetsIntoASolidWithUndoAndStorage()
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)using(var open=Compound(rest))
        {
            var openBody=await f.Import(open,"Open");var lid=await f.Import(top,"Lid");
            Assert.Equal(BodyKind.Sheet,openBody.Geometry.Kind);
            var before=f.Session.Snapshot;
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Sew,[openBody.Id,lid.Id],0.001,1,"Closed"));
            var body=Assert.Single(f.Session.Snapshot.Bodies.Values);
            Assert.Equal(BodyKind.Solid,body.Geometry.Kind);Assert.Equal(1000,body.Geometry.VolumeMm3,4);
            var committed=f.Session.Snapshot;
            await f.Session.UndoAsync();Assert.Same(before,f.Session.Snapshot);await f.Session.RedoAsync();Assert.Same(committed,f.Session.Snapshot);
            using var files=new TestFiles();var path=files.PathFor("sew.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,f.Assets);
            var recipe=Assert.IsType<SurfaceEditRecipe>(loaded.Snapshot.Features.Values.Single(x=>x.Name=="Closed").Recipe);
            Assert.Equal((SurfaceEditOperation.Sew,0.001,1,2),(recipe.Operation,recipe.Value,recipe.Option,recipe.Inputs.Length));
        }
        foreach(var face in rest)face.Dispose();
    }

    [Fact]
    public async Task SewingIntoSolidRejectsOpenShells()
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)using(var open=Compound(rest))
        {
            var body=await f.Import(open,"Open");var before=f.Session.Snapshot;
            await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Sew,[body.Id],0.001,1,"Bad")));
            Assert.Same(before,f.Session.Snapshot);
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Sew,[body.Id],0.001,0,"Shell"));
            Assert.Equal(BodyKind.Sheet,f.Session.Snapshot.Bodies.Values.Single().Geometry.Kind);
        }
        foreach(var face in rest)face.Dispose();
    }

    [Fact]
    public async Task FillCapsTheOpenBoundaryAndTheResultSewsShut()
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)using(var shell=Sewn(rest))
        {
            var body=await f.Import(shell,"Open");
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Fill,[body.Id],0,0,"Capped"));
            var capped=f.Session.Snapshot.Bodies.Values.Single();
            Assert.Equal(10,capped.Geometry.Bounds.Max.Z,4);
            await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Fill,[capped.Id],0,1,"Too far")));
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Sew,[capped.Id],0.01,1,"Solid"));
            Assert.Equal(1000,f.Session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,2);
        }
        foreach(var face in rest)face.Dispose();
    }

    [Theory][InlineData(false,0,5)][InlineData(true,5,10)]
    public async Task TrimKeepsTheChosenSideAndRetainsTheTool(bool inside,double minX,double maxX)
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)using(var tool=Box(10,20,30,5))
        {
            var sheet=await f.Import(top,"Sheet");var cutter=await f.Import(tool,"Tool");
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Trim,[sheet.Id,cutter.Id],0,inside?1:0,"Trimmed"));
            var bodies=f.Session.Snapshot.Bodies.Values.ToArray();
            Assert.Equal(2,bodies.Length);Assert.Contains(bodies,b=>b.Id==cutter.Id);
            var trimmed=bodies.Single(b=>b.Name=="Trimmed").Geometry;
            Assert.Equal(BodyKind.Sheet,trimmed.Kind);Assert.Equal(minX,trimmed.Bounds.Min.X,4);Assert.Equal(maxX,trimmed.Bounds.Max.X,4);
            var feature=f.Session.Snapshot.Features.Values.Single(x=>x.Name=="Trimmed");Assert.Equal(2,feature.Inputs.Length);
        }
        foreach(var face in rest)face.Dispose();
    }

    /// <summary>The tool box's x = 5 face has an outward (−x) normal, so a sheet tool keeps the same side as the solid tool.</summary>
    [Theory][InlineData(false,0,5)][InlineData(true,5,10)]
    public async Task TrimBySheetKeepsTheSideItsNormalPointsTo(bool behind,double minX,double maxX)
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)using(var box=Box(10,20,30,5))
        {
            var boxFaces=box.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            var wall=boxFaces.Single(x=>x.GetBoundingBox().Maximum.X<5.001);
            var sheet=await f.Import(top,"Sheet");var cutter=await f.Import(wall,"Wall");
            foreach(var face in boxFaces)face.Dispose();
            Assert.Equal(BodyKind.Sheet,cutter.Geometry.Kind);
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Trim,[sheet.Id,cutter.Id],0,behind?1:0,"Trimmed"));
            var trimmed=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Trimmed").Geometry;
            Assert.Equal(BodyKind.Sheet,trimmed.Kind);Assert.Equal(minX,trimmed.Bounds.Min.X,4);Assert.Equal(maxX,trimmed.Bounds.Max.X,4);
            Assert.Contains(f.Session.Snapshot.Bodies.Values,b=>b.Id==cutter.Id);
        }
        foreach(var face in rest)face.Dispose();
        using(var far=Box(1,1,1,50))
        {
            var faces=far.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            var miss=await f.Import(faces[0],"Miss");foreach(var face in faces)face.Dispose();
            var sheet=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Trimmed");
            await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Trim,[sheet.Id,miss.Id],0,0,"Bad")));
        }
    }

    /// <summary>The top rim (boundary 1) of a 45° frustum wall: a G0 cap is the flat disc, G1/G2 caps continue the slope inward and rise above it.
    /// A vertical tube wall cannot be met tangentially by the plate patch, so a tangent fill there is refused.</summary>
    [Theory][InlineData(0)][InlineData(1)][InlineData(2)]
    public async Task FillContinuityFollowsTheAdjacentSheet(int continuity)
    {
        await using var f=new Fixture();
        using var maker=new global::OCCT.BRepPrimAPI_MakeCone(10,5,5);using var cone=maker.Shape();
        var faces=cone.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var wall=faces.Single(x=>x.GetBoundingBox().Maximum.Z-x.GetBoundingBox().Minimum.Z>1);
        var body=await f.Import(wall,"Wall");foreach(var face in faces)face.Dispose();
        await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Fill,[body.Id],continuity,1,"Capped"));
        var bounds=f.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds;
        Assert.Equal(0,bounds.Min.Z,2);Assert.Equal(10,bounds.Max.X,2);Assert.Equal(-10,bounds.Min.X,2);
        if(continuity==0)Assert.Equal(5,bounds.Max.Z,3);else Assert.True(bounds.Max.Z>5.5,$"cap top {bounds.Max.Z}");
        if(continuity==0)return;
        using var tubeMaker=new global::OCCT.BRepPrimAPI_MakeCylinder(5,10);using var cylinder=tubeMaker.Shape();
        var tubeFaces=cylinder.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var tube=tubeFaces.Single(x=>x.GetBoundingBox().Maximum.Z-x.GetBoundingBox().Minimum.Z>1);
        var tubeBody=await f.Import(tube,"Tube");foreach(var face in tubeFaces)face.Dispose();
        var before=f.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Fill,[tubeBody.Id],continuity,0,"Steep")));
        Assert.Same(before,f.Session.Snapshot);
    }

    [Fact]
    public async Task ExtendGrowsASingleFaceOnTheChosenSides()
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        using(top)
        {
            var sheet=await f.Import(top,"Sheet");
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Extend,[sheet.Id],2,SurfaceEditRecipe.AllSides,"Grown"));
            var bounds=f.Session.Snapshot.Bodies.Values.Single().Geometry.Bounds;
            Assert.Equal(-2,bounds.Min.X,3);Assert.Equal(12,bounds.Max.X,3);Assert.Equal(-2,bounds.Min.Y,3);Assert.Equal(12,bounds.Max.Y,3);
        }
        foreach(var face in rest)face.Dispose();
        using(var solid=Box())
        {
            var body=await f.Import(solid,"Solid");
            await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Extend,[body.Id],2,1,"Bad")));
        }
    }

    /// <summary>An open box (no lid) grows its four walls upward; the bottom, whose edges are all shared, keeps its size.</summary>
    [Fact]
    public async Task ExtendGrowsEveryFreeSideOfAMultiFaceSheet()
    {
        await using var f=new Fixture();var (top,rest)=Faces();top.Dispose();
        using(var open=Sewn(rest))
        {
            var sheet=await f.Import(open,"Open box");
            await f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Extend,[sheet.Id],3,SurfaceEditRecipe.FreeBoundary,"Taller"));
            var geometry=f.Session.Snapshot.Bodies.Values.Single().Geometry;
            Assert.Equal(BodyKind.Sheet,geometry.Kind);
            Assert.Equal(13,geometry.Bounds.Max.Z,4);Assert.Equal(0,geometry.Bounds.Min.Z,4);
            Assert.Equal(0,geometry.Bounds.Min.X,4);Assert.Equal(10,geometry.Bounds.Max.X,4);
            using var shape=OcctGeometryBridge.ReadShape(geometry,f.Assets);
            Assert.Equal(1,NativeBrep.CountUnique(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_SHELL));
            Assert.Equal(5,NativeBrep.CountUnique(shape,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE));
            Assert.Equal(100+4*10*13,shape.InspectProperties(MassPropertyKind.Area).Mass,4);
            // The walls stay joined along their extended vertical edges: the only free edges are the four new rims.
            using var adjacency=shape.GetTopologyAdjacency(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE,global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            Assert.Equal(4,Enumerable.Range(0,adjacency.Items.Count).Count(i=>adjacency.GetAncestorIndices(i).Length==1));
        }
        foreach(var face in rest)face.Dispose();
        // A face with a hole would lose its trimming, so it is refused.
        using(var box=Box())using(var maker=new global::OCCT.BRepPrimAPI_MakeCylinder(2,20))using(var cylinder=maker.Shape())
        using(var at=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(5,5,-5)))using(var placed=cylinder.Transformed(at))using(var holed=box.Cut(placed))
        {
            var faces=holed.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
            try
            {
                var plate=await f.Import(faces.Single(x=>x.GetBoundingBox().Minimum.Z>9.999),"Plate");
                var before=f.Session.Snapshot;
                await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Extend,[plate.Id],1,SurfaceEditRecipe.FreeBoundary,"Bad")));
                Assert.Same(before,f.Session.Snapshot);
            }
            finally{foreach(var face in faces)face.Dispose();}
        }
    }

    [Fact]
    public async Task RepairPreviewReportsAndCommitsOnlyOnConfirm()
    {
        await using var f=new Fixture();
        using(var solid=Box())await f.Import(solid,"Solid");
        var vm=new CadDocumentViewModel(f.Session,f.Kernel,new CadMessageLog());
        try
        {
            await using var editor=new SurfaceEditorViewModel(vm,f.Kernel,SurfaceEditOperation.Repair);
            Assert.NotNull(editor.SelectedBody);
            var before=f.Session.Snapshot;
            await editor.PreviewCommand.ExecuteAsync(null);
            Assert.True(editor.CanConfirm,editor.Status);
            Assert.Contains("valid True→True",editor.Report);
            Assert.Same(before,f.Session.Snapshot);
            await editor.ConfirmCommand.ExecuteAsync(null);
            var repaired=f.Session.Snapshot.Bodies.Values.Single();
            Assert.Equal(1000,repaired.Geometry.VolumeMm3,4);
            Assert.IsType<SurfaceEditRecipe>(f.Session.Snapshot.Features[repaired.Producer!.Value].Recipe);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }

    [Fact]
    public async Task EditorOffersSheetToolsAndPreviewsATangentFill()
    {
        await using var f=new Fixture();
        using var maker=new global::OCCT.BRepPrimAPI_MakeCone(10,5,5);using var cone=maker.Shape();
        var faces=cone.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE);
        var wall=await f.Import(faces.Single(x=>x.GetBoundingBox().Maximum.Z-x.GetBoundingBox().Minimum.Z>1),"Wall");
        var lid=await f.Import(faces.First(x=>x.GetBoundingBox().Maximum.Z-x.GetBoundingBox().Minimum.Z<=1),"Lid");
        foreach(var face in faces)face.Dispose();
        var vm=new CadDocumentViewModel(f.Session,f.Kernel,new CadMessageLog());
        try
        {
            await using var editor=new SurfaceEditorViewModel(vm,f.Kernel,SurfaceEditOperation.Trim);
            Assert.Contains(editor.Tools,t=>t.Body==lid.Id&&t.Kind==BodyKind.Sheet);
            Assert.Equal(3,editor.Continuities.Count);
            editor.Operation=SurfaceEditOperation.Fill;editor.SelectedBody=editor.Bodies.Single(b=>b.Body==wall.Id);
            editor.FillContinuity=1;editor.BoundaryIndex=1;
            Assert.True(editor.IsFill);
            var before=f.Session.Snapshot;
            await editor.PreviewCommand.ExecuteAsync(null);
            Assert.True(editor.CanConfirm,editor.Status);
            Assert.Contains("with G1 constraints",editor.Report);
            Assert.Same(before,f.Session.Snapshot);
            await editor.ConfirmCommand.ExecuteAsync(null);
            var recipe=Assert.IsType<SurfaceEditRecipe>(f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is SurfaceEditRecipe).Recipe);
            Assert.Equal((SurfaceEditOperation.Fill,1.0,1),(recipe.Operation,recipe.Value,recipe.Option));
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }


    [Fact]
    public void RecipeValidationRejectsWrongArity()
    {
        var g=new GeometryAssetRef(new AssetId(new string((char)0x61,64)),GeometryRevisionId.New(),BodyKind.Sheet,new(Vector3d.Zero,new(1,1,1)),0);
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Trim,[g],0,0).Validate());
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Sew,[g],0,0).Validate());
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Extend,[g],1,0).Validate());
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Fill,[g],3,0).Validate());
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Extend,[g],1,17).Validate());
        new SurfaceEditRecipe(SurfaceEditOperation.Extend,[g],1,SurfaceEditRecipe.FreeBoundary).Validate();
        new SurfaceEditRecipe(SurfaceEditOperation.Fill,[g],2,0).Validate();
        new SurfaceEditRecipe(SurfaceEditOperation.Repair,[g],0.01,0).Validate();
    }

    [Fact]
    public async Task AControlPointMovesAlongTheNormalAndTheFaceFollows()
    {
        await using var f=new Fixture();var (top,rest)=Faces();
        foreach(var face in rest)face.Dispose();
        using(top)
        {
            var sheet=await f.Import(top,"Lid");
            var command=new SurfaceEditCommand(SurfaceEditOperation.Deform,[sheet.Id],3,0,"Raised");
            await f.Session.ExecuteAsync(command);
            var g=f.Session.Snapshot.Bodies.Values.Single().Geometry;
            Assert.Equal(BodyKind.Sheet,g.Kind);Assert.Equal(13,g.Bounds.Max.Z,4);Assert.Equal(10,g.Bounds.Min.Z,4);
            Assert.Contains(command.Diagnostics,d=>d.Code=="SURFACE.DEFORM");
            var raised=f.Session.Snapshot.Bodies.Values.Single();var before=f.Session.Snapshot;
            await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.Deform,[raised.Id],1,99,"Bad")));
            Assert.Same(before,f.Session.Snapshot);
        }
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.Deform,[f.Session.Snapshot.Bodies.Values.Single().Geometry],0,0).Validate());
    }

    [Fact]
    public async Task ContinuityAnalysisClassifiesSharedEdges()
    {
        await using var f=new Fixture();
        using(var box=Box())
        {
            var solid=await f.Import(box,"Box");
            var command=new SurfaceEditCommand(SurfaceEditOperation.Analyze,[solid.Id],0,0,"Analysis");
            using var edit=await command.PrepareAsync(new(f.Session.Snapshot,f.Session.Generation,f.Assets,f.Kernel),CancellationToken.None);
            Assert.Contains("0 G2, 0 G1, 12 G0 only, 0 open; 0 free edges",command.Diagnostics.Single(d=>d.Code=="SURFACE.CONTINUITY").Message);
        }
        // A folded tray joins its flat faces to the bends tangentially: those edges are G1 (the curvature jumps from 0 to 1/R).
        var tray=new SheetMetalRecipe([new(0,0),new(100,0),new(100,60),new(0,60)],2,1,0.44,[new(0,20),new(2,20)],RigidTransform3d.Identity);
        await f.Session.ExecuteAsync(new AddBodyCommand(tray,"Tray"));
        var trayBody=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Tray");
        var analysis=new SurfaceEditCommand(SurfaceEditOperation.Analyze,[trayBody.Id],0,0,"Tray analysis");
        using(await analysis.PrepareAsync(new(f.Session.Snapshot,f.Session.Generation,f.Assets,f.Kernel),CancellationToken.None))
        {
            var message=analysis.Diagnostics.Single(d=>d.Code=="SURFACE.CONTINUITY").Message;
            Assert.Contains("8 G1",message);Assert.Contains("0 open",message);
        }
        var vm=new CadDocumentViewModel(f.Session,f.Kernel,new CadMessageLog());
        try
        {
            await using var editor=new SurfaceEditorViewModel(vm,f.Kernel,SurfaceEditOperation.Analyze);
            editor.SelectedBody=editor.Bodies.Single(b=>b.Body==trayBody.Id);
            await editor.PreviewCommand.ExecuteAsync(null);
            Assert.Contains("G1",editor.Report);Assert.False(editor.CanConfirm);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }

    private static Shape PlaneSheet(double z,double slope=0,double from=-5,double to=15)
    {
        using var origin=new global::OCCT.gp_Pnt(0,0,z);using var normal=new global::OCCT.gp_Dir(-slope,0,1);using var plane=new global::OCCT.gp_Pln(origin,normal);
        using var maker=new global::OCCT.BRepBuilderAPI_MakeFace(plane,from,to,from,to);return maker.Shape();
    }

    /// <summary>The top of a 10 mm cube is replaced by higher, lower and tilted planes; the cube grows or is cut back to each.</summary>
    [Theory]
    [InlineData(13.0,0.0,1300.0)]
    [InlineData(7.0,0.0,700.0)]
    [InlineData(10.0,0.1,1050.0)]
    public async Task ReplaceFaceExtendsOrCutsTheSolidToTheNewSurface(double z,double slope,double volume)
    {
        await using var f=new Fixture();
        using var box=Box();using var sheet=PlaneSheet(z,slope);
        var solid=await f.Import(box,"Cube");var replacement=await f.Import(sheet,"New top");
        var command=new SurfaceEditCommand(SurfaceEditOperation.ReplaceFace,[solid.Id,replacement.Id],0,-1,"Replaced");
        await f.Session.ExecuteAsync(command);
        var result=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Replaced").Geometry;
        Assert.Equal(BodyKind.Solid,result.Kind);Assert.Equal(volume,result.VolumeMm3,3);
        Assert.Contains(f.Session.Snapshot.Bodies.Values,b=>b.Name=="New top");
        Assert.Contains(command.Diagnostics,d=>d.Code=="SURFACE.REPLACE");
    }

    [Fact]
    public async Task ReplaceFaceRefusesASheetThatDoesNotCoverTheFace()
    {
        await using var f=new Fixture();
        using var box=Box();using var patch=PlaneSheet(13,0,4,6);
        var solid=await f.Import(box,"Cube");var replacement=await f.Import(patch,"Patch");var before=f.Session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>f.Session.ExecuteAsync(new SurfaceEditCommand(SurfaceEditOperation.ReplaceFace,[solid.Id,replacement.Id],0,-1,"Bad")));
        Assert.Same(before,f.Session.Snapshot);
        var g=new GeometryAssetRef(new AssetId(new string((char)0x61,64)),GeometryRevisionId.New(),BodyKind.Solid,new(Vector3d.Zero,new(1,1,1)),1);
        Assert.Throws<CadValidationException>(()=>new SurfaceEditRecipe(SurfaceEditOperation.ReplaceFace,[g],0,-1).Validate());
    }
}
