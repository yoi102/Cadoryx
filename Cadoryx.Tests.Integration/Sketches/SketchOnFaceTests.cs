using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Sketches;

public sealed class SketchOnFaceTests
{
    [Fact]
    public async Task APickedPlanarFaceBecomesAFaceDatumForTheSketch()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Block",part));
        await session.ExecuteAsync(new AddBodyCommand(new CylinderRecipe(3,5,RigidTransform3d.Translate(40,0,0)),"Pin",part));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var snapshot=session.Snapshot;var path=snapshot.EnumerateOccurrences().Single(o=>o.DefinitionId==part).Path;
            async Task<(BodyId Body,DatumSourceSlot Slot)> Face(string body,ExactDatumKind kind)
            {
                var b=snapshot.Bodies.Values.Single(x=>x.Name==body);
                var page=await kernel.InspectDatumSourcesAsync(snapshot,b.Producer!.Value,b.Geometry.Revision,session.Assets,0,50);
                return (b.Id,page.Items.First(s=>s.Geometry?.Kind==kind&&s.ShapeKind.Contains("FACE",StringComparison.OrdinalIgnoreCase)));
            }
            var (block,top)=await Face("Block",ExactDatumKind.Plane);

            // The viewport pick completes the request with the new datum.
            var picked=vm.PickSketchFaceAsync();
            Assert.True(vm.IsSketchFacePickPending);
            await vm.ReceiveSketchFacePickAsync(path,block,top.Index,top.Selection!.Fingerprint);
            var id=Assert.IsType<Guid>(await picked);
            Assert.False(vm.IsSketchFacePickPending);
            var datum=session.Snapshot.Datums.Planes[id];
            Assert.Equal(DatumSourceKind.ExactFace,datum.Primary.Kind);
            Assert.Equal(part,datum.PartId);
            var normal=datum.Frame.Rotation.Rotate(Vector3d.UnitZ);var expected=top.Geometry!.Direction.Normalized();
            Assert.True(Math.Abs(normal.Dot(expected))>1-1e-9);

            // A curved face is refused; Esc (cancel) ends a pending pick with no datum.
            var (pin,side)=await Face("Pin",ExactDatumKind.Cylinder);
            await Assert.ThrowsAsync<CadValidationException>(()=>vm.CreateFaceDatumAsync(path,pin,side.Index,side.Selection!.Fingerprint));
            var cancelled=vm.PickSketchFaceAsync();vm.CancelSketchFacePick();
            Assert.Null(await cancelled);
            Assert.Single(session.Snapshot.Datums.Planes);
        }
        finally{vm.Detach();}
    }
}
