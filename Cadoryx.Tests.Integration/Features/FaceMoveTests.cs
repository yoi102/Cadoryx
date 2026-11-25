using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Features;

/// <summary>Moving, turning and resizing picked faces of a solid.</summary>
public sealed class FaceMoveTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private sealed class Part:IAsyncDisposable
    {
        public CadDocumentSession Session {get;}=new(DocumentSnapshot.Create("Move"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        public DocumentSnapshot Doc=>Session.Snapshot;
        public CadBody Body=>Doc.Bodies.Values.Single();
        public FeatureDefinition Source=>Doc.Features[Body.Producer!.Value];
        public static async Task<Part> Create(GeometryRecipe recipe){var p=new Part();await p.Session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));return p;}
        public ExactTopologySelection[] Pick(Func<ModelBounds,OCCT.GeomAbs_SurfaceType,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Session.Assets);using var map=TopologySnapshot.Create(shape);
            return [..map.Topology.Where(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var f=map.CopySubshape(t.Selection);return choose(f.GetBoundingBox(),f.GetFaceSurfaceSnapshot().SurfaceType);})
                .Select(t=>new ExactTopologySelection(Doc.Id,Source.Id,Source.Result.Revision,Source.Result.AssetId,map.Fingerprint,t.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion))];
        }
        public async Task<FeatureDefinition> Move(FaceMove move,params ExactTopologySelection[] faces)
        {
            await Session.ExecuteAsync(new AddFaceFeatureCommand(Body.Id,new FaceOffsetRecipe(Body.Geometry,[..faces],0){Move=move},"Move"));Doc.Validate();
            return Doc.Features.Values.Single(f=>f.Recipe is FaceOffsetRecipe);
        }
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static bool Top(ModelBounds b,OCCT.GeomAbs_SurfaceType _)=>b.Minimum.Z>19.9;
    private static bool Cylinder(ModelBounds _,OCCT.GeomAbs_SurfaceType t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder;
    private static readonly BoxRecipe Block=new(40,30,20,RigidTransform3d.Identity);
    private static async Task<Part> Drilled(bool through=true)
    {
        var p=await Part.Create(Block);
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),6,through,through?0:8),"Hole"));return p;
    }

    [Fact]
    public async Task PlanesMoveByTheirNormalComponentAndKeepHistory()
    {
        await using var p=await Part.Create(Block);var top=p.Pick(Top).Single();
        var f=await p.Move(FaceMove.Translate(new(7,0,5)),top);Assert.Equal(40*30*25,f.Result.VolumeMm3,6);Assert.NotNull(f.TopologyHistory);
        Assert.Equal(Cadoryx.Kernel.Abstractions.Topology.HistoryResolutionStatus.Resolved,(await Kernel.TraceExactAsync(p.Doc,top,f.Id,p.Session.Assets)).Status);
        // Sliding a face along itself changes nothing and is refused; moving past the body is too.
        await using var q=await Part.Create(Block);var face=q.Pick(Top).Single();
        await Assert.ThrowsAsync<CadValidationException>(()=>q.Move(FaceMove.Translate(new(7,0,0)),face));
        await Assert.ThrowsAsync<CadValidationException>(()=>q.Move(FaceMove.Translate(new(0,0,-25)),face));
    }

    [Fact]
    public async Task RoundFacesTakeANewRadius()
    {
        await using var hole=await Drilled();var f=await hole.Move(FaceMove.NewRadius(5),hole.Pick(Cylinder).Single());
        Assert.Equal(24000-Math.PI*25*20,f.Result.VolumeMm3,6);
        await using var shaft=await Part.Create(new CylinderRecipe(10,30,RigidTransform3d.Identity));
        Assert.Equal(Math.PI*64*30,(await shaft.Move(FaceMove.NewRadius(8),shaft.Pick(Cylinder).Single())).Result.VolumeMm3,6);
        await using var ball=await Part.Create(new SphereRecipe(10,RigidTransform3d.Identity));
        Assert.Equal(4d/3*Math.PI*1728,(await ball.Move(FaceMove.NewRadius(12),ball.Pick((_,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere).Single())).Result.VolumeMm3,4);
        await using var box=await Drilled();
        await Assert.ThrowsAsync<CadValidationException>(()=>box.Move(FaceMove.NewRadius(5),box.Pick(Top).Single()));
        await Assert.ThrowsAsync<CadValidationException>(()=>box.Move(FaceMove.NewRadius(3),box.Pick(Cylinder).Single()));
    }

    [Theory][InlineData(10)][InlineData(-10)]
    public async Task APlaneTurnsAboutALineOfItsOwn(double degrees)
    {
        // Turning the top about its edge y = 0: the far side rises or sinks by 30·tan.
        await using var p=await Part.Create(Block);double angle=degrees*Math.PI/180;
        var f=await p.Move(FaceMove.Rotate(new(0,0,20),new(1,0,0),angle),p.Pick(Top).Single());
        Assert.Equal(24000+40*30*30*Math.Tan(angle)/2,f.Result.VolumeMm3,5);
        await using var q=await Part.Create(Block);var top=q.Pick(Top).Single();
        // An axis off the face, and a turn that would leave the body.
        await Assert.ThrowsAsync<CadValidationException>(()=>q.Move(FaceMove.Rotate(new(0,0,5),new(1,0,0),.1),top));
    }

    [Fact]
    public async Task AHoleMovesAndTurnsAsAFeature()
    {
        await using var p=await Drilled();var f=await p.Move(FaceMove.Translate(new(15,8,0)),p.Pick(Cylinder).Single());
        Assert.Equal(24000-Math.PI*9*20,f.Result.VolumeMm3,6);var wall=p.Pick(Cylinder).Single();
        using(var shape=OcctGeometryBridge.ReadShape(f.Result,p.Session.Assets))using(var map=TopologySnapshot.Create(shape)){using var face=map.CopySubshape(map.Select(wall.FullTopologyIndex));var b=face.GetBoundingBox();Assert.Equal(22,b.Minimum.X,3);Assert.Equal(21,b.Maximum.Y,3);}
        // A blind hole with its bottom turns about the middle of the block.
        await using var blind=await Drilled(false);var faces=blind.Pick((b,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder||b.Maximum.Z<12.1&&b.Minimum.Z>11.9);Assert.Equal(2,faces.Length);
        Assert.Equal(24000-Math.PI*9*8,(await blind.Move(FaceMove.Rotate(new(20,15,0),Vector3d.UnitZ,Math.PI/2),faces)).Result.VolumeMm3,6);
        // Out of the block, partly out of it, or lifted off its opening: refused.
        foreach(var bad in new[]{FaceMove.Translate(new(100,0,0)),FaceMove.Translate(new(-8,0,0)),FaceMove.Translate(new(0,0,-3))})
        {await using var q=await Drilled(false);var picked=q.Pick((b,t)=>t==OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder||b.Maximum.Z<12.1&&b.Minimum.Z>11.9);await Assert.ThrowsAsync<CadValidationException>(()=>q.Move(bad,picked));}
    }

    [Fact]
    public async Task ABossMovesWithItsWalls()
    {
        await using var p=await Part.Create(Block);
        await p.Session.ExecuteAsync(new AddExtrusionCommand(new ExtrudeRecipe(new SketchProfile([new(0,0),new(6,0),new(6,6),new(0,6)]),5,RigidTransform3d.Translate(5,5,20),new(Operation:ExtrusionOperation.Fuse,Source:p.Body.Geometry)),"Boss",targetBody:p.Body.Id));
        var boss=p.Pick((b,_)=>b.Maximum.Z>20.1);Assert.Equal(5,boss.Length);
        var f=await p.Move(FaceMove.Translate(new(20,10,0)),boss);Assert.Equal(24000+180,f.Result.VolumeMm3,6);Assert.Equal(25,f.Result.Bounds.Max.Z,5);
    }

    [Fact]
    public async Task MovesPersistUndoAndTakeParameters()
    {
        await using var p=await Drilled();var f=await p.Move(FaceMove.NewRadius(5),p.Pick(Cylinder).Single());var after=p.Doc;
        await p.Session.UndoAsync();await p.Session.RedoAsync();Assert.Same(after,p.Doc);
        using var files=new TestFiles();var path=files.PathFor("move.cadoryx");await p.Session.SaveAsync(new CadDocumentStorage(),path);
        Assert.Contains(ExtendedModelingCapability.FaceMoves,CadoryxArchive.Manifest(path).RequiredCapabilities);Assert.Equal("0.7.21",CadoryxArchive.Manifest(path).ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,p.Session.Assets))Assert.Equal(((FaceOffsetRecipe)f.Recipe).Move,((FaceOffsetRecipe)loaded.Snapshot.Features[f.Id].Recipe).Move);
        var recipe=(FaceOffsetRecipe)p.Doc.Features[f.Id].Recipe;
        await p.Session.ExecuteAsync(new RecomputeCommand(f.Id,recipe with{Move=FaceMove.NewRadius(4)}));Assert.Equal(24000-Math.PI*16*20,p.Doc.Features[f.Id].Result.VolumeMm3,6);
        foreach(var bad in new[]{recipe with{Distance=1},recipe with{Move=FaceMove.NewRadius(-1)},recipe with{Move=FaceMove.Translate(Vector3d.Zero)},recipe with{Move=FaceMove.Rotate(Vector3d.Zero,new(2,0,0),1)},recipe with{Move=new(FaceMoveKind.Radius,new(1,0,0),Vector3d.Zero,Vector3d.UnitZ,0,1)}})
            Assert.Throws<CadValidationException>(bad.Validate);
    }

    [Fact]
    public async Task TheEditorAuthorsEveryKindOfMove()
    {
        await using var p=await Drilled();var document=new CadDocumentViewModel(p.Session,Kernel,new CadMessageLog());var wall=p.Pick(Cylinder).Single();
        await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.OffsetFaces))
        {
            editor.SelectedSource=editor.Sources.Single();editor.PickExact(wall);Assert.True(editor.IsMoveOffset);
            editor.MoveKind=FaceMoveKind.Radius;editor.NewRadius=4;Assert.True(editor.IsMoveRadius);Assert.False(editor.IsMoveOffset);Assert.Equal(FaceMove.NewRadius(4),((FaceOffsetRecipe)editor.BuildRecipe()).Move);
            editor.MoveKind=FaceMoveKind.Rotate;editor.TurnDegrees=90;editor.TurnX=20;editor.TurnY=15;Assert.Equal(Math.PI/2,((FaceOffsetRecipe)editor.BuildRecipe()).Move!.Angle,12);
            editor.MoveKind=FaceMoveKind.Translate;editor.MoveX=15;
            await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.HasCandidate,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
        }
        var made=p.Doc.Features.Values.Single(f=>f.Recipe is FaceOffsetRecipe);Assert.Equal(FaceMove.Translate(new(15,0,0)),((FaceOffsetRecipe)made.Recipe).Move);
        await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.OffsetFaces,made.Id)){Assert.Equal(FaceMoveKind.Translate,editor.MoveKind);Assert.Equal(15,editor.MoveX);}
        document.Detach();
    }
}
