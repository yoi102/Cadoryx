using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

public sealed class ExtrusionUpToTests
{
    private static SketchProfile Square=>new([new(0,0),new(2,0),new(2,2),new(0,2)]);
    // A "C" section in XZ (base z∈[0,2], overhang z∈[8,10], wall x∈[8,10]) swept over y∈[-10,0]: 520 mm³.
    private static ExtrudeRecipe CTarget=>new(new([new(0,0),new(10,0),new(10,10),new(0,10),new(0,8),new(8,8),new(8,2),new(0,2)]),10,
        new RigidTransform3d(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0)));

    private static async Task<(CadDocumentSession Session,CadBody Body)> Target(string name,GeometryRecipe? recipe=null)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create(name),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe??CTarget,"Target"));
        var body=session.Snapshot.Bodies.Values.Single();
        return (session,body);
    }

    [Fact]
    public async Task UpToNextBossStopsAtTheFirstFaceAhead()
    {
        var (session,body)=await Target("Next boss",CTarget);
        await using var _=session;
        Assert.Equal(520,body.Geometry.VolumeMm3,5);
        var recipe=new ExtrudeRecipe(Square,0,RigidTransform3d.Translate(2,-6,2),new(Operation:ExtrusionOperation.Fuse,Source:body.Geometry,Termination:ExtrusionTermination.Next));
        await session.ExecuteAsync(new AddExtrusionCommand(recipe,"Boss",targetBody:body.Id));
        var result=session.Snapshot.Bodies.Values.Single().Geometry;
        Assert.Equal(520+2*2*6,result.VolumeMm3,5);
        Assert.Equal(10,result.Bounds.Max.Z,5);
        var files=new TestFiles();using(files)
        {
            string path=files.PathFor("next.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
            var saved=(ExtrudeRecipe)loaded.Snapshot.Features.Values.Single(f=>f.Name=="Boss").Recipe;
            Assert.Equal(ExtrusionTermination.Next,saved.Options!.Termination);
        }
    }

    [Fact]
    public async Task UpToNextCutRemovesOnlyTheFirstWall()
    {
        var (session,body)=await Target("Next cut",CTarget);
        await using var _=session;
        var recipe=new ExtrudeRecipe(Square,0,RigidTransform3d.Translate(2,-6,10),new(ExtrusionSide.Negative,Operation:ExtrusionOperation.Cut,Source:body.Geometry,Termination:ExtrusionTermination.Next));
        await session.ExecuteAsync(new AddExtrusionCommand(recipe,"Pocket",targetBody:body.Id));
        Assert.Equal(520-2*2*2,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,5);
    }

    [Fact]
    public async Task UpToNextRejectsOpenSpaceAndNewBodies()
    {
        var (session,body)=await Target("Open",new BoxRecipe(10,10,5,RigidTransform3d.Identity));
        await using var _=session;var before=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new AddExtrusionCommand(
            new(Square,0,RigidTransform3d.Translate(2,2,5),new(Operation:ExtrusionOperation.Fuse,Source:body.Geometry,Termination:ExtrusionTermination.Next)),"Nothing",targetBody:body.Id)));
        Assert.Same(before,session.Snapshot);
        Assert.Throws<CadValidationException>(()=>new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,new(Termination:ExtrusionTermination.Next)).Validate());
        Assert.Throws<CadValidationException>(()=>new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,new(Termination:ExtrusionTermination.Vertex)).Validate());
    }

    [Theory][InlineData(ExtrusionSide.Positive,7,28)][InlineData(ExtrusionSide.Negative,-3,12)]
    public async Task UpToVertexStopsOnThePlaneThroughThePoint(ExtrusionSide side,double z,double volume)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        using(var r=await kernel.EvaluateAsync(new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,
            new(side,Termination:ExtrusionTermination.Vertex,LimitPlane:RigidTransform3d.Translate(40,-25,z))),assets))
        {
            Assert.Equal(volume,r.Geometry.VolumeMm3,5);
            Assert.Equal(z,side==ExtrusionSide.Positive?r.Geometry.Bounds.Max.Z:r.Geometry.Bounds.Min.Z,4);
        }
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.EvaluateAsync(new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,
            new(side,Termination:ExtrusionTermination.Vertex,LimitPlane:RigidTransform3d.Translate(0,0,-z))),assets));
        Assert.Equal(0,assets.Count);
    }
}
