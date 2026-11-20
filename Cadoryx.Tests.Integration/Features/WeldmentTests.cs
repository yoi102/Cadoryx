using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;

namespace Cadoryx.Tests.Features;

public sealed class WeldmentTests
{
    private static readonly ImmutableArray<Vector3d> LPath=[new(0,0,0),new(1000,0,0),new(1000,0,600)];

    private static async Task<GeometryAssetRef> Evaluate(GeometryRecipe recipe)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        using var result=await kernel.EvaluateAsync(recipe,assets);return result.Geometry;
    }

    /// <summary>Mitred pieces meet on the bisecting plane, so the volume is the section area times the centre-line length.</summary>
    [Theory]
    [InlineData(StructuralProfileKind.RectangularTube,40,40,3)]
    [InlineData(StructuralProfileKind.RoundTube,48.3,0,3.2)]
    [InlineData(StructuralProfileKind.Angle,50,40,5)]
    [InlineData(StructuralProfileKind.Channel,40,80,6)]
    [InlineData(StructuralProfileKind.IBeam,60,100,6)]
    [InlineData(StructuralProfileKind.FlatBar,50,8,0)]
    [InlineData(StructuralProfileKind.RoundBar,20,0,0)]
    public async Task MembersAreMitredAtCorners(StructuralProfileKind kind,double width,double height,double wall)
    {
        var member=new StructuralMemberRecipe(kind,width,height,wall,LPath);
        var g=await Evaluate(member);
        Assert.Equal(BodyKind.Solid,g.Kind);
        Assert.Equal(member.SectionArea*1600,g.VolumeMm3,member.SectionArea*1600*1e-7);
        Assert.Equal(600,g.Bounds.Max.Z,3);
    }

    [Fact]
    public async Task ATubeFrameClosesWithFourMitres()
    {
        var tube=new StructuralMemberRecipe(StructuralProfileKind.RectangularTube,40,40,3,LPath);
        Assert.Equal(1600-34*34,tube.SectionArea,9);
        var g=await Evaluate(tube);
        // The outer corner of the mitre reaches past the vertex by half the section.
        Assert.Equal(1020,g.Bounds.Max.X,3);Assert.Equal(-20,g.Bounds.Min.Z,3);Assert.Equal(0,g.Bounds.Min.X,3);
        var frame=tube with{Path=[new(0,0,0),new(1000,0,0),new(1000,0,600),new(0,0,600)],Closed=true};
        var closed=await Evaluate(frame);
        Assert.Equal(tube.SectionArea*3200,closed.VolumeMm3,tube.SectionArea*3200*1e-7);
        Assert.Equal(-20,closed.Bounds.Min.X,3);Assert.Equal(620,closed.Bounds.Max.Z,3);
    }

    [Fact]
    public void InvalidMembersAreRejected()
    {
        Assert.Throws<CadValidationException>(()=>new StructuralMemberRecipe(StructuralProfileKind.RectangularTube,40,40,20,LPath).Validate());
        Assert.Throws<CadValidationException>(()=>new StructuralMemberRecipe(StructuralProfileKind.RoundBar,20,5,0,LPath).Validate());
        Assert.Throws<CadValidationException>(()=>new StructuralMemberRecipe(StructuralProfileKind.FlatBar,20,5,0,[new(0,0,0),new(100,0,0),new(50,0,0)]).Validate());
        Assert.Throws<CadValidationException>(()=>new StructuralMemberRecipe(StructuralProfileKind.FlatBar,20,5,0,[new(0,0,0),new(0,0,0)]).Validate());
        Assert.Throws<CadValidationException>(()=>new StructuralMemberRecipe(StructuralProfileKind.FlatBar,20,5,0,[new(0,0,0),new(100,0,0)],Closed:true).Validate());
        Assert.Equal([new Vector3d(0,0,0),new Vector3d(1,2.5,-3)],WeldmentEditorViewModel.ParsePath("0,0,0; 1,2.5,-3").ToArray());
        Assert.Throws<CadValidationException>(()=>WeldmentEditorViewModel.ParsePath("0,0; 1,2,3"));
    }

    private static async Task<(CadDocumentSession Session,BodyId Plate,BodyId Wall)> Plate(double wallX)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Weld"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100,100,10,RigidTransform3d.Identity),"Plate"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,60,50,RigidTransform3d.Translate(wallX,20,10)),"Wall"));
        var bodies=session.Snapshot.Bodies.Values.ToDictionary(b=>b.Name,b=>b.Id);
        return (session,bodies["Plate"],bodies["Wall"]);
    }

    [Fact]
    public async Task AFilletWeldRunsAllAroundAWallStandingOnAPlate()
    {
        var (session,plate,wall)=await Plate(40);
        await using var _=session;
        var command=new AddFilletWeldCommand(plate,wall,5,"Weld");
        await session.ExecuteAsync(command);
        Assert.Equal(3,session.Snapshot.Bodies.Count);
        var weld=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Weld").Geometry;
        // Four runs (10 + 60 + 10 + 60 mm) of a 5 mm equal-leg triangle; the corner gaps stay open.
        Assert.Equal(12.5*140,weld.VolumeMm3,4);
        Assert.Equal(15,weld.Bounds.Max.Z,4);Assert.Equal(35,weld.Bounds.Min.X,4);Assert.Equal(55,weld.Bounds.Max.X,4);
        Assert.Equal("a3.54 ◣ z5 ○",command.Diagnostics.Single(d=>d.Code=="WELD.SYMBOL").Message);
        // Moving the wall recomputes the weld from its two dependencies.
        var wallFeature=session.Snapshot.Bodies[wall].Producer!.Value;
        await session.ExecuteAsync(new RecomputeCommand(wallFeature,new BoxRecipe(10,60,50,RigidTransform3d.Translate(20,20,10))));
        var moved=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Weld").Geometry;
        Assert.Equal(15,moved.Bounds.Min.X,4);Assert.Equal(12.5*140,moved.VolumeMm3,4);
        using var files=new TestFiles();
        string path=files.PathFor("weld.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        Assert.Equal(5,Assert.IsType<FilletWeldRecipe>(loaded.Snapshot.Features.Values.Single(f=>f.Name=="Weld").Recipe).Leg);
    }

    [Fact]
    public async Task AWallOverhangingThePlateEdgeIsWeldedUnderneath()
    {
        var (session,plate,wall)=await Plate(95);
        await using var _=session;
        await session.ExecuteAsync(new AddFilletWeldCommand(plate,wall,5,"Weld"));
        var weld=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Weld").Geometry;
        // Runs at x = 95 (on the plate) and x = 100 (under the wall, against the plate's side), plus two 5 mm ends.
        Assert.Equal(12.5*130,weld.VolumeMm3,4);Assert.Equal(5,weld.Bounds.Min.Z,4);
    }

    [Fact]
    public async Task FlushBodiesHaveNothingToWeld()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Flush"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"A"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(0,0,10)),"B"));
        var ids=session.Snapshot.Bodies.Values.Select(b=>b.Id).ToArray();var before=session.Snapshot;
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new AddFilletWeldCommand(ids[0],ids[1],2,"Weld")));
        Assert.Same(before,session.Snapshot);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new AddFilletWeldCommand(ids[0],ids[0],2,"Weld")));
    }

    [Fact]
    public async Task TheEditorPreviewsMembersAndWelds()
    {
        var (session,plate,wall)=await Plate(40);
        await using var _=session;var kernel=new OcctGeometryKernel();
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using(var editor=new WeldmentEditorViewModel(vm,kernel,WeldmentMode.FilletWeld))
            {
                Assert.True(editor.IsWeld);Assert.Equal(2,editor.Bodies.Count);
                editor.FirstBody=editor.Bodies.Single(b=>b.Value==plate);editor.SecondBody=editor.Bodies.Single(b=>b.Value==wall);editor.Leg=4;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Contains("a2.83 ◣ z4",editor.Report);
                Assert.Equal(2,session.Snapshot.Bodies.Count);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var weld=session.Snapshot.Features.Values.Single(f=>f.Recipe is FilletWeldRecipe);
            await using(var editor=new WeldmentEditorViewModel(vm,kernel,feature:weld.Id))
            {
                Assert.True(editor.IsWeld);Assert.False(editor.CanChooseBodies);Assert.Equal(4,editor.Leg);
                editor.Leg=6;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            Assert.Equal(6,((FilletWeldRecipe)session.Snapshot.Features[weld.Id].Recipe).Leg);
            await using(var editor=new WeldmentEditorViewModel(vm,kernel))
            {
                Assert.True(editor.IsMember);editor.ProfileKind=StructuralProfileKind.RoundBar;Assert.False(editor.UsesHeight);
                editor.Width=20;editor.Path="0,0,100; 200,0,100";
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Contains("200",editor.Report);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var member=session.Snapshot.Features.Values.Single(f=>f.Recipe is StructuralMemberRecipe);
            Assert.Equal(Math.PI*100*200,session.Snapshot.Bodies[member.OutputBodyId].Geometry.VolumeMm3,3);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }

    [Fact]
    public async Task TheSectionRotatesAboutTheMemberAxis()
    {
        var bar=new StructuralMemberRecipe(StructuralProfileKind.FlatBar,50,8,0,[new(0,0,0),new(100,0,0)]);
        var flat=await Evaluate(bar);
        Assert.Equal(25,flat.Bounds.Max.Y,4);Assert.Equal(4,flat.Bounds.Max.Z,4);
        var turned=await Evaluate(bar with{RotationDegrees=90});
        Assert.Equal(4,turned.Bounds.Max.Y,4);Assert.Equal(25,turned.Bounds.Max.Z,4);Assert.Equal(flat.VolumeMm3,turned.VolumeMm3,4);
        Assert.Throws<CadValidationException>(()=>(bar with{RotationDegrees=400}).Validate());
        var session=new CadDocumentSession(DocumentSnapshot.Create("Bar"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        await session.ExecuteAsync(new AddBodyCommand(bar with{RotationDegrees=30},"Bar"));
        using var files=new TestFiles();
        string path=files.PathFor("bar.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        Assert.Equal(30,Assert.IsType<StructuralMemberRecipe>(loaded.Snapshot.Features.Values.Single().Recipe).RotationDegrees);
    }

    /// <summary>A tube standing on a plate gets a ring bead; Pappus gives its volume (triangle area × path of its centroid).</summary>
    [Fact]
    public async Task ATubeOnAPlateIsWeldedAllAroundWithARingBead()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Tube"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100,100,10,RigidTransform3d.Identity),"Plate"));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(10,30,RigidTransform3d.Translate(50,50,10)),"Tube"));
        var bodies=session.Snapshot.Bodies.Values.ToDictionary(b=>b.Name,b=>b.Id);
        var command=new AddFilletWeldCommand(bodies["Plate"],bodies["Tube"],3,"Ring");
        await session.ExecuteAsync(command);
        var ring=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Ring").Geometry;
        Assert.Equal(2*Math.PI*(10+1)*4.5,ring.VolumeMm3,3);
        Assert.Equal(63,ring.Bounds.Max.X,3);Assert.Equal(13,ring.Bounds.Max.Z,3);
        Assert.EndsWith("○",command.Diagnostics.Single(d=>d.Code=="WELD.SYMBOL").Message);
    }
}
