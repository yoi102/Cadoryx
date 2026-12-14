using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Viewport;

public sealed class M8SolidHandleTests
{
    [Fact]
    public void HandlesRespectFeatureAndOccurrenceRotationAndScreenProjection()
    {
        var rotation=Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/2);
        var box=new BoxRecipe(10,20,30,new(new(4,5,6),rotation));
        var occurrence=RigidTransform3d.Translate(100,0,0);
        var handles=SolidDimensionHandles.Describe(box,occurrence);
        Assert.Equal(3,handles.Count);
        var x=Assert.Single(handles,h=>h.Dimension==SolidDimension.BoxX);
        Assert.InRange((x.WorldPoint-new Vector3d(94,15,21)).Length,0,1e-10);
        Assert.InRange((x.WorldAxis-new Vector3d(0,1,0)).Length,0,1e-10);
        Assert.Equal(15,SolidDimensionHandles.DragValue(10,10,20,20,20,(10,20),(12,20)),10);
        Assert.Equal(20,SolidDimensionHandles.DragValue(10,10,20,20,20,(10,20),(12,20),10),10);
        Assert.Throws<ArgumentOutOfRangeException>(()=>SolidDimensionHandles.DragValue(10,0,0,5,5,(0,0),(0,0)));
        // A 100 px stretch spanning 50 axis units: 10 px along it is 5 units.
        Assert.Equal(15,SolidDimensionHandles.DragValue(10,10,20,20,20,(10,20),(110,20),axisUnits:50),10);
        Assert.Throws<ArgumentOutOfRangeException>(()=>SolidDimensionHandles.DragValue(10,10,20,20,20,(10,20),(110,20),axisUnits:0));
        var cylinder=new CylinderRecipe(7,12,RigidTransform3d.Identity);
        Assert.Equal([SolidDimension.CylinderRadius,SolidDimension.CylinderHeight],
            SolidDimensionHandles.Describe(cylinder,RigidTransform3d.Identity).Select(h=>h.Dimension));
        var profile=new SketchProfile([new(0,0),new(4,0),new(0,4)]);
        Assert.Equal(SolidDimension.ExtrudeDistance,Assert.Single(SolidDimensionHandles.Describe(
            new ExtrudeRecipe(profile,8,RigidTransform3d.Identity),RigidTransform3d.Identity)).Dimension);
    }

    /// <summary>
    /// 2026-12-14 audit: a size ball stays under the cursor while it is dragged, a symmetric extrusion's too. That ball sits at half the
    /// distance, so its axis is half a unit long; with a whole unit it moved at half the cursor's speed. The viewport's arithmetic is
    /// replayed here on a side view at 2 px/mm: a 100 px axis stretch, a 20 px drag, then the ball of the dragged value is found again.
    /// </summary>
    [Theory]
    [InlineData(ExtrusionSide.Positive)]
    [InlineData(ExtrusionSide.Negative)]
    [InlineData(ExtrusionSide.Symmetric)]
    public void TheExtrusionSizeBallFollowsTheCursor(ExtrusionSide side)
    {
        const double perMillimetre=2;
        static (int X,int Y) Screen(Vector3d p)=>((int)Math.Round(p.X*perMillimetre),(int)Math.Round(-p.Z*perMillimetre));
        var profile=new SketchProfile([new(0,0),new(4,0),new(0,4)]);
        ExtrudeRecipe At(double distance)=>new(profile,distance,RigidTransform3d.Identity,new ExtrusionOptions(side));
        var handle=Assert.Single(SolidDimensionHandles.Describe(At(20),RigidTransform3d.Identity));
        double units=100/(perMillimetre*handle.WorldAxis.Length);
        var ball=Screen(handle.WorldPoint);var axis=Screen(handle.WorldPoint+handle.WorldAxis*units);
        int dx=Math.Sign(axis.X-ball.X)*20,dy=Math.Sign(axis.Y-ball.Y)*20;
        double value=SolidDimensionHandles.DragValue(handle.Value,ball.X,ball.Y,ball.X+dx,ball.Y+dy,ball,axis,axisUnits:units);
        var moved=Screen(Assert.Single(SolidDimensionHandles.Describe(At(value),RigidTransform3d.Identity)).WorldPoint);
        Assert.Equal((ball.X+dx,ball.Y+dy),moved);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HandleEditUsesExistingPreviewAndUndoTransaction(bool cylinder)
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Handles"),assets,kernel,new InlineSessionDispatcher());
        GeometryRecipe initial=cylinder?new CylinderRecipe(5,10,RigidTransform3d.Identity):
            new BoxRecipe(10,20,30,RigidTransform3d.Identity);
        await session.ExecuteAsync(new AddBodyCommand(initial,"Editable"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var feature=Assert.Single(session.Snapshot.Features.Values);
            vm.EditFeature(feature.Id);
            Assert.NotNull(vm.SolidHandleRecipe());
            double before=feature.Result.VolumeMm3;
            var dimension=cylinder?SolidDimension.CylinderRadius:SolidDimension.BoxX;
            vm.SetSolidHandleValue(dimension,15);
            Assert.False(vm.HasPreview);
            Assert.Equal(before,session.Snapshot.Features[feature.Id].Result.VolumeMm3);
            await vm.PreviewCommand.ExecuteAsync(null);
            Assert.True(vm.HasPreview,vm.ToolStatus);
            Assert.Equal(before,session.Snapshot.Features[feature.Id].Result.VolumeMm3);
            vm.SetSolidHandleValue(dimension,cylinder?5:10);
            Assert.False(vm.HasPreview);
            vm.SetSolidHandleValue(dimension,15);
            await vm.PreviewCommand.ExecuteAsync(null);
            await vm.ConfirmCommand.ExecuteAsync(null);
            Assert.NotEqual(before,session.Snapshot.Features[feature.Id].Result.VolumeMm3);
            await session.UndoAsync();
            Assert.Equal(before,session.Snapshot.Features[feature.Id].Result.VolumeMm3);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }
}
