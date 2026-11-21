using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;

namespace Cadoryx.Tests.Features;

public sealed class PasteBodiesTests
{
    [Fact]
    public async Task CopiesArePastedInPlaceAsOneStepPrimitivesStayParametric()
    {
        var (initial,part)=TestDocuments.SinglePart();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(1,2,3)),"Block",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,4,4,RigidTransform3d.Identity),"A",part));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,20,RigidTransform3d.Identity),"B",part));
        var a=session.Snapshot.Bodies.Values.Single(b=>b.Name=="A").Id;var b=session.Snapshot.Bodies.Values.Single(x=>x.Name=="B").Id;
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[a,b]));
        var block=session.Snapshot.Bodies.Values.Single(x=>x.Name=="Block");
        var cut=session.Snapshot.Bodies.Values.Single(x=>x.Id!=block.Id);

        var copied=new[]{CopiedBody.From(session.Snapshot,block.Id),CopiedBody.From(session.Snapshot,cut.Id)};
        Assert.IsType<BoxRecipe>(copied[0].Recipe);
        Assert.Equal(new TransformRecipe(cut.Geometry,RigidTransform3d.Identity),copied[1].Recipe);

        var before=session.Snapshot;
        await session.ExecuteAsync(new PasteBodiesCommand(copied,null));
        var added=session.Snapshot.Bodies.Values.Where(x=>!before.Bodies.ContainsKey(x.Id)).ToArray();
        Assert.Equal(2,added.Length);
        Assert.All(added,x=>Assert.Equal(part,x.PartId));
        var blockCopy=added.Single(x=>session.Snapshot.Features[x.Producer!.Value].Recipe is BoxRecipe);
        Assert.StartsWith("Block",blockCopy.Name);Assert.NotEqual("Block",blockCopy.Name);
        Assert.Equal(block.Geometry.VolumeMm3,blockCopy.Geometry.VolumeMm3,6);
        Assert.True(MovePrimitiveBodyCommand.CanMove(session.Snapshot,session.Snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path,blockCopy.Id));
        var cutCopy=added.Single(x=>x.Id!=blockCopy.Id);
        Assert.Equal(cut.Geometry.VolumeMm3,cutCopy.Geometry.VolumeMm3,6);

        // One undo removes the whole paste.
        await session.UndoAsync();
        Assert.Equal(before.Bodies.Keys.ToHashSet(),session.Snapshot.Bodies.Keys.ToHashSet());
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new PasteBodiesCommand([],null)));
    }

    [Fact]
    public async Task ACopiedSolidPastesIntoAnotherDocumentAfterItsSourceHasClosed()
    {
        CopiedBody copied;double volume;
        var (first,part)=TestDocuments.SinglePart();
        await using(var source=new CadDocumentSession(first,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher()))
        {
            await source.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,4,4,RigidTransform3d.Identity),"A",part));
            await source.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,2,20,RigidTransform3d.Identity),"B",part));
            var ids=source.Snapshot.Bodies.Keys.ToArray();
            await source.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,ids));
            var cut=source.Snapshot.Bodies.Values.Single();volume=cut.Geometry.VolumeMm3;
            copied=CopiedBody.From(source.Snapshot,cut.Id,source.Assets);
            Assert.NotEmpty(copied.Assets);
        }
        var (second,target)=TestDocuments.SinglePart();
        await using var other=new CadDocumentSession(second,new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await other.ExecuteAsync(new PasteBodiesCommand([copied],target));
        Assert.Equal(volume,other.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,6);
    }
}
