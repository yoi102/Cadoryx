using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;

namespace Cadoryx.Tests.Features;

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

    [Fact]
    public async Task TwoSidedNewBodyStopsAtAVertexOnEachSide()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        var options=new ExtrusionOptions(ExtrusionSide.TwoSides,Termination:ExtrusionTermination.Vertex,LimitPlane:RigidTransform3d.Translate(40,-25,7),
            BackwardTermination:ExtrusionTermination.Vertex,BackwardLimit:RigidTransform3d.Translate(-5,9,-3));
        using(var r=await kernel.EvaluateAsync(new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,options),assets))
        {
            Assert.Equal(4*10,r.Geometry.VolumeMm3,5);
            Assert.Equal(7,r.Geometry.Bounds.Max.Z,4);Assert.Equal(-3,r.Geometry.Bounds.Min.Z,4);
        }
        // A distance forward and a vertex behind.
        using(var r=await kernel.EvaluateAsync(new ExtrudeRecipe(Square,4,RigidTransform3d.Identity,options with{Termination=ExtrusionTermination.Distance,LimitPlane=null}),assets))
            Assert.Equal(4*7,r.Geometry.VolumeMm3,5);
        await Assert.ThrowsAsync<CadValidationException>(()=>kernel.EvaluateAsync(new ExtrudeRecipe(Square,0,RigidTransform3d.Identity,
            options with{BackwardLimit=RigidTransform3d.Translate(0,0,3)}),assets));
        Assert.Equal(0,assets.Count);
    }

    /// <summary>A profile in the C section's gap (z = 5) reaches the overhang above and the base below.</summary>
    [Theory]
    [InlineData(ExtrusionOperation.Cut,ExtrusionTermination.Next,520-2*2*2*2)]
    [InlineData(ExtrusionOperation.Cut,ExtrusionTermination.Distance,520-2*2*2)]
    [InlineData(ExtrusionOperation.Fuse,ExtrusionTermination.Next,520+2*2*6)]
    public async Task TwoSidedUpToNextStopsAtTheNextFaceOnEachSide(ExtrusionOperation operation,ExtrusionTermination forward,double volume)
    {
        var (session,body)=await Target("Two-sided next",CTarget);
        await using var _=session;
        var recipe=new ExtrudeRecipe(Square,forward==ExtrusionTermination.Distance?1:0,RigidTransform3d.Translate(2,-6,5),new(ExtrusionSide.TwoSides,
            Operation:operation,Source:body.Geometry,Termination:forward,BackwardTermination:ExtrusionTermination.Next));
        await session.ExecuteAsync(new AddExtrusionCommand(recipe,"Both",targetBody:body.Id));
        var result=session.Snapshot.Bodies.Values.Single().Geometry;
        Assert.Equal(volume,result.VolumeMm3,4);Assert.Equal(BodyKind.Solid,result.Kind);
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Both");
        var keys=ParameterTargets.All(session.Snapshot).Where(t=>t.Owner==feature.Id.Value).Select(t=>t.Property).ToArray();
        Assert.DoesNotContain("Backward",keys);
        Assert.Equal(forward==ExtrusionTermination.Distance,keys.Contains("Distance"));
        using var files=new TestFiles();
        string path=files.PathFor("two-sided.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        var saved=((ExtrudeRecipe)loaded.Snapshot.Features.Values.Single(f=>f.Name=="Both").Recipe).Options!;
        Assert.Equal((forward,ExtrusionTermination.Next,ExtrusionSide.TwoSides),(saved.Termination,saved.BackwardTermination,saved.Side));
        Assert.Equal(volume,loaded.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
    }

    [Fact]
    public void BackwardTerminationsAreValidatedWithTheirPayload()
    {
        static void Bad(ExtrusionOptions options,double distance=1)=>
            Assert.Throws<CadValidationException>(()=>new ExtrudeRecipe(Square,distance,RigidTransform3d.Identity,options).Validate());
        Bad(new(ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Next));
        Bad(new(ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Vertex));
        Bad(new(ExtrusionSide.TwoSides,5,BackwardTermination:ExtrusionTermination.Vertex,BackwardLimit:RigidTransform3d.Identity));
        Bad(new(ExtrusionSide.Positive,BackwardTermination:ExtrusionTermination.Vertex,BackwardLimit:RigidTransform3d.Identity));
        Bad(new(ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Plane,BackwardLimit:null));
        Bad(new(ExtrusionSide.Symmetric,Termination:ExtrusionTermination.Vertex,LimitPlane:RigidTransform3d.Identity),0);
        new ExtrudeRecipe(Square,1,RigidTransform3d.Identity,new(ExtrusionSide.TwoSides,BackwardTermination:ExtrusionTermination.Vertex,
            BackwardLimit:RigidTransform3d.Translate(0,0,-2))).Validate();
    }

    [Fact]
    public async Task EditorLoadsAndChangesTheBackwardTermination()
    {
        var kernel=new OcctGeometryKernel();
        var (session,body)=await Target("Editor two-sided",CTarget);
        await using var _=session;
        await session.ExecuteAsync(new AddExtrusionCommand(new ExtrudeRecipe(Square,0,RigidTransform3d.Translate(2,-6,5),new(ExtrusionSide.TwoSides,
            Operation:ExtrusionOperation.Cut,Source:body.Geometry,Termination:ExtrusionTermination.Next,BackwardTermination:ExtrusionTermination.Next)),"Both",targetBody:body.Id));
        var feature=session.Snapshot.Features.Values.Single(f=>f.Name=="Both");
        var vm=new CadDocumentViewModel(session,kernel,new Cadoryx.ViewModels.Services.Platform.Notifications.CadMessageLog());
        try
        {
            await using(var editor=new ExtrusionEditorViewModel(vm,kernel,feature.Id))
            {
                Assert.True(editor.IsTwoSided);Assert.Equal(ExtrusionTermination.Next,editor.BackwardTermination);Assert.False(editor.CanSetBackward);
                editor.BackwardTermination=ExtrusionTermination.Vertex;Assert.True(editor.CanSetBackwardVertex);
                editor.BackwardX=0;editor.BackwardY=0;editor.BackwardZ=1;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var options=((ExtrudeRecipe)session.Snapshot.Features[feature.Id].Recipe).Options!;
            Assert.Equal(ExtrusionTermination.Vertex,options.BackwardTermination);Assert.Equal(1,options.BackwardLimit!.Value.Translation.Z,9);
            // The overhang above (8 mm³) is cut; below, the cut stops at z = 1 inside the base: 2·2·1 more.
            Assert.Equal(520-2*2*2-2*2*1,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,5);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }
}
