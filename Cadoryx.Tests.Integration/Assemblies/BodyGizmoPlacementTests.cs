using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Commands.Features;

namespace Cadoryx.Tests.Assemblies;

public sealed class BodyGizmoPlacementTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MovingOnePrimitiveInMultiBodyPartLeavesBoardAndComponentPlacementUntouched(bool rotate)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();using var files=new TestFiles();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Board"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,40,2,RigidTransform3d.Identity),"Board"));
        var board=Assert.Single(session.Snapshot.Bodies.Values);var part=board.PartId;
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,6,8,RigidTransform3d.Translate(8,9,10)),"Box",part));
        var box=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Box");
        var occurrence=Assert.Single(session.Snapshot.EnumerateOccurrences());
        await session.ExecuteAsync(DocumentEdits.MoveOccurrence(occurrence.Path,new(new(100,20,30),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/2))));
        var before=session.Snapshot;occurrence=Assert.Single(before.EnumerateOccurrences());
        var delta=rotate?new RigidTransform3d(new(2,4,6),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/2)):RigidTransform3d.Translate(10,20,30);
        var expected=occurrence.WorldTransform.Inverse()*delta*occurrence.WorldTransform*((BoxRecipe)before.Features[box.Producer!.Value].Recipe).Placement;
        Assert.True(MovePrimitiveBodyCommand.CanMove(before,occurrence.Path,box.Id));
        await session.ExecuteAsync(new MovePrimitiveBodyCommand(occurrence.Path,box.Id,box.Geometry.Revision,delta));
        var moved=session.Snapshot;
        Assert.Same(board,moved.Bodies[board.Id]);Assert.Same(before.Definitions,moved.Definitions);
        var recipe=Assert.IsType<BoxRecipe>(moved.Features[box.Producer.Value].Recipe);
        Assert.True((recipe.Placement.Translation-expected.Translation).Length<1e-9);
        Assert.True((recipe.Placement.Rotation.Rotate(Vector3d.UnitZ)-expected.Rotation.Rotate(Vector3d.UnitZ)).Length<1e-9);
        Assert.Equal(occurrence.WorldTransform,Assert.Single(moved.EnumerateOccurrences()).WorldTransform);
        Assert.NotEqual(box.Geometry.Revision,moved.Bodies[box.Id].Geometry.Revision);
        await session.UndoAsync();Assert.Same(before,session.Snapshot);
        await session.RedoAsync();Assert.Same(moved,session.Snapshot);
        string path=files.PathFor("body-only.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,assets);
        Assert.Equal(board,loaded.Snapshot.Bodies[board.Id]);
        Assert.Equal(recipe,loaded.Snapshot.Features[box.Producer.Value].Recipe);
        Assert.Equal(occurrence.WorldTransform,Assert.Single(loaded.Snapshot.EnumerateOccurrences()).WorldTransform);
        await Assert.ThrowsAsync<CadValidationException>(()=>session.ExecuteAsync(new MovePrimitiveBodyCommand(occurrence.Path,box.Id,box.Geometry.Revision,delta)));
    }

    [Fact]
    public void SectionDragUsesProjectedAxisAndIgnoresPerpendicularScreenMotion()
    {
        var drag=new SectionDragProjection(100,200,7,3,4);
        Assert.Equal(17,drag.OffsetAt(130,240),9);
        Assert.Equal(7,drag.OffsetAt(140,170),9);
        Assert.Equal(7,new SectionDragProjection(0,0,7,0,0).OffsetAt(99,99));
        Assert.Equal(12,new SectionDragProjection(0,0,7,0,-2).OffsetAt(0,-10));
    }
}
