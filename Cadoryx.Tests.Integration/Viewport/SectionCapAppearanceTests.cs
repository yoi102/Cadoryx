using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Tests.Viewport;

public sealed class SectionCapAppearanceTests
{
    [Fact] public void InvalidFillAndTransparentColorsAreRejectedBeforeChangingThePlane()
    {
        var plane=new ViewportSectionPlaneViewModel(SectionAxis.X,5);
        var before=plane.View;
        Assert.Throws<CadValidationException>(()=>plane.Fill=(SectionFill)999);
        Assert.Throws<CadValidationException>(()=>plane.Hatch=(SectionHatch)999);
        Assert.Throws<CadValidationException>(()=>plane.CapArgb=0x40FF0000);
        Assert.Equal(before,plane.View);
        new SectionView(true,SectionAxis.X,5,Cap:null).Validate();
    }
    [Fact] public async Task EachPlaneKeepsItsOwnAppearanceAcrossActiveChangesAndDragging()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Section fills"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var original=session.Snapshot;
            vm.Review.ToggleViewportSectionCommand.Execute(null);
            var z=vm.Review.ActiveSectionPlane!;z.Fill=SectionFill.Hatch;z.Hatch=SectionHatch.CrossDiagonal;z.CapArgb=0xFF1246AB;
            vm.Review.AddViewportSectionCommand.Execute("X");
            var x=vm.Review.ActiveSectionPlane!;x.Fill=SectionFill.None;x.CapArgb=0xFFABCDEF;
            vm.Review.AddViewportSectionCommand.Execute("Z");vm.Review.MoveViewportSection(12);
            Assert.Equal(new SectionCapAppearance(SectionFill.Hatch,0xFF1246AB,SectionHatch.CrossDiagonal),vm.Review.Section.Cap);
            var snapshot=vm.Review.SectionSnapshots.Single(section=>section.Axis==SectionAxis.Z);
            z.Fill=SectionFill.Solid;
            Assert.Equal(SectionFill.Hatch,snapshot.Cap!.Fill);
            Assert.Equal(SectionFill.None,x.Fill);Assert.Equal(0xFFABCDEFu,x.CapArgb);
            vm.Review.EndViewportReview();
            Assert.Equal(2,vm.Review.SectionSnapshots.Count);Assert.Same(original,session.Snapshot);
            vm.Review.ResetSectionCommand.Execute(null);Assert.Empty(vm.Review.Section.Planes());
        }
        finally{vm.Detach();}
    }
}
