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

/// <summary>
/// 2026-12-04: the cut faces of every section plane share one fill (the user's reference was a "cutting plane options" dialog), and a plane
/// can be turned by its gizmo, so it carries a normal.
/// </summary>
public sealed class SectionCapAppearanceTests
{
    [Fact] public void APlaneRejectsAnInvalidNormalOrOffsetBeforeChanging()
    {
        var plane=new ViewportSectionPlaneViewModel(SectionAxis.X,5);
        var before=plane.View;
        Assert.Throws<CadValidationException>(()=>plane.Normal=Vector3d.Zero);
        Assert.Throws<CadValidationException>(()=>plane.Normal=new(double.NaN,0,1));
        Assert.Throws<CadValidationException>(()=>plane.OffsetMm=double.PositiveInfinity);
        Assert.Equal(before,plane.View);Assert.False(plane.IsTilted);
        plane.Normal=new(0,0,3);Assert.True(plane.IsTilted);Assert.Equal(new Vector3d(0,0,1),plane.View.UnitNormal);
        plane.Normal=new(2,0,0);Assert.False(plane.IsTilted);
    }

    [Fact] public async Task OneFillServesEveryPlaneAndTheOptionsChangeItOnlyOnApply()
    {
        await using var f=await Fixture.Create();var review=f.Vm.Review;
        review.ToggleViewportSectionCommand.Execute(null);review.AddViewportSectionCommand.Execute("X");
        Assert.Equal(2,review.SectionPlanes.Count);
        var red=new SectionCapAppearance(true,0xC0FF0000,true,SectionHatch.Grid,0xFF0000FF);
        review.SectionCap=red;
        Assert.All(review.SectionSnapshots,section=>Assert.Equal(red,section.Cap));Assert.Equal(red,review.Section.Cap);
        var kept=review.SectionSnapshots;
        // The ribbon's fill switch turns the fill of every plane off and on; earlier snapshots keep theirs.
        review.SectionFillEnabled=false;
        Assert.All(review.SectionSnapshots,section=>Assert.False(section.Cap!.Fill));Assert.All(kept,section=>Assert.True(section.Cap!.Fill));
        review.SectionFillEnabled=true;
        var options=new SectionCapSettingsViewModel(review);
        Assert.True(options.FillEnabled);Assert.Equal(0xFFFF0000u,options.FillColor);Assert.Equal(0xC0,options.Alpha);
        Assert.True(options.PatternEnabled);Assert.Equal(SectionHatch.Grid,options.Pattern);Assert.Equal(0xFF0000FFu,options.PatternColor);
        options.FillColor=0xFF00FF00;options.Alpha=64;options.Pattern=SectionHatch.Checkerboard;options.PatternColor=0xFF123456;options.PatternEnabled=false;
        // 2026-12-06: each change applies at once (the options window has one Close, where it had OK, Close and Apply).
        Assert.Equal(new SectionCapAppearance(true,0x4000FF00,false,SectionHatch.Checkerboard,0xFF123456),review.SectionCap);
        Assert.All(review.SectionSnapshots,section=>Assert.Equal(review.SectionCap,section.Cap));
        review.ResetSectionCommand.Execute(null);Assert.Empty(review.Section.Planes());Assert.Equal(0x4000FF00u,review.SectionCap.FillArgb);
    }

    [Fact] public async Task TheGizmoMovesAndTurnsOnlyTheChosenPlaneAndKeepsItOnTheModel()
    {
        await using var f=await Fixture.Create();var review=f.Vm.Review;
        // Adding a plane from the ribbon starts the section mode.
        review.AddViewportSectionCommand.Execute("X");Assert.True(review.IsViewportSection);
        review.AddViewportSectionCommand.Execute("Z");Assert.Equal(SectionAxis.Z,review.ActiveSectionPlane!.Axis);
        review.MoveViewportSectionPlane(SectionAxis.Z,Vector3d.UnitZ,20);Assert.Equal(20,review.Section.OffsetMm,9);
        // A request for a plane that is not the chosen one changes nothing.
        review.MoveViewportSectionPlane(SectionAxis.X,new(1,0,0),3);Assert.Equal(5,review.SectionPlanes.Single(p=>p.Axis==SectionAxis.X).OffsetMm,9);
        // Turned 30° about X through the middle of the box (5, 10, 20).
        double angle=Math.PI/6;var normal=new Vector3d(0,-Math.Sin(angle),Math.Cos(angle));
        var (turned,offset)=SectionPlaneGeometry.Turn(Vector3d.UnitZ,new(5,10,20),new(1,0,0),angle);
        Assert.True((turned-normal).Length<1e-12);
        review.MoveViewportSectionPlane(SectionAxis.Z,turned,offset);
        Assert.True(review.ActiveSectionPlane!.IsTilted);Assert.True((review.Section.UnitNormal-normal).Length<1e-12);
        Assert.Equal(offset,review.Section.OffsetMm,9);
        var plane=Assert.Single(review.SectionSnapshots.Single(s=>s.Axis==SectionAxis.Z).Planes());
        Assert.True((plane.Normal-normal).Length<1e-12);Assert.Equal(-offset,plane.D,9);
        // The range now runs along the turned normal over the box 10 x 20 x 30, with its 5% margin.
        var (min,max)=SectionPlaneGeometry.Range(new(Vector3d.Zero,new(10,20,30)),normal);double margin=(max-min)*.05;
        // The scene box carries OCCT's bounding tolerance, a little over the exact 10 x 20 x 30.
        Assert.Equal(min-margin,review.SectionMinimum,5);Assert.Equal(max+margin,review.SectionMaximum,5);
        review.MoveViewportSectionPlane(SectionAxis.Z,turned,1e9);Assert.Equal(review.SectionMaximum,review.Section.OffsetMm,9);
        // A press on the X plane's sheet chooses it; it is still square to its axis.
        review.SelectViewportSection(SectionAxis.X);
        Assert.Equal(SectionAxis.X,review.Section.Axis);Assert.Null(review.ActiveSectionPlane!.Normal);Assert.Equal(new Vector3d(1,0,0),review.Section.UnitNormal);
        Assert.Same(f.Original,f.Session.Snapshot);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        public required CadDocumentSession Session {get;init;}
        public required CadDocumentViewModel Vm {get;init;}
        public required DocumentSnapshot Original {get;init;}
        public static async Task<Fixture> Create()
        {
            var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
            var session=new CadDocumentSession(DocumentSnapshot.Create("Section fills"),assets,kernel,new InlineSessionDispatcher());
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
            return new(){Session=session,Vm=new CadDocumentViewModel(session,kernel,new CadMessageLog()),Original=session.Snapshot};
        }
        public async ValueTask DisposeAsync(){Vm.Detach();await Session.DisposeAsync();}
    }
}
