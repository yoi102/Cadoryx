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
        await session.SaveAsync(storage,path);
        using var reopened=await storage.LoadAsync(path,assets);
        var stored=reopened.Snapshot.AssemblyConstraints[id];
        Assert.Equal(AssemblyConstraintKind.Tangent,stored.Kind);Assert.Equal(2,stored.TargetDistanceMm,9);
        Assert.Equal(AssemblyConstraintStatus.Satisfied,stored.Evaluate(reopened.Snapshot).Status);
    }
}
