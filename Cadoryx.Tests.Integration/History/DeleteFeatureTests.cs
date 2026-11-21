using Cadoryx.Commands;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.History;

public sealed class DeleteFeatureTests
{
    [Fact]
    public async Task DeletingTheLastFeatureRestoresItsInputsAndAnythingStillInUseIsRefused()
    {
        var (initial,part)=TestDocuments.SinglePart();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Block",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,20,RigidTransform3d.Identity),"Tool",part));
        var block=session.Snapshot.Features.Values.Single(f=>f.Name=="Block");var tool=session.Snapshot.Features.Values.Single(f=>f.Name=="Tool");
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[block.OutputBodyId,tool.OutputBodyId]));
        var cut=session.Snapshot.Features.Values.Single(f=>f.Recipe is BooleanRecipe);
        Assert.Equal(cut.OutputBodyId,Assert.Single(session.Snapshot.Bodies.Keys));

        // Upstream features feed the cut, and its body is built from them: both are refused without a change.
        var before=session.Snapshot;
        var used=await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new DeleteFeatureCommand(block.Id)));
        Assert.Contains(cut.Name,used.Message);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new DeleteBodyCommand(cut.OutputBodyId)));
        Assert.Same(before,session.Snapshot);

        // Deleting the cut brings back the two bodies it consumed, with their identities and names.
        await session.ExecuteAsync(new DeleteFeatureCommand(cut.Id));
        var after=session.Snapshot;
        Assert.False(after.Features.ContainsKey(cut.Id));
        Assert.DoesNotContain(cut.Id,((PartDefinition)after.Definitions[part]).Features);
        Assert.Equal(new HashSet<BodyId>{block.OutputBodyId,tool.OutputBodyId},after.Bodies.Keys.ToHashSet());
        Assert.Equal("Block",after.Bodies[block.OutputBodyId].Name);
        Assert.Equal(1000,after.Bodies[block.OutputBodyId].Geometry.VolumeMm3,6);

        await session.UndoAsync();
        Assert.Equal(cut.OutputBodyId,Assert.Single(session.Snapshot.Bodies.Keys));
        await session.RedoAsync();
        Assert.Equal(2,session.Snapshot.Bodies.Count);

        // A topology reference to the block's face keeps the block; the message says what holds it.
        var face=TopologyReference.Box(session.Snapshot,block.Id,BoxBoundary.ZMax);
        await session.ExecuteAsync(new EditDocumentCommand("Reference",s=>s with{TopologyReferences=s.TopologyReferences.Add(face.Id,face)}));
        before=session.Snapshot;
        var held=await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new DeleteBodyCommand(block.OutputBodyId)));
        Assert.Contains("TopologyReferences",held.Message);
        Assert.Same(before,session.Snapshot);

        // A body made by a feature with no inputs goes with its feature.
        await session.ExecuteAsync(new DeleteBodyCommand(tool.OutputBodyId));
        Assert.False(session.Snapshot.Features.ContainsKey(tool.Id));
        Assert.False(session.Snapshot.Bodies.ContainsKey(tool.OutputBodyId));

        // A body without a producer (a frozen result) is removed on its own.
        var frozen=session.Snapshot.Bodies[block.OutputBodyId] with{Id=BodyId.New(),Name="Frozen",Producer=null};
        await session.ExecuteAsync(new EditDocumentCommand("Freeze",s=>
        {
            var owner=(PartDefinition)s.Definitions[part];
            return s with{Bodies=s.Bodies.Add(frozen.Id,frozen),Definitions=s.Definitions.SetItem(part,owner with{Bodies=owner.Bodies.Add(frozen.Id)})};
        }));
        await session.ExecuteAsync(new DeleteBodyCommand(frozen.Id));
        Assert.False(session.Snapshot.Bodies.ContainsKey(frozen.Id));
        Assert.True(session.Snapshot.Bodies.ContainsKey(block.OutputBodyId));
        Assert.DoesNotContain(frozen.Id,((PartDefinition)session.Snapshot.Definitions[part]).Bodies);
    }

    [Fact]
    public async Task DeletingTheViewportSelectionIsOneStepAndAllOrNothing()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Identity),"A",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(5,0,0)),"B",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(1,1,1,RigidTransform3d.Translate(10,0,0)),"C",part));
        BodyId Body(string name)=>session.Snapshot.Bodies.Values.Single(b=>b.Name==name).Id;
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            SelectionTarget Target(BodyId id)=>new(session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path,id,session.Snapshot.Bodies[id].Geometry.Revision);
            Assert.False(vm.CanDeleteSelection);
            Assert.False(await vm.DeleteSelectionAsync());

            // C is held by a topology reference: deleting A and C together changes nothing.
            var face=TopologyReference.Box(session.Snapshot,session.Snapshot.Bodies[Body("C")].Producer!.Value,BoxBoundary.ZMax);
            await session.ExecuteAsync(new EditDocumentCommand("Reference",s=>s with{TopologyReferences=s.TopologyReferences.Add(face.Id,face)}));
            var before=session.Snapshot;
            vm.Selection.Replace([Target(Body("A")),Target(Body("C"))]);
            Assert.True(vm.CanDeleteSelection);
            Assert.False(await vm.DeleteSelectionAsync());
            Assert.Same(before,session.Snapshot);

            vm.Selection.Replace([Target(Body("A")),Target(Body("B"))]);
            Assert.True(await vm.DeleteSelectionAsync());
            Assert.Equal("C",Assert.Single(session.Snapshot.Bodies.Values).Name);
            Assert.Empty(vm.Selection.Items);
            await session.UndoAsync();
            Assert.Equal(3,session.Snapshot.Bodies.Count);
        }
        finally{vm.Detach();}
    }
}
