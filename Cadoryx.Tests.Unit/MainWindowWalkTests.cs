using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (Blender's walk navigation, from the candidates left): the camera moves along its line of sight, sideways and
/// up, and turns about the eye; the document knows that a walk is going on and the views are asked to begin and end it.
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private static CadCamera Walker(Vector3d eye,Vector3d target,Vector3d up)=>new(eye,target,up,1.5,100,45,1,10000,true,true);
    private static void Near(Vector3d expected,Vector3d actual,double tolerance=1e-9)=>Assert.True((expected-actual).Length<tolerance,$"expected {expected}, got {actual}");

    [Fact]
    public void TheWalkMovesAlongTheLineOfSightSidewaysOnTheGroundAndUp()
    {
        // Looking along +Y, level, from 100 mm up.
        var camera=Walker(new(0,-200,100),new(0,0,100),new(0,0,1));
        var ahead=CadCameraMoves.Walk(camera,50,0,0);
        Near(new(0,-150,100),ahead.Eye);Near(new(0,50,100),ahead.Target);Near(camera.Up,ahead.Up);
        // To the right of one who looks along +Y is +X; up is the world's Z.
        Near(new(30,-200,100),CadCameraMoves.Walk(camera,0,30,0).Eye);Near(new(0,-200,120),CadCameraMoves.Walk(camera,0,0,20).Eye);
        var all=CadCameraMoves.Walk(camera,50,30,20);Near(new(30,-150,120),all.Eye);Near(all.Eye+(camera.Target-camera.Eye),all.Target);
        // Backwards, to the left and down are the negative amounts; nothing asked moves nothing.
        Near(new(-30,-250,80),CadCameraMoves.Walk(camera,-50,-30,-20).Eye);Assert.Same(camera,CadCameraMoves.Walk(camera,0,0,0));

        // Looking down at an angle: forward goes down along the line of sight, sideways stays on the ground.
        var down=Walker(new(0,-100,100),new(0,0,0),new Vector3d(0,1,1).Normalized());
        double part=Math.Sqrt(0.5);
        Near(new(0,-100+10*part,100-10*part),CadCameraMoves.Walk(down,10,0,0).Eye);
        var side=CadCameraMoves.Walk(down,0,10,0);Near(new(10,-100,100),side.Eye);
        // Straight down, the top of the picture pointing to +Y: to the right is +X still, and forward is down.
        var top=Walker(new(0,0,300),new(0,0,0),new(0,1,0));
        Near(new(10,0,300),CadCameraMoves.Walk(top,0,10,0).Eye);Near(new(0,0,290),CadCameraMoves.Walk(top,10,0,0).Eye);
        // A camera whose eye is its target cannot walk; an amount that is no number is refused.
        var none=Walker(new(1,2,3),new(1,2,3),new(0,0,1));Assert.Same(none,CadCameraMoves.Walk(none,5,5,5));
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.Walk(camera,double.NaN,0,0));
    }

    [Fact]
    public void LookingTurnsAboutTheEyeToTheRightAndUpAndNoSteeperThanTheLimit()
    {
        var camera=Walker(new(0,-200,100),new(0,0,100),new(0,0,1));
        // A quarter to the right of +Y is +X: the eye stays, the target goes round it at its distance, the picture stays level.
        var right=CadCameraMoves.Look(camera,90,0);
        Near(camera.Eye,right.Eye);Near(new(200,-200,100),right.Target,1e-6);Near(new(0,0,1),right.Up,1e-9);
        Near(new(-200,-200,100),CadCameraMoves.Look(camera,-90,0).Target,1e-6);
        // Upwards: the target rises, the distance stays, and the picture's upright leans back with it.
        var up=CadCameraMoves.Look(camera,0,30);
        Near(camera.Eye,up.Eye);Assert.Equal(200,(up.Target-up.Eye).Length,6);Assert.Equal(100+200*Math.Sin(Math.PI/6),up.Target.Z,6);
        Assert.True(Math.Abs(up.Up.Dot((up.Target-up.Eye).Normalized()))<1e-9&&up.Up.Z>0&&Math.Abs(up.Up.X)<1e-9);
        // Four quarters come back to the start.
        var round=camera;for(int turn=0;turn<4;turn++)round=CadCameraMoves.Look(round,90,0);
        Near(camera.Target,round.Target,1e-6);
        // Not past straight up or down: it stops one degree short, and comes back down from there.
        var steep=CadCameraMoves.Look(camera,0,500);
        Assert.Equal(CadCameraMoves.WalkPitchLimit,Math.Asin((steep.Target-steep.Eye).Normalized().Z)*180/Math.PI,6);
        Assert.Equal(-CadCameraMoves.WalkPitchLimit,Math.Asin((CadCameraMoves.Look(camera,0,-500).Target-camera.Eye).Normalized().Z)*180/Math.PI,6);
        Assert.Equal(CadCameraMoves.WalkPitchLimit-20,Math.Asin((CadCameraMoves.Look(steep,0,-20).Target-steep.Eye).Normalized().Z)*180/Math.PI,6);

        // From a view straight down whose picture has +Y at its top: looking up from there faces +Y, and the picture is level.
        var top=Walker(new(0,0,300),new(0,0,0),new(0,1,0));
        var raised=CadCameraMoves.Look(top,0,60);
        var sight=(raised.Target-raised.Eye).Normalized();
        Assert.True(sight.Y>0&&Math.Abs(sight.X)<1e-9,$"sight {sight}");Assert.Equal(-30,Math.Asin(sight.Z)*180/Math.PI,6);
        Assert.True(Math.Abs(raised.Up.X)<1e-9&&raised.Up.Z>0);
        // A camera rolled on its side is set level by the first look.
        var rolled=Walker(new(0,-200,100),new(0,0,100),new(1,0,0));
        Near(new(0,0,1),CadCameraMoves.Look(rolled,0,0).Up,1e-9);
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.Look(camera,double.PositiveInfinity,0));
    }

    [Fact]
    public async Task AWalkIsBegunInAViewEndedKeptOrGivenUpAndNotBegunWhileAToolDraws()
    {
        await using var f=new Fixture();
        Assert.False(f.Main.WalkViewCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        Assert.True(f.Main.WalkViewCommand.CanExecute(null));Assert.False(doc.IsWalking);
        var asked=new List<(bool Active,bool Keep)>();bool view=false;
        doc.ViewRequested+=(_,request)=>{if(request is CadViewRequest.Walk walk){asked.Add((walk.Active,walk.Keep));if(walk.Active&&view)walk.Done=true;}};

        // No view takes it: no walk, and it is said so.
        f.Main.WalkViewCommand.Execute(null);
        Assert.False(doc.IsWalking);Assert.Equal(Strings.WalkViewUnavailable,f.Main.StatusText);Assert.False(doc.EndWalk(true));
        // A view takes it: the document walks, the status bar and the hints tell the keys.
        view=true;asked.Clear();
        f.Main.WalkViewCommand.Execute(null);
        Assert.True(doc.IsWalking);Assert.Equal(new[]{(true,true)},asked);Assert.Equal(Strings.WalkViewStatus,f.Main.StatusText);
        Assert.Equal(new[]{"W A S D","Q E",Strings.HintMouse,"Shift",Strings.HintWheel,"Enter","Esc"},f.Main.InputHints.Select(h=>h.Keys));
        Assert.Equal(new[]{Strings.HintWalkMove,Strings.HintWalkUpDown,Strings.HintWalkTurn,Strings.HintWalkFaster,Strings.HintWalkSpeed,Strings.HintWalkKeep,Strings.HintCancel},f.Main.InputHints.Select(h=>h.Action));
        // The command again ends it and keeps the view.
        f.Main.WalkViewCommand.Execute(null);
        Assert.False(doc.IsWalking);Assert.Equal((false,true),asked[^1]);Assert.Equal(Strings.WalkViewKept,f.Main.StatusText);
        Assert.NotEqual("W A S D",f.Main.InputHints.First().Keys);
        // Given up (Esc in the view): the view is asked to go back.
        f.Main.WalkViewCommand.Execute(null);Assert.True(doc.EndWalk(false));Assert.Equal((false,false),asked[^1]);Assert.False(doc.IsWalking);

        // A walk ends the zoom window and an armed outline; a tool that draws ends the walk where it is, and none begins while it draws.
        f.Main.ZoomWindowCommand.Execute(null);f.Main.WalkViewCommand.Execute(null);
        Assert.True(doc.IsWalking);Assert.False(doc.IsZoomWindowPending);
        await f.Main.StartToolCommand.ExecuteAsync("Box");
        Assert.True(doc.IsViewportConstructing);Assert.False(doc.IsWalking);Assert.Equal((false,true),asked[^1]);
        int requests=asked.Count;f.Main.WalkViewCommand.Execute(null);
        Assert.False(doc.IsWalking);Assert.Equal(requests,asked.Count);Assert.Equal(Strings.WalkViewUnavailable,f.Main.StatusText);
        doc.CancelCommand.Execute(null);
        f.Main.SelectWithShapeCommand.Execute("Circle");f.Main.WalkViewCommand.Execute(null);
        Assert.True(doc.IsWalking);Assert.Equal(CadSelectionShape.None,doc.SelectionShape);
    }
}
