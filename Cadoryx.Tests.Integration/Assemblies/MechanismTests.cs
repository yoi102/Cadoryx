using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Assemblies;

namespace Cadoryx.Tests.Assemblies;

public sealed class MechanismTests
{
    [Fact]
    public async Task MotionStudyChecksBodiesMadeOfSeveralSolids()
    {
        // The fixed body is a row of two separate 10 mm cubes at x = 0 and x = 100; the other cube slides from x = 30 to the first.
        var (session,a,b)=await TwoInstances(new BoxRecipe(10,10,10,RigidTransform3d.Identity),new BoxRecipe(10,10,10,RigidTransform3d.Identity),RigidTransform3d.Translate(30,0,0));
        await using var _=session;
        var part=session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(a)).DefinitionId;
        var draft=new Cadoryx.Editor.Sketches.SketchDraft(Cadoryx.Db.Sketches.CadSketch.Create(part,"Line",RigidTransform3d.Identity));
        draft.AddLine(new(0,0),new(100,0));
        await session.ExecuteAsync(new Cadoryx.Commands.Sketches.UpsertSketchCommand(draft.Value,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        var pin=session.Snapshot.Bodies.Values.Single(x=>x.PartId==part);
        await session.ExecuteAsync(Cadoryx.Commands.Features.BodyEditCommands.CurvePattern(pin.Id,draft.Value.Id,2,alignToCurve:false,fuse:false));
        var row=session.Snapshot.Bodies.Values.Single(x=>x.PartId==part&&x.IsVisible&&x.Geometry.Kind!=BodyKind.Empty);
        Assert.Equal(BodyKind.Compound,row.Geometry.Kind);
        var slide=new MechanismJoint(Guid.NewGuid(),"Slide",MechanismJointKind.Slider,b,Vector3d.Zero,new(-1,0,0),0,40);
        await session.ExecuteAsync(new SetMechanismsCommand(new([slide],[])));
        var study=await MechanismSimulation.RunAsync(session.Snapshot,new OcctGeometryKernel(),session.Assets,slide.Id,0,40,8,true);
        var first=Assert.IsType<MechanismCollision>(study.First);
        Assert.Equal(25,first.DriverValue,9);Assert.Equal(500,first.Finding.OverlapVolumeMm3,4);
        Assert.Equal(BodyPairRelation.Interfering,first.Finding.Relation);
    }
    private static async Task<(CadDocumentSession Session,OccurrencePath A,OccurrencePath B)> TwoInstances(GeometryRecipe a,GeometryRecipe b,RigidTransform3d placeB)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Mechanism"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        var partA=new PartDefinition(DefinitionId.New(),"A",[],[]);var partB=new PartDefinition(DefinitionId.New(),"B",[],[]);
        var slotA=ComponentSlotId.New();var slotB=ComponentSlotId.New();
        await session.ExecuteAsync(new EditDocumentCommand("Parts",d=>
        {
            var root=(AssemblyDefinition)d.Definitions[d.RootAssemblyId];
            return d with{Definitions=d.Definitions.Add(partA.Id,partA).Add(partB.Id,partB).SetItem(root.Id,root with{Children=
                [new(slotA,partA.Id,"A",RigidTransform3d.Identity),new(slotB,partB.Id,"B",placeB)]})};
        }));
        await session.ExecuteAsync(new AddBodyCommand(a,"A body",partA.Id));
        await session.ExecuteAsync(new AddBodyCommand(b,"B body",partB.Id));
        return (session,new(session.Snapshot.Id,[slotA]),new(session.Snapshot.Id,[slotB]));
    }

