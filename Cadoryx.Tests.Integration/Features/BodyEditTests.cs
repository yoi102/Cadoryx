using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using System.Collections.Immutable;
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
            // A box that no longer reaches the plane leaves the upper side empty (its body goes) instead of failing the edit.
            await session.ExecuteAsync(new RecomputeCommand(box,new BoxRecipe(10,20,8,RigidTransform3d.Identity)));
            Assert.Contains(session.Snapshot.Features.Values,f=>f.Recipe is SplitRecipe&&f.Result.Kind==BodyKind.Empty&&!f.IsStale);
            Assert.Contains(session.Snapshot.Bodies.Values,b=>Math.Abs(b.Geometry.VolumeMm3-1600)<1e-3);
            await session.UndoAsync();

            using var files=new TestFiles();var path=files.PathFor("split.cadoryx");
            await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
            Assert.Equal(2,loaded.Snapshot.Features.Values.Count(f=>f.Recipe is SplitRecipe));
            Assert.Contains(loaded.Snapshot.Features.Values,f=>f.Recipe is SplitRecipe {KeepPositive:false});
        }
    }

    [Fact]
    public async Task DraftThinWallAndThickenAreFeaturesOnTheirBody()
    {
        var (session,part,assets)=await Block();
        await using(session)
        {
            // Thin wall: the 10x20 caps open, 1 mm walls stay: (10*20-8*18)*30.
            await session.ExecuteAsync(BodyEditCommands.ThinWall(Only(session).Id,RigidTransform3d.Identity,1));
            Assert.Equal(1680,Only(session).Geometry.VolumeMm3,3);
            await session.UndoAsync();
            // Draft: the four sides taper from z = 0, so the body is no longer a 6000 mmÂ³ prism.
            await session.ExecuteAsync(BodyEditCommands.SideDraft(Only(session).Id,RigidTransform3d.Identity,5*Math.PI/180));
            var drafted=Only(session);
            Assert.Equal(BodyKind.Solid,drafted.Geometry.Kind);Assert.NotEqual(6000,drafted.Geometry.VolumeMm3,1);
            Assert.IsType<SideDraftRecipe>(session.Snapshot.Features[drafted.Producer!.Value].Recipe);
            await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.SideDraft(drafted.Id,RigidTransform3d.Identity,0)));

            var sheet=new SweepRecipe(new(new([new(-1,-1),new(1,-1),new(1,1),new(-1,1)]),RigidTransform3d.Identity),
                new([new(new(0,0),new(0,10))],new(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0))),GuidedOutput.Sheet);
            await session.ExecuteAsync(new AddBodyCommand(sheet,"Tube",part));
            var tube=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Tube");
            Assert.Equal(BodyKind.Sheet,tube.Geometry.Kind);
            // OCCT cannot thicken this closed, sharp-cornered tube into a valid solid: it is refused and nothing changes
            // (single faces thicken correctly, see ThickenKernelTests).
            var beforeThicken=session.Snapshot;
            var refused=await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(BodyEditCommands.Thicken(tube.Id,1)));
            Assert.Contains("thick",refused.Message,StringComparison.OrdinalIgnoreCase);Assert.Same(beforeThicken,session.Snapshot);

            using var files=new TestFiles();var path=files.PathFor("walls.cadoryx");
            await session.SaveAsync(new CadDocumentStorage(),path);
            using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
            Assert.Contains(loaded.Snapshot.Features.Values,f=>f.Recipe is SideDraftRecipe);
        }
    }

    [Fact]
    public async Task AGridIsARowRepeatedAtRightAngles()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();
        await using var session=new CadDocumentSession(initial,assets,new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Identity),"Pin",part));
        var pin=Only(session);
        static System.Collections.Immutable.ImmutableArray<Guid> Ids(int n)=>Enumerable.Range(0,n).Select(_=>Guid.NewGuid()).ToImmutableArray();
        var row=new RepetitionRecipe(pin.Geometry,RepetitionKind.Linear,RigidTransform3d.Identity,3,5,Ids(3));
        var columns=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new(0,0,1),Math.PI/2));
        await session.ExecuteAsync(new ChainedCommand(new AddRepetitionCommand(pin.Id,row,"Grid"),(a,b)=>
        {
            var made=ChainedCommand.NewBody(a,b);
            return new AddRepetitionCommand(made,new RepetitionRecipe(b.Bodies[made].Geometry,RepetitionKind.Linear,columns,2,4,Ids(2)),"Grid 2");
        }));
        var grid=Only(session);
        Assert.Equal(6,grid.Geometry.VolumeMm3,6);
        var size=grid.Geometry.Bounds.Max-grid.Geometry.Bounds.Min;
        Assert.Equal(11,size.X,6);Assert.Equal(5,size.Y,6);Assert.Equal(1,size.Z,6);
        await session.UndoAsync();
        Assert.Equal(pin.Id,Only(session).Id);
    }

    [Fact]
    public async Task AChainedFeatureIsOneUndoStep()
    {
        var (session,part,_)=await Block();
        await using(session)
        {
            var before=session.Snapshot;
            await session.ExecuteAsync(new ChainedCommand(new AddBodyCommand(new BoxRecipe(4,4,4,RigidTransform3d.Translate(20,0,0)),"Post",part),
                (a,b)=>BodyEditCommands.ThinWall(ChainedCommand.NewBody(a,b),RigidTransform3d.Identity,0.5)));
            var post=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Post");
            Assert.Equal((16-9)*4,post.Geometry.VolumeMm3,3);
            Assert.Equal(2,session.Snapshot.Features.Count-before.Features.Count);
            await session.UndoAsync();
            Assert.Equal(before.StateId,session.Snapshot.StateId);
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
            // A box of mass m: Ixx = m(bÂ²+cÂ²)/12 about its centre.
            Assert.Equal(650000,mass.Ixx,1);Assert.Equal(500000,mass.Iyy,1);Assert.Equal(250000,mass.Izz,1);
            Assert.Equal(0,mass.Ixy,3);Assert.Equal(0,mass.Ixz,3);Assert.Equal(0,mass.Iyz,3);
        }
    }

    [Fact]
    public async Task TheInertiaTensorCarriesTheProductsOfInertiaNegated()
    {
        // An L of a 20x10 and a 10x10 block (10 deep): ∫(x-cx)(y-cy) dV = -100000/3 mm⁵; the tensor entry is its negative.
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(20,10,10,RigidTransform3d.Identity),"A",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(0,10,0)),"B",part));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse,session.Snapshot.Bodies.Keys.ToArray()));
        var mass=await kernel.MeasureMassPropertiesAsync(session.Snapshot.Bodies.Values.Single(b=>b.IsVisible).Geometry,assets);
        Assert.Equal(3000,mass.VolumeMm3,4);Assert.Equal(25.0/3,mass.CenterOfMass.X,6);Assert.Equal(25.0/3,mass.CenterOfMass.Y,6);
        Assert.Equal(100000.0/3,mass.Ixy,2);Assert.Equal(0,mass.Ixz,3);Assert.Equal(0,mass.Iyz,3);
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

    [Fact]
    public async Task EditsOfAnImportedOccurrenceBodyReopenWithTheirOccurrenceTable()
    {
        // A STEP-style import keeps an occurrence table with its geometry; the new edit features must carry it through a file.
        using var files=new TestFiles();var path=files.PathFor("occurrences.cadoryx");
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        using var box=Cadoryx.NativeFixtures.NativePrimitiveFixtures.CreateBox(10,20,30);
        using var stored=OcctGeometryBridge.StoreShapeWithOccurrences(box,assets);
        Assert.NotNull(stored.Geometry.SerializedOccurrences);
        var (snapshot,part)=TestDocuments.SinglePart();var feature=FeatureId.New();var body=BodyId.New();
        var definition=(PartDefinition)snapshot.Definitions[part];
        snapshot=snapshot with
        {
            Definitions=snapshot.Definitions.SetItem(part,definition with{Bodies=definition.Bodies.Add(body),Features=definition.Features.Add(feature)}),
            Bodies=snapshot.Bodies.Add(body,new(body,part,"Imported",stored.Geometry,feature,snapshot.Layers.Keys.First(),new())),
            Features=snapshot.Features.Add(feature,new(feature,part,"Imported",new ImportedRecipe(stored.Geometry),[],body,stored.Geometry))
        };
        await using(var session=new CadDocumentSession(snapshot,assets,kernel,new InlineSessionDispatcher()))
        {
            await session.ExecuteAsync(BodyEditCommands.Scale(body,2,Vector3d.Zero));
            await session.SaveAsync(new CadDocumentStorage(),path);
        }
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        var scale=Assert.Single(loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<ScaleRecipe>());
        Assert.NotNull(scale.Source.SerializedOccurrences);
        Assert.Equal(48000,Assert.Single(loaded.Snapshot.Bodies.Values,b=>b.IsVisible).Geometry.VolumeMm3,6);
    }

    [Fact]
    public async Task AThinWallFollowsItsExtrusionWhenTheSketchPlaneTurns()
    {
        var (initial,part)=TestDocuments.SinglePart();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        var extrusion=new ExtrudeRecipe(new SketchProfile([new(0,0),new(10,0),new(10,10),new(0,10)]),20,RigidTransform3d.Identity);
        await session.ExecuteAsync(new ChainedCommand(new AddBodyCommand(extrusion,"Tube",part),
            (a,b)=>BodyEditCommands.ThinWall(ChainedCommand.NewBody(a,b),extrusion.Placement,1)));
        double Volume()=>session.Snapshot.Bodies.Values.Single(b=>b.IsVisible).Geometry.VolumeMm3;
        Assert.Equal((100-64)*20,Volume(),3);
        var turned=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromEulerDegrees(0,90,0));
        var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is ExtrudeRecipe).Id;
        await session.ExecuteAsync(new RecomputeCommand(feature,extrusion with{Placement=turned}));
        var thin=session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<ThinWallRecipe>().Single();
        Assert.Equal(turned,thin.Plane);
        Assert.Equal((100-64)*20,Volume(),3);
    }

    [Fact]
    public async Task EditingASplitMovesThePlaneOfBothSidesInOneStep()
    {
        var (session,_,_)=await Block();
        await using(session)
        {
            await session.ExecuteAsync(BodyEditCommands.Split(Only(session).Id,RigidTransform3d.Translate(0,0,12)));
            var side=session.Snapshot.Features.Values.First(f=>f.Recipe is SplitRecipe);
            var moved=((SplitRecipe)side.Recipe) with{Plane=RigidTransform3d.Translate(0,0,20)};
            var before=session.Snapshot;
            await session.ExecuteAsync(BodyEditCommands.EditFeature(session.Snapshot,side.Id,moved));
            Assert.All(session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<SplitRecipe>(),s=>Assert.Equal(20,s.Plane.Translation.Z,9));
            Assert.Equal(new[]{2000.0,4000.0},session.Snapshot.Bodies.Values.Select(b=>Math.Round(b.Geometry.VolumeMm3,3)).Order());
            await session.UndoAsync();
            Assert.Equal(before.StateId,session.Snapshot.StateId);
            // Other body features take their new numbers the same way.
            var scaled=await ScaleAndEdit(session);
            Assert.Equal(6000*8,scaled,3);
        }
    }
    private static async Task<double> ScaleAndEdit(CadDocumentSession session)
    {
        var body=session.Snapshot.Bodies.Values.OrderBy(b=>b.Geometry.VolumeMm3).Last();
        await session.ExecuteAsync(BodyEditCommands.Scale(body.Id,3,Vector3d.Zero));
        var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is ScaleRecipe);
        await session.ExecuteAsync(BodyEditCommands.EditFeature(session.Snapshot,feature.Id,((ScaleRecipe)feature.Recipe) with{Factor=2}));
        return session.Snapshot.Bodies[feature.OutputBodyId].Geometry.VolumeMm3/body.Geometry.VolumeMm3*6000;
    }
}
