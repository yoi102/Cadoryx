using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>Lines clicked on the work plane in the viewport become a sketch.</summary>
public sealed class ViewportSketchTests
{
    [Fact]
    public async Task ClicksOnTheWorkPlaneChainLinesAndClosingKeepsOneOutline()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch();
            Assert.True(vm.IsViewportSketching);Assert.True(vm.IsViewportConstructing);
            // A pointer move only shows where the next line would go.
            Assert.Single(vm.ViewportSketchPointer(new(5,5,0),click:false));Assert.Empty(vm.ViewportSketchPoints);
            foreach(var p in new Vector3d[]{new(0,0,0),new(30,0,0),new(30,20,0),new(30,20,0)})vm.ViewportSketchPointer(p,click:true);
            Assert.Equal(3,vm.ViewportSketchPoints.Count); // The repeated click (a double-click) adds nothing.
            vm.ViewportSketchPointer(new(0,0,0),click:true); // Back on the first point: closed.
            Assert.True(await vm.FinishViewportSketchAsync());
            Assert.False(vm.IsViewportSketching);Assert.Empty(vm.ViewportSketchPoints);
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(part,sketch.PartId);Assert.Equal(3,sketch.Lines.Length);Assert.Equal(3,sketch.Points.Length);
            Assert.Equal(new[]{0.0,30.0},sketch.Points.Select(p=>p.Position.X).Distinct().Order());

            // Esc drops an unfinished outline; a single point is not a line.
            vm.StartViewportSketch();vm.ViewportSketchPointer(new(1,1,0),true);vm.CancelViewportSketch();
            Assert.False(vm.IsViewportSketching);Assert.Single(session.Snapshot.Sketches);
            vm.StartViewportSketch();vm.ViewportSketchPointer(new(1,1,0),true);
            Assert.False(await vm.FinishViewportSketchAsync());Assert.Single(session.Snapshot.Sketches);
            // One undo removes the sketch.
            await session.UndoAsync();Assert.Empty(session.Snapshot.Sketches);
        }
        finally{vm.Detach();}
    }
}