    [Fact]
    public async Task GearPairCountersRotatesAndPersists()
    {
        var (session,a,b)=await TwoInstances(new CylinderRecipe(10,5,RigidTransform3d.Identity),new CylinderRecipe(20,5,RigidTransform3d.Identity),RigidTransform3d.Translate(30,0,0));
        await using var _=session;
        var ja=new MechanismJoint(Guid.NewGuid(),"Pinion",MechanismJointKind.Revolute,a,Vector3d.Zero,Vector3d.UnitZ,-10,10);
        var jb=new MechanismJoint(Guid.NewGuid(),"Wheel",MechanismJointKind.Revolute,b,new(30,0,0),Vector3d.UnitZ,-10,10);
        var gear=new MechanismRelation(Guid.NewGuid(),"Mesh",MechanismRelationKind.Gear,ja.Id,jb.Id,-0.5);
        await session.ExecuteAsync(new SetMechanismsCommand(new([ja,jb],[gear])));
        var frames=session.Snapshot.Mechanisms.Sweep(session.Snapshot,ja.Id,0,Math.PI,4);
        Assert.Equal(5,frames.Length);
        Assert.Equal(-Math.PI/2,frames[^1].Values[jb.Id],12);
        var point=frames[^1].Motions[b].Apply(new Vector3d(50,0,0));
        Assert.Equal(30,point.X,9);Assert.Equal(-20,point.Y,9);
        using var files=new TestFiles();var path=files.PathFor("mechanism.cadoryx");
        await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,session.Assets);
        Assert.Equal(2,loaded.Snapshot.Mechanisms.Joints.Length);
        Assert.Equal(MechanismRelationKind.Gear,loaded.Snapshot.Mechanisms.Relations.Single().Kind);
        Assert.Equal(-0.5,loaded.Snapshot.Mechanisms.Relations.Single().Ratio);
    }

    [Fact]
    public async Task RackCamAndLimitsAreEnforced()
    {
        var (session,a,b)=await TwoInstances(new CylinderRecipe(10,5,RigidTransform3d.Identity),new BoxRecipe(5,5,5,RigidTransform3d.Identity),RigidTransform3d.Translate(0,30,0));
        await using var _=session;
        var pinion=new MechanismJoint(Guid.NewGuid(),"Pinion",MechanismJointKind.Revolute,a,Vector3d.Zero,Vector3d.UnitZ,-100,100);
        var slide=new MechanismJoint(Guid.NewGuid(),"Slide",MechanismJointKind.Slider,b,Vector3d.Zero,new Vector3d(1,0,0),-50,50);
        var rack=new MechanismRelation(Guid.NewGuid(),"Rack",MechanismRelationKind.RackPinion,pinion.Id,slide.Id,10);
        var book=new MechanismBook([pinion,slide],[rack]);
        Assert.Equal(10*Math.PI/2,book.Solve(new Dictionary<Guid,double>{[pinion.Id]=Math.PI/2})[slide.Id],12);
        Assert.Throws<CadValidationException>(()=>book.Solve(new Dictionary<Guid,double>{[pinion.Id]=6}));
        var cam=rack with{Kind=MechanismRelationKind.Cam,Ratio=1,Cam=[new(0,0),new(90,10),new(180,10),new(270,0)]};
        var camBook=book with{Relations=[cam]};
        Assert.Equal(5,camBook.Solve(new Dictionary<Guid,double>{[pinion.Id]=Math.PI/4})[slide.Id],9);
        Assert.Equal(5,camBook.Solve(new Dictionary<Guid,double>{[pinion.Id]=5*Math.PI/4})[slide.Id],9);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new SetMechanismsCommand(book with{Relations=[rack,rack with{Id=Guid.NewGuid()}]})));
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new SetMechanismsCommand(book with{Relations=[rack with{Kind=MechanismRelationKind.Gear}]})));
    }

    [Fact]
    public async Task MotionStudyFindsTheFirstCollisionAndPoseCanBeApplied()
    {
        // B (10 mm cube) slides along +X toward A (10 mm cube at the origin) from 30 mm away.
        var (session,a,b)=await TwoInstances(new BoxRecipe(10,10,10,RigidTransform3d.Identity),new BoxRecipe(10,10,10,RigidTransform3d.Identity),RigidTransform3d.Translate(30,0,0));
        await using var _=session;
        var slide=new MechanismJoint(Guid.NewGuid(),"Slide",MechanismJointKind.Slider,b,Vector3d.Zero,new(-1,0,0),0,40);
        await session.ExecuteAsync(new SetMechanismsCommand(new([slide],[])));
        var kernel=new OcctGeometryKernel();
        var study=await MechanismSimulation.RunAsync(session.Snapshot,kernel,session.Assets,slide.Id,0,40,8,true);
        Assert.Equal(9,study.Frames.Length);
        var first=Assert.IsType<MechanismCollision>(study.First);
        Assert.Equal(5,first.Frame);Assert.Equal(25,first.DriverValue,9);
        Assert.True(first.Finding.OverlapVolumeMm3>0);
        var quiet=await MechanismSimulation.RunAsync(session.Snapshot,kernel,session.Assets,slide.Id,0,15,3,true);
        Assert.Null(quiet.First);
        await session.ExecuteAsync(new ApplyMechanismPoseCommand(new Dictionary<Guid,double>{[slide.Id]=10}));
        var moved=session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(b)).WorldTransform.Translation;
        Assert.Equal(20,moved.X,9);
        var rebased=session.Snapshot.Mechanisms.Joints.Single();
        Assert.Equal((-10,30),(rebased.Min,rebased.Max));
    }

    [Theory]
    [InlineData(StandardPartKind.HexBolt)][InlineData(StandardPartKind.HexNut)][InlineData(StandardPartKind.Washer)]
    [InlineData(StandardPartKind.SpurGear)][InlineData(StandardPartKind.Rack)]
    public async Task StandardPartsInsertAsOneSolidInstance(StandardPartKind kind)
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Library"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        var spec=new StandardPartSpec(kind,"M8",30,2,20,10,kind==StandardPartKind.SpurGear?10:0);
        await session.ExecuteAsync(new InsertStandardPartCommand(spec,RigidTransform3d.Translate(100,0,0)));
        var body=Assert.Single(session.Snapshot.Bodies.Values);
        Assert.Equal(BodyKind.Solid,body.Geometry.Kind);
        var occurrence=Assert.Single(session.Snapshot.EnumerateOccurrences());
        Assert.Equal(100,occurrence.WorldTransform.Translation.X);
        double expected=kind switch
        {
            StandardPartKind.HexBolt=>3*Math.Sqrt(3)/2*Math.Pow(13/Math.Sqrt(3),2)*5.3+Math.PI*16*30,
            StandardPartKind.HexNut=>3*Math.Sqrt(3)/2*Math.Pow(13/Math.Sqrt(3),2)*6.8-Math.PI*16*6.8,
            StandardPartKind.Washer=>Math.PI*(64-4.2*4.2)*1.6,
            _=>double.NaN
        };
        if(double.IsFinite(expected))Assert.Equal(expected,body.Geometry.VolumeMm3,3);
        if(kind==StandardPartKind.SpurGear)
        {
            // Between root-circle and tip-circle discs.
            Assert.InRange(body.Geometry.VolumeMm3,Math.PI*(17.5*17.5-25)*10,Math.PI*(22*22-25)*10);
            Assert.Equal(44,body.Geometry.Bounds.Max.X-body.Geometry.Bounds.Min.X,0);
        }
        Assert.Throws<CadValidationException>(()=>StandardParts.Validate(spec with{Size="M7",Kind=StandardPartKind.HexBolt}));
    }
}
