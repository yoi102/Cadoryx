using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using TopologySnapshot=global::Cadoryx.NativeOcct.Topology.TopologySnapshot;
using Xunit;

namespace Cadoryx.Tests.Assemblies;

/// <summary>A plane face touching a cylinder face, as the tangent mate of other CAD applications.</summary>
public sealed class AssemblyTangentTests
{
    private static async Task<AssemblyDatumReference> Face(CadDocumentSession session,OcctGeometryKernel kernel,OccurrencePath path,
        BodyId body,Func<AssemblyDatumReference,bool> wanted)
    {
        var geometry=session.Snapshot.Bodies[body].Geometry;
        using var shape=OcctGeometryBridge.ReadShape(geometry,session.Assets);using var map=TopologySnapshot.Create(shape);
        foreach(var face in map.Topology.Where(t=>t.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE))
        {
            AssemblyDatumReference datum;
            try{datum=await kernel.ResolveAssemblyDatumAsync(session.Snapshot,path,body,face.Selection.Index,map.Fingerprint,session.Assets);}
            catch(CadValidationException){continue;}
            if(wanted(datum))return datum;
        }
        throw new InvalidOperationException("No such face.");
    }

    [Fact]
    public async Task ACylinderAdjustedTangentLiesOnThePlaneOneRadiusOut()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Plate",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(2,10,RigidTransform3d.Translate(40,0,0)),"Roller",part));
        var plate=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Plate").Id;var roller=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Roller").Id;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        var slot=ComponentSlotId.New();
        await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Second",RigidTransform3d.Translate(0,0,30)));
        var second=new OccurrencePath(session.Snapshot.Id,[slot]);

        var top=await Face(session,kernel,first,plate,d=>d.Geometry==AssemblyDatumGeometry.PlaneFace&&d.LocalAxis.Z>0.99);
        var side=await Face(session,kernel,second,roller,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        Assert.Equal(2,side.RadiusMm,9);
        var id=AssemblyConstraintId.New();
        await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Tangent",AssemblyConstraintKind.Tangent,top,side));
        var relation=session.Snapshot.AssemblyConstraints[id];
        Assert.Equal(2,relation.TargetDistanceMm,9);
        // The roller stands upright 30 mm up: its axis is along the plate normal, so it is not tangent yet.
        Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);

        await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
        Assert.Equal(AssemblyConstraintStatus.Satisfied,session.Snapshot.AssemblyConstraints[id].Evaluate(session.Snapshot).Status);
        var placed=session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(second)).WorldTransform;
        var axis=placed.Rotation.Rotate(side.LocalAxis);var onAxis=placed.Apply(side.LocalPoint);
        Assert.Equal(0,axis.Z,7);Assert.Equal(12,onAxis.Z,7);

        // The plane must be the reference and the cylinder the moving face.
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(
            AssemblyConstraintCommands.AddDatumPair(AssemblyConstraintId.New(),"Reversed",AssemblyConstraintKind.Tangent,side,top)));

        // The assembly solver keeps it, and it is saved and read back.
        var plan=AssemblySolveCommands.Plan(session.Snapshot);
        Assert.DoesNotContain(id,plan.Report.Conflicting);
        using var files=new TestFiles();var path=files.PathFor("tangent.cadoryx");var storage=new CadDocumentStorage();
        await session.SaveAsync(storage,path);Assert.Contains("cadoryx.tangent-mates.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using var reopened=await storage.LoadAsync(path,assets);
        var stored=reopened.Snapshot.AssemblyConstraints[id];
        Assert.Equal(AssemblyConstraintKind.Tangent,stored.Kind);Assert.Equal(2,stored.TargetDistanceMm,9);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,stored.Evaluate(reopened.Snapshot).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoCylindersTouchFromOutsideOrInside(bool inside)
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(6,10,RigidTransform3d.Translate(-40,0,0)),"Sleeve",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(2,10,RigidTransform3d.Translate(40,0,0)),"Roller",part));
        var sleeve=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Sleeve").Id;var roller=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Roller").Id;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        // Outside: the second roller starts tilted, well away from the sleeve. Inside: it starts with its axis 2.2 mm from the sleeve's.
        var pose=inside?RigidTransform3d.Translate(-78,1,0):
            new RigidTransform3d(new(-60,15,3),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),0.4));
        var slot=ComponentSlotId.New();
        await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Second",pose));
        var second=new OccurrencePath(session.Snapshot.Id,[slot]);
        var outer=await Face(session,kernel,first,sleeve,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        var inner=await Face(session,kernel,second,roller,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);

        var id=AssemblyConstraintId.New();
        await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Touch",AssemblyConstraintKind.Tangent,outer,inner));
        var relation=session.Snapshot.AssemblyConstraints[id];
        Assert.True(relation.IsCylinderTangent);Assert.Equal(inside?4:8,relation.TargetDistanceMm,9);
        Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);

        await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
        Assert.Equal(AssemblyConstraintStatus.Satisfied,session.Snapshot.AssemblyConstraints[id].Evaluate(session.Snapshot).Status);
        var placed=session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(second)).WorldTransform;
        var axis=placed.Rotation.Rotate(inner.LocalAxis);var onAxis=placed.Apply(inner.LocalPoint);
        Assert.Equal(1,Math.Abs(axis.Z),7);
        Assert.Equal(inside?4:8,double.Hypot(onAxis.X+40,onAxis.Y),7);
        Assert.DoesNotContain(id,AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
    }

    [Fact]
    public async Task EqualCylindersInTheSamePlaceTouchFromOutside()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,10,RigidTransform3d.Identity),"Roller",part));
        var roller=session.Snapshot.Bodies.Values.Single().Id;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        var slot=ComponentSlotId.New();
        await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Second",RigidTransform3d.Identity));
        var second=new OccurrencePath(session.Snapshot.Id,[slot]);
        var a=await Face(session,kernel,first,roller,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        var b=await Face(session,kernel,second,roller,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        var id=AssemblyConstraintId.New();
        await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Pair",AssemblyConstraintKind.Tangent,a,b));
        Assert.Equal(10,session.Snapshot.AssemblyConstraints[id].TargetDistanceMm,9);
        await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
        Assert.Equal(AssemblyConstraintStatus.Satisfied,session.Snapshot.AssemblyConstraints[id].Evaluate(session.Snapshot).Status);
    }

    [Fact]
    public async Task SpheresAndConesTouchPlanesCylindersAndEachOther()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Plate",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(6,10,RigidTransform3d.Translate(-40,0,0)),"Sleeve",part));
        await session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(2,RigidTransform3d.Translate(40,0,0)),"Ball",part));
        await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(4,1,6,RigidTransform3d.Translate(80,0,0)),"Cone",part));
        Guid Body(string name)=>session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id.Value;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        async Task<OccurrencePath> Insert(RigidTransform3d pose)
        {
            var slot=ComponentSlotId.New();
            await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Copy",pose));
            return new(session.Snapshot.Id,[slot]);
        }
        Task<AssemblyDatumReference> Pick(OccurrencePath path,string body,AssemblyDatumGeometry kind,Func<AssemblyDatumReference,bool>? more=null)=>
            Face(session,kernel,path,new BodyId(Body(body)),d=>d.Geometry==kind&&(more?.Invoke(d)??true));
        var top=await Pick(first,"Plate",AssemblyDatumGeometry.PlaneFace,d=>d.LocalAxis.Z>0.99);

        // The datums: a sphere is its centre and radius, a cone its apex, its axis into the opening and its half-angle.
        var ball=await Pick(first,"Ball",AssemblyDatumGeometry.SphereFace);
        Assert.Equal(2,ball.RadiusMm,7);Assert.Equal(40,ball.LocalPoint.X,7);Assert.Equal(0,ball.LocalPoint.Z,7);
        var cone=await Pick(first,"Cone",AssemblyDatumGeometry.ConeFace);
        Assert.Equal(Math.Atan(0.5),cone.HalfAngleRad,7);Assert.Equal(-1,cone.LocalAxis.Z,7);
        Assert.Equal(80,cone.LocalPoint.X,7);Assert.Equal(8,cone.LocalPoint.Z,7);

        async Task<AssemblyConstraint> Touch(AssemblyDatumReference reference,AssemblyDatumReference moving,double target,TangentContact contact)
        {
            var id=AssemblyConstraintId.New();
            await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Touch",AssemblyConstraintKind.Tangent,reference,moving));
            var relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(contact,relation.Contact);Assert.Equal(target,relation.TargetDistanceMm,9);
            Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);
            await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
            relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(AssemblyConstraintStatus.Satisfied,relation.Evaluate(session.Snapshot).Status);
            Assert.DoesNotContain(id,AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
            return relation;
        }
        RigidTransform3d World(OccurrencePath path)=>session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;

        // A ball on the plate: its centre one radius above the top face.
        var onPlate=await Insert(RigidTransform3d.Translate(0,0,30));
        await Touch(top,await Pick(onPlate,"Ball",AssemblyDatumGeometry.SphereFace),2,TangentContact.PlaneSphere);
        Assert.Equal(12,World(onPlate).Apply(ball.LocalPoint).Z,7);

        // A ball in the sleeve's bore (it starts inside): its centre four from the axis. And the sleeve moved onto a ball.
        var inBore=await Insert(RigidTransform3d.Translate(-78,1,0));
        await Touch(await Pick(first,"Sleeve",AssemblyDatumGeometry.CylinderFace),await Pick(inBore,"Ball",AssemblyDatumGeometry.SphereFace),4,TangentContact.AxisPoint);
        var centre=World(inBore).Apply(ball.LocalPoint);Assert.Equal(4,double.Hypot(centre.X+40,centre.Y),7);
        var sleeveOnBall=await Insert(RigidTransform3d.Translate(70,30,0));
        await Touch(ball,await Pick(sleeveOnBall,"Sleeve",AssemblyDatumGeometry.CylinderFace),8,TangentContact.PointAxis);

        // Two balls touching from outside.
        var pair=await Insert(RigidTransform3d.Translate(1,0,0));
        await Touch(ball,await Pick(pair,"Ball",AssemblyDatumGeometry.SphereFace),4,TangentContact.PointPoint);
        Assert.Equal(4,(World(pair).Apply(ball.LocalPoint)-ball.LocalPoint).Length,7);

        // A cone lying on the plate: apex on the top face, axis leaning out by the half-angle.
        var lying=await Insert(RigidTransform3d.Translate(0,0,30));
        var lyingCone=await Pick(lying,"Cone",AssemblyDatumGeometry.ConeFace);
        var coneRelation=await Touch(top,lyingCone,0,TangentContact.PlaneCone);
        Assert.Equal(10,World(lying).Apply(cone.LocalPoint).Z,7);
        Assert.Equal(Math.Sin(Math.Atan(0.5)),World(lying).Rotation.Rotate(cone.LocalAxis).Z,7);

        // A sphere has no axis for axis relations; a cone has no size to dimension.
        var pairBall=await Pick(pair,"Ball",AssemblyDatumGeometry.SphereFace);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(
            AssemblyConstraintId.New(),"Axis",AssemblyConstraintKind.Coaxial,ball,pairBall)));
        Assert.Throws<CadValidationException>(()=>new Cadoryx.Db.Drawings.TechnicalDrawingDimension(Guid.NewGuid(),Guid.NewGuid(),
            Cadoryx.Db.Drawings.DrawingMeasureKind.Radius,cone,null,new(0,0),0,0).Validate(session.Snapshot.Id));

        // Saved with the half-angle and a capability older readers refuse.
        using var files=new TestFiles();var path=files.PathFor("round.cadoryx");var storage=new CadDocumentStorage();
        await session.SaveAsync(storage,path);
        Assert.Contains("cadoryx.round-datums.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using var reopened=await storage.LoadAsync(path,assets);
        var stored=reopened.Snapshot.AssemblyConstraints[coneRelation.Id];
        Assert.Equal(lyingCone,stored.SecondaryDatum);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,stored.Evaluate(reopened.Snapshot).Status);
    }

    [Fact]
    public async Task ABallAsWideAsItsBoreSitsOnTheAxis()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,20,RigidTransform3d.Translate(-40,0,0)),"Bore",part));
        await session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(5,RigidTransform3d.Translate(40,0,10)),"Ball",part));
        var bore=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Bore").Id;var ball=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Ball").Id;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        var slot=ComponentSlotId.New();
        // The second ball starts 1.5 mm off the bore's axis.
        await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Second",RigidTransform3d.Translate(-78.5,0,0)));
        var second=new OccurrencePath(session.Snapshot.Id,[slot]);
        var wall=await Face(session,kernel,first,bore,d=>d.Geometry==AssemblyDatumGeometry.CylinderFace);
        var sphere=await Face(session,kernel,second,ball,d=>d.Geometry==AssemblyDatumGeometry.SphereFace);
        var id=AssemblyConstraintId.New();
        await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Seat",AssemblyConstraintKind.Tangent,wall,sphere));
        var relation=session.Snapshot.AssemblyConstraints[id];
        Assert.Equal(0,relation.TargetDistanceMm);Assert.Equal(TangentContact.AxisPoint,relation.Contact);
        Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);
        await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
        Assert.Equal(AssemblyConstraintStatus.Satisfied,session.Snapshot.AssemblyConstraints[id].Evaluate(session.Snapshot).Status);
        var centre=session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(second)).WorldTransform.Apply(sphere.LocalPoint);
        Assert.Equal(-40,centre.X,7);Assert.Equal(0,centre.Y,7);
        Assert.DoesNotContain(id,AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
    }

    [Fact]
    public async Task ConesLeanOnCylindersAndConesAndRingsRestOnPlanesAndShafts()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(0,-30,0)),"Plate",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,30,RigidTransform3d.Translate(-40,0,0)),"Shaft",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(20,10,RigidTransform3d.Translate(0,-90,0)),"Bore",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(4,10,RigidTransform3d.Translate(-80,0,0)),"Pin",part));
        await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(4,1,6,RigidTransform3d.Translate(40,0,0)),"Cone",part));
        await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(6,2,4,RigidTransform3d.Translate(80,0,0)),"Wide",part));
        await session.ExecuteAsync(new AddBodyCommand(new TorusRecipe(8,3,RigidTransform3d.Translate(0,60,0)),"Ring",part));
        Guid Body(string name)=>session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id.Value;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        async Task<OccurrencePath> Insert(RigidTransform3d pose)
        {
            var slot=ComponentSlotId.New();
            await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Copy",pose));
            return new(session.Snapshot.Id,[slot]);
        }
        Task<AssemblyDatumReference> Pick(OccurrencePath path,string body,AssemblyDatumGeometry kind,Func<AssemblyDatumReference,bool>? more=null)=>
            Face(session,kernel,path,new BodyId(Body(body)),d=>d.Geometry==kind&&(more?.Invoke(d)??true));
        RigidTransform3d World(OccurrencePath path)=>session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;
        async Task<AssemblyConstraint> Touch(AssemblyDatumReference reference,AssemblyDatumReference moving,TangentContact contact)
        {
            var id=AssemblyConstraintId.New();
            await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Touch",AssemblyConstraintKind.Tangent,reference,moving));
            var relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(contact,relation.Contact);
            Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);
            await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
            relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(AssemblyConstraintStatus.Satisfied,relation.Evaluate(session.Snapshot).Status);
            Assert.DoesNotContain(id,AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
            return relation;
        }
        double FromAxis(Vector3d point,Vector3d axisPoint,Vector3d axis){var d=point-axisPoint;return(d-axis*d.Dot(axis)).Length;}

        // The torus datum: centre, axis, major and tube radius.
        var ring=await Pick(first,"Ring",AssemblyDatumGeometry.TorusFace);
        Assert.Equal(8,ring.RadiusMm,7);Assert.Equal(3,ring.MinorRadiusMm,7);
        Assert.Equal(0,ring.LocalPoint.X,7);Assert.Equal(60,ring.LocalPoint.Y,7);Assert.Equal(0,ring.LocalPoint.Z,7);
        Assert.Equal(1,Math.Abs(ring.LocalAxis.Z),7);
        var shaft=await Pick(first,"Shaft",AssemblyDatumGeometry.CylinderFace);
        var cone=await Pick(first,"Cone",AssemblyDatumGeometry.ConeFace);var half=Math.Atan(0.5);
        double lean=2.5*Math.Cos(half);

        // A cone leaning on the shaft from outside: its apex one shaft radius from the axis, its middle the radius plus the lean.
        var leaning=await Insert(RigidTransform3d.Translate(0,30,0));
        var leaningCone=await Pick(leaning,"Cone",AssemblyDatumGeometry.ConeFace);
        var relation=await Touch(shaft,leaningCone,TangentContact.AxisCone);
        Assert.Equal(5+lean,relation.TargetDistanceMm,9);
        var shaftAxis=Vector3d.UnitZ;var shaftPoint=new Vector3d(-40,0,0);
        Assert.Equal(5,FromAxis(World(leaning).Apply(cone.LocalPoint),shaftPoint,shaftAxis),7);
        Assert.Equal(Math.Cos(half),Math.Abs(World(leaning).Rotation.Rotate(cone.LocalAxis).Dot(shaftAxis)),7);
        // A cone inside a bore it starts in leans in against the wall; a pin laid along the cone from outside.
        var inBore=await Insert(RigidTransform3d.Translate(-40,-88,0));
        relation=await Touch(await Pick(first,"Bore",AssemblyDatumGeometry.CylinderFace),await Pick(inBore,"Cone",AssemblyDatumGeometry.ConeFace),TangentContact.AxisCone);
        Assert.Equal(20-lean,relation.TargetDistanceMm,9);
        // A cone leans inside a bore only when its section curves at least as tightly as the bore: middle radius at most R cos(half).
        Assert.True(AssemblyConstraint.ConeFitsInside(shaft with{RadiusMm=2.5/Math.Cos(half)+1e-6},cone));
        Assert.False(AssemblyConstraint.ConeFitsInside(shaft with{RadiusMm=2.5/Math.Cos(half)-1e-6},cone));
        var pinned=await Insert(RigidTransform3d.Translate(150,0,0));
        relation=await Touch(cone,await Pick(pinned,"Pin",AssemblyDatumGeometry.CylinderFace),TangentContact.ConeAxis);
        Assert.Equal(4+lean,relation.TargetDistanceMm,9);

        // Two cones: one starts round the other, so it fits over it (axes the difference of the half-angles apart); turned across,
        // they touch from outside (the sum).
        var over=await Insert(RigidTransform3d.Translate(-40,1,3));
        relation=await Touch(cone,await Pick(over,"Wide",AssemblyDatumGeometry.ConeFace),TangentContact.ConeCone);
        Assert.Equal(Math.PI/4-half,relation.TargetAngleRad,9);
        var across=await Insert(new RigidTransform3d(new(0,0,40),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI/2)));
        relation=await Touch(cone,await Pick(across,"Wide",AssemblyDatumGeometry.ConeFace),TangentContact.ConeCone);
        Assert.Equal(Math.PI/4+half,relation.TargetAngleRad,9);
        Assert.Equal(Math.Cos(Math.PI/4+half),cone.LocalAxis.Dot(World(across).Rotation.Rotate(cone.LocalAxis)),7);

        // Rings: lying flat on the plate (tube radius), standing on its edge (both radii), seated on the shaft (8 - 3 = 5).
        var top=await Pick(first,"Plate",AssemblyDatumGeometry.PlaneFace,d=>d.LocalAxis.Z>0.99);
        var flat=await Insert(RigidTransform3d.Translate(0,-20,25));
        relation=await Touch(top,await Pick(flat,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.PlaneTorus);
        Assert.Equal(3,relation.TargetDistanceMm,9);Assert.Equal(13,World(flat).Apply(ring.LocalPoint).Z,7);
        var standing=await Insert(new RigidTransform3d(new(0,0,50),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI/3)));
        relation=await Touch(top,await Pick(standing,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.PlaneTorus);
        Assert.Equal(11,relation.TargetDistanceMm,9);Assert.Equal(21,World(standing).Apply(ring.LocalPoint).Z,7);
        var seated=await Insert(RigidTransform3d.Translate(-37,-58,10));
        var seatedRing=await Pick(seated,"Ring",AssemblyDatumGeometry.TorusFace);
        relation=await Touch(shaft,seatedRing,TangentContact.AxisTorus);
        Assert.Equal(0,FromAxis(World(seated).Apply(ring.LocalPoint),shaftPoint,shaftAxis),7);
        var onRing=await Insert(RigidTransform3d.Translate(45,62,0));
        await Touch(ring,await Pick(onRing,"Shaft",AssemblyDatumGeometry.CylinderFace),TangentContact.TorusAxis);
        // A ring that does not fit the pin (8 - 3 and 8 + 3 are not 4) cannot be seated on it: it leans on its side instead.
        var pin=await Pick(first,"Pin",AssemblyDatumGeometry.CylinderFace);
        var leaningRing=await Insert(RigidTransform3d.Translate(-70,-40,0));
        relation=await Touch(pin,await Pick(leaningRing,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.AxisTorus);
        Assert.Equal(7,relation.TargetDistanceMm,9);
        Assert.Throws<CadValidationException>(()=>(relation with{TargetDistanceMm=0}).Validate(session.Snapshot.Id));

        // Saved with the tube radius and the cone angle, and read back still touching.
        using var files=new TestFiles();var path=files.PathFor("rings.cadoryx");var storage=new CadDocumentStorage();
        await session.SaveAsync(storage,path);
        Assert.Contains("cadoryx.round-datums.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        using var reopened=await storage.LoadAsync(path,assets);
        foreach(var stored in reopened.Snapshot.AssemblyConstraints.Values)
            Assert.Equal(AssemblyConstraintStatus.Satisfied,stored.Evaluate(reopened.Snapshot).Status);
        Assert.Contains(reopened.Snapshot.AssemblyConstraints.Values,c=>c.SecondaryDatum==seatedRing);
        Assert.Contains(reopened.Snapshot.AssemblyConstraints.Values,c=>c.Contact==TangentContact.ConeCone&&Math.Abs(c.TargetAngleRad-(Math.PI/4+half))<1e-12);
    }

    [Fact]
    public async Task BallsAndRingsTouchConesRingsAndTheSidesOfCylindersAtAPoint()
    {
        var (initial,part)=TestDocuments.SinglePart();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(3,RigidTransform3d.Identity),"Ball",part));
        await session.ExecuteAsync(new AddBodyCommand(new ConeRecipe(10,2,8,RigidTransform3d.Translate(100,0,0)),"Cone",part));
        await session.ExecuteAsync(new AddBodyCommand(new TorusRecipe(8,2,RigidTransform3d.Translate(200,0,0)),"Ring",part));
        await session.ExecuteAsync(new AddBodyCommand(new TorusRecipe(10,5,RigidTransform3d.Translate(300,0,0)),"Thick",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(5,40,RigidTransform3d.Translate(400,0,0)),"Shaft",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(20,10,RigidTransform3d.Translate(500,0,0)),"Bore",part));
        Guid Body(string name)=>session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id.Value;
        var first=session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
        async Task<OccurrencePath> Insert(RigidTransform3d pose)
        {
            var slot=ComponentSlotId.New();
            await session.ExecuteAsync(AssemblyOccurrenceCommands.Insert(new(session.Snapshot.Id,[]),part,slot,"Copy",pose));
            return new(session.Snapshot.Id,[slot]);
        }
        Task<AssemblyDatumReference> Pick(OccurrencePath path,string body,AssemblyDatumGeometry kind)=>
            Face(session,kernel,path,new BodyId(Body(body)),d=>d.Geometry==kind);
        RigidTransform3d World(OccurrencePath path)=>session.Snapshot.EnumerateOccurrences().Single(o=>o.Path.Equals(path)).WorldTransform;
        async Task<AssemblyConstraint> Touch(AssemblyDatumReference reference,AssemblyDatumReference moving,TangentContact contact,double distance,double angle=0)
        {
            var id=AssemblyConstraintId.New();
            await session.ExecuteAsync(AssemblyConstraintCommands.AddDatumPair(id,"Touch",AssemblyConstraintKind.Tangent,reference,moving));
            var relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(contact,relation.Contact);Assert.Equal(distance,relation.TargetDistanceMm,9);Assert.Equal(angle,relation.TargetAngleRad,12);
            Assert.Equal(1,relation.TangentRowCount);
            Assert.Equal(AssemblyConstraintStatus.Unsatisfied,relation.Evaluate(session.Snapshot).Status);
            await session.ExecuteAsync(AssemblyConstraintCommands.AdjustPair(id));
            relation=session.Snapshot.AssemblyConstraints[id];
            Assert.Equal(AssemblyConstraintStatus.Satisfied,relation.Evaluate(session.Snapshot).Status);
            Assert.DoesNotContain(id,AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
            return relation;
        }
        // Signed distance from a cone (apex, axis into the opening, half-angle), outward positive.
        static double FromCone(Vector3d x,Vector3d apex,Vector3d axis,double half)
        {
            var v=x-apex;double h=v.Dot(axis);double rho=(v-axis*h).Length;return rho*Math.Cos(half)-h*Math.Sin(half);
        }
        static double FromCircle(Vector3d x,Vector3d centre,Vector3d axis,double radius)
        {
            var v=x-centre;double h=v.Dot(axis);double rho=(v-axis*h).Length;return Math.Sqrt((rho-radius)*(rho-radius)+h*h);
        }
        var cone=await Pick(first,"Cone",AssemblyDatumGeometry.ConeFace);var ball=await Pick(first,"Ball",AssemblyDatumGeometry.SphereFace);
        Assert.Equal(Math.PI/4,cone.HalfAngleRad,9);
        var apex=World(first).Apply(cone.LocalPoint);var coneAxis=cone.LocalAxis;

        // A ball against the cone from outside (its centre its radius out from the surface) and inside it (its radius in).
        var outside=await Insert(RigidTransform3d.Translate(112,0,3));
        await Touch(cone,await Pick(outside,"Ball",AssemblyDatumGeometry.SphereFace),TangentContact.ConePoint,3);
        Assert.Equal(3,FromCone(World(outside).Apply(ball.LocalPoint),apex,coneAxis,Math.PI/4),7);
        var countersunk=await Insert(RigidTransform3d.Translate(100,0,2));
        await Touch(cone,await Pick(countersunk,"Ball",AssemblyDatumGeometry.SphereFace),TangentContact.ConePoint,3,Math.PI);
        Assert.Equal(-3,FromCone(World(countersunk).Apply(ball.LocalPoint),apex,coneAxis,Math.PI/4),7);
        // The cone moved against a ball (the reference the other way round).
        var coneOnBall=await Insert(RigidTransform3d.Translate(-112,0,-3));
        await Touch(ball,await Pick(coneOnBall,"Cone",AssemblyDatumGeometry.ConeFace),TangentContact.PointCone,3);

        // A ring beside the cone touches it from outside at its tube radius.
        var ring=await Pick(first,"Ring",AssemblyDatumGeometry.TorusFace);
        await Touch(cone,await Pick(await Insert(RigidTransform3d.Translate(-80,0,3)),"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.ConeTorus,2);

        // A ball through the ring's hole touches its inner side (8 from the middle circle is 3 + 2 = 5 when touching); a ball in
        // the thick ring's tube (radius 5) touches it from inside: 5 - 3 = 2 from the middle circle.
        var holed=await Insert(RigidTransform3d.Translate(200,0,0));
        await Touch(ring,await Pick(holed,"Ball",AssemblyDatumGeometry.SphereFace),TangentContact.TorusPoint,5);
        Assert.Equal(5,FromCircle(World(holed).Apply(ball.LocalPoint),new(200,0,0),Vector3d.UnitZ,8),7);
        var thick=await Pick(first,"Thick",AssemblyDatumGeometry.TorusFace);
        var grooved=await Insert(RigidTransform3d.Translate(310,0,.5));
        await Touch(thick,await Pick(grooved,"Ball",AssemblyDatumGeometry.SphereFace),TangentContact.TorusPoint,2);
        Assert.Equal(2,FromCircle(World(grooved).Apply(ball.LocalPoint),new(300,0,0),Vector3d.UnitZ,10),7);

        // Linked rings: their middle circles end the sum of the tube radii apart; a thin ring inside the thick one's tube touches it
        // from inside, the difference.
        var link=await Insert(new RigidTransform3d(new(14,0,0),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),Math.PI/2)));
        await Touch(ring,await Pick(link,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.TorusTorus,4);
        var nested=await Insert(RigidTransform3d.Translate(101.5,0,0));
        await Touch(thick,await Pick(nested,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.TorusTorus,3);
        // A thin ring tilted inside the tube cannot touch the wall from inside by sliding alone. Sampled at 12 of its points, its
        // greatest distance is a lower bound; it changes no faster than the ring slides, so a grid of slides whose cells reach less
        // than the excess proves it (slides beyond 10.5 put a point of the ring too far out in any case).
        var tiltedStart=new RigidTransform3d(new(101,0,.5),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),.3));
        var spokes=Enumerable.Range(0,12).Select(i=>tiltedStart.Rotation.Rotate(new(8*Math.Cos(i*Math.PI/6),8*Math.Sin(i*Math.PI/6),0))).ToArray();
        const double cell=.25;double least=double.PositiveInfinity;
        for(double x=-10.5;x<=10.5;x+=cell)for(double y=-10.5;y<=10.5;y+=cell)for(double z=-10.5;z<=10.5;z+=cell)
        {
            double greatest=0;
            foreach(var spoke in spokes)greatest=Math.Max(greatest,FromCircle(spoke+new Vector3d(x,y,z),Vector3d.Zero,Vector3d.UnitZ,10));
            least=Math.Min(least,greatest);
        }
        Assert.True(least>3+cell*Math.Sqrt(3)/2);
        // So the adjustment turns it as well, whichever ring moves; its centre stays near.
        var tilted=await Insert(tiltedStart);
        await Touch(thick,await Pick(tilted,"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.TorusTorus,3);
        Assert.True(World(tilted).Rotation.Rotate(ring.LocalAxis).Dot(tiltedStart.Rotation.Rotate(ring.LocalAxis))<Math.Cos(1e-3));
        Assert.True((World(tilted).Apply(ring.LocalPoint)-tiltedStart.Apply(ring.LocalPoint)).Length<3);
        var sleeveStart=new RigidTransform3d(new(-99,0,.5),Quaterniond.FromAxisAngle(new Vector3d(1,0,0),.3));
        var sleeve=await Insert(sleeveStart);
        await Touch(ring,await Pick(sleeve,"Thick",AssemblyDatumGeometry.TorusFace),TangentContact.TorusTorus,3);
        Assert.True(World(sleeve).Rotation.Rotate(thick.LocalAxis).Dot(sleeveStart.Rotation.Rotate(thick.LocalAxis))<Math.Cos(1e-3));
        // One that can reach by sliding is not turned.
        Assert.Equal(1,World(nested).Rotation.Rotate(ring.LocalAxis).Dot(ring.LocalAxis),12);

        // A ring leaning on the side of the shaft (5 + 2) and lying inside the bore against its wall (20 - 2).
        var shaft=await Pick(first,"Shaft",AssemblyDatumGeometry.CylinderFace);
        await Touch(shaft,await Pick(await Insert(RigidTransform3d.Translate(220,0,10)),"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.AxisTorus,7);
        var bore=await Pick(first,"Bore",AssemblyDatumGeometry.CylinderFace);
        await Touch(bore,await Pick(await Insert(RigidTransform3d.Translate(305,0,5)),"Ring",AssemblyDatumGeometry.TorusFace),TangentContact.AxisTorus,18);
        // The ring (8 + 2) cannot lie inside the shaft's 5 mm "bore", so touching it from inside (5 - 2) is refused.
        var leaning=session.Snapshot.AssemblyConstraints.Values.Single(c=>c.Contact==TangentContact.AxisTorus&&c.PrimaryDatum==shaft);
        Assert.Throws<CadValidationException>(()=>(leaning with{TargetDistanceMm=3}).Validate(session.Snapshot.Id));
        // A large hoop leaning along the shaft comes near it at two places, one slightly nearer: that one counts, as a fine
        // search all round the hoop confirms.
        var hoop=ring with{RadiusMm=100,MinorRadiusMm=2};
        var hoopAxis=new Vector3d(1,.03,.02).Normalized();var hoopCentre=new Vector3d(10,-3,40);
        double residual=AssemblyConstraint.TangentResidual(TangentContact.AxisTorus,Vector3d.Zero,Vector3d.UnitZ,hoopCentre,hoopAxis,7,shaft,hoop,0)[0];
        var u=hoopAxis.Cross(Vector3d.UnitZ).Normalized();var w=hoopAxis.Cross(u);
        double nearest=Enumerable.Range(0,400000).Min(i=>
        {
            double t=2*Math.PI*i/400000;var p=hoopCentre+(u*Math.Cos(t)+w*Math.Sin(t))*100;return Math.Sqrt(p.X*p.X+p.Y*p.Y);
        });
        Assert.Equal(nearest-7,residual,6);

        // Distances and angles no face pair touches at are refused.
        var anyRelation=session.Snapshot.AssemblyConstraints.Values.First(c=>c.Contact==TangentContact.ConePoint);
        Assert.Throws<CadValidationException>(()=>(anyRelation with{TargetDistanceMm=2}).Validate(session.Snapshot.Id));
        Assert.Throws<CadValidationException>(()=>(anyRelation with{TargetAngleRad=1}).Validate(session.Snapshot.Id));

        // Solved together, saved with their declaration and read back still touching.
        Assert.Empty(AssemblySolveCommands.Plan(session.Snapshot).Report.Conflicting);
        using var files=new TestFiles();var path=files.PathFor("points.cadoryx");var storage=new CadDocumentStorage();
        await session.SaveAsync(storage,path);
        Assert.Contains("cadoryx.point-contacts.1",CadoryxArchive.Manifest(path).RequiredCapabilities);
        Assert.Equal("0.7.14",CadoryxArchive.Manifest(path).ApplicationVersion);
        using var reopened=await storage.LoadAsync(path,assets);
        Assert.All(reopened.Snapshot.AssemblyConstraints.Values,c=>Assert.Equal(AssemblyConstraintStatus.Satisfied,c.Evaluate(reopened.Snapshot).Status));
    }
}
