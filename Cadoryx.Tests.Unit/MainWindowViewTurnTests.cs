using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, the second look at FreeCAD and Blender (their keys and commands were read from the installed programs): the picture
/// turned by a quarter (FreeCAD's Shift+Left and Shift+Right), the opposite side and the view moved by steps (Blender's keypad 9 and
/// Ctrl+keypad 4, 6, 8, 2), one remembered view (FreeCAD's Shift+End and End) and the selection inverted (Blender's Ctrl+I).
/// </summary>
public sealed partial class MainWindowAttachmentFailureTests
{
    private static CadCamera Looking(Vector3d eye,Vector3d up,bool perspective=false)=>
        new(eye,new(0,0,0),up,1.5,100,45,1,1000,perspective,true);

    [Fact]
    public void TheCameraRollsAboutItsLineOfSightAndMovesByPartsOfWhatItShows()
    {
        // From the front (the eye at -Y, Z up, X to the right): turning the picture a quarter counter-clockwise puts what was up at the left.
        var front=Looking(new(0,-200,0),new(0,0,1));
        var left=CadCameraMoves.Roll(front,90);
        Assert.Equal(front.Eye,left.Eye);Assert.Equal(front.Target,left.Target);Assert.Equal(front.Scale,left.Scale);
        // The camera's up is then the world's X: the world's Z, which was up, points to the picture's left.
        Assert.True((left.Up-new Vector3d(1,0,0)).Length<1e-12,$"Up is {left.Up}.");
        Assert.True((CadCameraMoves.Roll(front,-90).Up-new Vector3d(-1,0,0)).Length<1e-12);
        // Four quarters, or a turn and its opposite, are no turn.
        var round=front;for(int i=0;i<4;i++)round=CadCameraMoves.Roll(round,90);
        Assert.True((round.Up-front.Up).Length<1e-12);
        Assert.True((CadCameraMoves.Roll(CadCameraMoves.Roll(front,37),-37).Up-front.Up).Length<1e-12);
        Assert.Same(front,CadCameraMoves.Roll(front,0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.Roll(front,double.NaN));

        // A step to the right moves the eye and the target along the picture's right by that part of the height shown.
        var right=CadCameraMoves.Pan(front,0.25,0);
        Assert.True((right.Eye-front.Eye-new Vector3d(25,0,0)).Length<1e-12&&(right.Target-new Vector3d(25,0,0)).Length<1e-12,$"Moved to {right.Target}.");
        Assert.Equal(front.Up,right.Up);Assert.Equal(front.Scale,right.Scale);
        var up=CadCameraMoves.Pan(front,0,-0.5);Assert.True((up.Target-new Vector3d(0,0,-50)).Length<1e-12);
        // In a perspective view the height shown is the one at the target: 2·200·tan(22.5°).
        var seen=CadCameraMoves.Pan(Looking(new(0,-200,0),new(0,0,1),true),0.5,0);
        Assert.Equal(200*Math.Tan(Math.PI/8),seen.Target.X,9);
        Assert.Same(front,CadCameraMoves.Pan(front,0,0));
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.Pan(front,double.PositiveInfinity,0));
        // A rolled view moves along its own right.
        Assert.True((CadCameraMoves.Pan(left,0.1,0).Target-new Vector3d(0,0,-10)).Length<1e-9);
    }

    [Fact]
    public async Task TheViewIsTurnedByAQuarterSeenFromTheOppositeSideRememberedAndTheSelectionInverted()
    {
        await using var f=new Fixture();
        foreach(var command in new System.Windows.Input.ICommand[]{f.Main.OppositeViewCommand,f.Main.StoreViewCommand,f.Main.RecallViewCommand,f.Main.InvertSelectionCommand})
            Assert.False(command.CanExecute(null));
        Assert.False(f.Main.RollViewCommand.CanExecute("Left"));

        await New(f.Main);var doc=f.Main.ActiveDocument!;
        var requests=new List<CadViewRequest>();CadCamera? shown=null;
        doc.ViewRequested+=(_,request)=>{requests.Add(request);if(request is CadViewRequest.Capture capture&&shown is not null)capture.Camera=shown;};
        Assert.True(f.Main.RollViewCommand.CanExecute("Left"));
        f.Main.RollViewCommand.Execute("Left");f.Main.RollViewCommand.Execute("Right");f.Main.OppositeViewCommand.Execute(null);
        Assert.Equal(new CadViewRequest[]{new CadViewRequest.Roll(90),new CadViewRequest.Roll(-90),new CadViewRequest.Orbit(180,0)},requests);
        doc.PanView(0.125,0);Assert.Equal(new CadViewRequest.Pan(0.125,0),requests[^1]);

        // Nothing is remembered yet; without a view that can tell its camera nothing can be.
        requests.Clear();Assert.False(doc.HasWorkingView);
        f.Main.RecallViewCommand.Execute(null);Assert.Equal(Strings.WorkingViewNone,f.Main.StatusText);Assert.Empty(requests);
        f.Main.StoreViewCommand.Execute(null);Assert.Equal(Strings.WorkingViewNoView,f.Main.StatusText);Assert.False(doc.HasWorkingView);
        // The view tells its camera: it is remembered, and recalled to the views as it was told.
        shown=Looking(new(120,-80,60),new(0,0,1));requests.Clear();
        f.Main.StoreViewCommand.Execute(null);Assert.Equal(Strings.WorkingViewStored,f.Main.StatusText);Assert.True(doc.HasWorkingView);
        var remembered=shown;shown=Looking(new(0,0,300),new(0,1,0));
        f.Main.RecallViewCommand.Execute(null);Assert.Equal(Strings.WorkingViewRecalled,f.Main.StatusText);
        Assert.Equal(new CadViewRequest.Restore(remembered),requests[^1]);
        // Another document has its own.
        await New(f.Main);Assert.False(f.Main.ActiveDocument!.HasWorkingView);
        f.Main.ActiveDocument=doc;

        // Inverting the selection of a document without bodies selects nothing (with bodies: the window test of the same day).
        Assert.True(f.Main.InvertSelectionCommand.CanExecute(null));f.Main.InvertSelectionCommand.Execute(null);Assert.Empty(doc.Selection.Items);
    }
}
