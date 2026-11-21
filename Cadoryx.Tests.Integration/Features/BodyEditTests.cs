using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Features;

public sealed class BodyEditTests
{
    private static async Task<(CadDocumentSession Session,DefinitionId Part,MemoryAssetStore Assets)> Block()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        var session=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Block",part));
        return (session,part,assets);
    }
    private static CadBody Only(CadDocumentSession s)=>Assert.Single(s.Snapshot.Bodies.Values);

    [Fact]
    public async Task MoveConsumesTheBodyCopyKeepsItAndScaleMultipliesTheVolume()
    {
        var (session,_,_)=await Block();
        await using(session)
        {
            var block=Only(session);
            await session.ExecuteAsync(BodyEditCommands.Move(block.Id,RigidTransform3d.Translate(5,0,0),copy:false));
            var moved=Only(session);
            Assert.NotEqual(block.Id,moved.Id);Assert.Equal("Block",moved.Name);
            Assert.Equal(6000,moved.Geometry.VolumeMm3,6);
            Assert.IsType<TransformRecipe>(session.Snapshot.Features[moved.Producer!.Value].Recipe);

            await session.ExecuteAsync(BodyEditCommands.Move(moved.Id,RigidTransform3d.Translate(0,50,0),copy:true));
            Assert.Equal(2,session.Snapshot.Bodies.Count);
            Assert.Contains(session.Snapshot.Bodies.Values,b=>b.Name!="Block");

            await session.ExecuteAsync(BodyEditCommands.Scale(moved.Id,2,new(0,0,0)));
            Assert.Contains(session.Snapshot.Bodies.Values,b=>Math.Abs(b.Geometry.VolumeMm3-48000)<1e-3);
            await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.Scale(session.Snapshot.Bodies.Keys.First(),0,new(0,0,0))));

            // Deleting the scale brings the moved block back.
            var scaled=session.Snapshot.Bodies.Values.Single(b=>Math.Abs(b.Geometry.VolumeMm3-48000)<1e-3);
            await session.ExecuteAsync(new DeleteFeatureCommand(scaled.Producer!.Value));
            Assert.Contains(session.Snapshot.Bodies.Values,b=>b.Id==moved.Id);
        }
    }

    [Fact]
    public async Task SplitMakesOneBodyPerSideThatFollowTheSourceAndSurviveSaving()
    {
        var (session,part,assets)=await Block();
        await using(session)
        {
            var block=Only(session);var box=block.Producer!.Value;
            // A plane at z = 12 normal to +Z: 10x20x18 above, 10x20x12 below.
            await session.ExecuteAsync(BodyEditCommands.Split(block.Id,RigidTransform3d.Translate(0,0,12)));
            var parts=session.Snapshot.Bodies.Values.OrderBy(b=>b.Geometry.VolumeMm3).ToArray();
            Assert.Equal(2,parts.Length);Assert.Equal(2400,parts[0].Geometry.VolumeMm3,4);Assert.Equal(3600,parts[1].Geometry.VolumeMm3,4);
            await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.Split(parts[0].Id,RigidTransform3d.Translate(0,0,100))));

            // Editing the box recomputes both sides.
            await session.ExecuteAsync(new RecomputeCommand(box,new BoxRecipe(10,20,40,RigidTransform3d.Identity)));
            Assert.Equal(new[]{2400.0,5600.0},session.Snapshot.Bodies.Values.Select(b=>Math.Round(b.Geometry.VolumeMm3,3)).Order());

            using var files=new TestFiles();var path=files.PathFor("split.cadoryx");
            await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
            Assert.Equal(2,loaded.Snapshot.Features.Values.Count(f=>f.Recipe is SplitRecipe));
            Assert.Contains(loaded.Snapshot.Features.Values,f=>f.Recipe is SplitRecipe {KeepPositive:false});
        }
    }

    [Fact]
    public async Task MassPropertiesGiveTheCentreOfMassAndInertiaAboutIt()
    {
        var (session,_,assets)=await Block();
        await using(session)
        {
            var mass=await new OcctGeometryKernel().MeasureMassPropertiesAsync(Only(session).Geometry,assets);
            Assert.Equal(6000,mass.VolumeMm3,4);
            Assert.Equal(5,mass.CenterOfMass.X,6);Assert.Equal(10,mass.CenterOfMass.Y,6);Assert.Equal(15,mass.CenterOfMass.Z,6);
            // A box of mass m: Ixx = m(b²+c²)/12 about its centre.
            Assert.Equal(650000,mass.Ixx,1);Assert.Equal(500000,mass.Iyy,1);Assert.Equal(250000,mass.Izz,1);
            Assert.Equal(0,mass.Ixy,3);Assert.Equal(0,mass.Ixz,3);Assert.Equal(0,mass.Iyz,3);
        }
    }

    [Fact]
    public async Task ASketchFeatureCanCutFromOrAddToABody()
    {
        var (session,part,assets)=await Block();
        await using(session)
        {
            var block=Only(session);
            await session.ExecuteAsync(new SketchFeatureBooleanCommand(new AddBodyCommand(new BoxRecipe(2,2,30,RigidTransform3d.Identity),"Pocket",part),
                BooleanOperation.Cut,block.Id));
            Assert.Equal(6000-120,Only(session).Geometry.VolumeMm3,4);
            await session.ExecuteAsync(new SketchFeatureBooleanCommand(new AddBodyCommand(new BoxRecipe(10,20,5,RigidTransform3d.Translate(0,0,30)),"Boss",part),
                BooleanOperation.Fuse,Only(session).Id));
            Assert.Equal(6000-120+1000,Only(session).Geometry.VolumeMm3,4);
            await session.UndoAsync();
            Assert.Equal(6000-120,Only(session).Geometry.VolumeMm3,4);

            using var files=new TestFiles();var path=files.PathFor("scale.cadoryx");
            await session.ExecuteAsync(BodyEditCommands.Scale(Only(session).Id,0.5,new(1,2,3)));
            await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
            var scale=Assert.Single(loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<ScaleRecipe>());
            Assert.Equal(0.5,scale.Factor);Assert.Equal(new Vector3d(1,2,3),scale.Center);
        }
    }
}
