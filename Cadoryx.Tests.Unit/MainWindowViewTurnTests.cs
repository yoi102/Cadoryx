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

    /// <summary>Facing a plane (FreeCAD's "Align to selection"): where the camera goes, and what the command and a click do.</summary>
    [Fact]
    public void TheCameraLooksStraightAtAPlaneFromTheSideItIsOn()
    {
        // From the front and above: facing the top (normal +Z) through (5,6,20) puts the eye above that point, as far as it was.
        var camera=Looking(new(0,-200,150),new(0,0.6,0.8));double distance=camera.Eye.Length;
        var top=CadCameraMoves.FaceOn(camera,new(5,6,20),new(0,0,1));
        Assert.Equal(new Vector3d(5,6,20),top.Target);Assert.True((top.Eye-new Vector3d(5,6,20+distance)).Length<1e-9,$"The eye is at {top.Eye}.");
        Assert.Equal(camera.Scale,top.Scale);
        // The picture stands upright by the world's axes: what was up (towards +Y and +Z) is +Y on the plane.
        Assert.True((top.Up-new Vector3d(0,1,0)).Length<1e-9,$"Up is {top.Up}.");
        // The normal's own sign does not matter: the eye stays on the side it is on.
        Assert.Equal(top,CadCameraMoves.FaceOn(camera,new(5,6,20),new(0,0,-3)));
        var below=CadCameraMoves.FaceOn(Looking(new(0,-200,-150),new(0,0,1)),new(0,0,0),new(0,0,1));
        Assert.True(below.Eye.Z<0);
        // Facing the front (normal -Y) from there keeps Z up.
        var front=CadCameraMoves.FaceOn(camera,new(0,0,10),new(0,-1,0));
        Assert.True((front.Eye-new Vector3d(0,-distance,10)).Length<1e-9&&(front.Up-new Vector3d(0,0,1)).Length<1e-9,$"Eye {front.Eye}, up {front.Up}.");
        // From an axonometric view the picture's upright is tilted on every face of a box; each face is still seen square, with Z up on
        // the sides. (Before this was so, the front of a box came out turned by 27 degrees.)
        var corner=Looking(new(200,-200,200),new Vector3d(-1,1,2).Normalized());
        Assert.True((CadCameraMoves.FaceOn(corner,new(0,0,0),new(0,-1,0)).Up-new Vector3d(0,0,1)).Length<1e-12);
        Assert.True((CadCameraMoves.FaceOn(corner,new(0,0,0),new(1,0,0)).Up-new Vector3d(0,0,1)).Length<1e-12);
        // On the top +Y and -X are equally near the present upright: Y is up, as in the top view.
        Assert.True((CadCameraMoves.FaceOn(corner,new(0,0,0),new(0,0,1)).Up-new Vector3d(0,1,0)).Length<1e-12);
        // On a slanted plane the world's Z, laid on the plane, is up.
        Assert.True((CadCameraMoves.FaceOn(corner,new(0,0,0),new(1,0,1)).Up-new Vector3d(-1,0,1).Normalized()).Length<1e-12);
        // Seen along the old upright, the world's Z is up; when that is the normal too, the world's Y.
        var edgeOn=CadCameraMoves.FaceOn(Looking(new(0,-200,0),new(1,0,0)),new(0,0,0),new(1,0,0.001));
        Assert.True(Math.Abs(edgeOn.Up.Z)>0.99,$"Up is {edgeOn.Up}.");
        var straightDown=CadCameraMoves.FaceOn(Looking(new(0,-200,1),new(0,0,1)),new(0,0,0),new(0,0,1));
        Assert.True(Math.Abs(straightDown.Up.Dot(new Vector3d(0,0,1)))<1e-9&&Math.Abs(straightDown.Up.Length-1)<1e-12);
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.FaceOn(camera,new(0,0,0),new(0,0,0)));
        Assert.Throws<ArgumentOutOfRangeException>(()=>CadCameraMoves.FaceOn(camera,new(double.NaN,0,0),new(0,0,1)));
    }

    [Fact]
    public async Task FacingAPlaneWaitsForAClickOnAFlatFaceAndTurnsTheView()
    {
        await using var f=new Fixture();Assert.False(f.Main.AlignViewCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;var review=doc.Review;
        var requests=new List<CadViewRequest>();doc.ViewRequested+=(_,request)=>requests.Add(request);
        // The command starts the picking and says what to click; the status bar's hints say what the click does.
        f.Main.AlignViewCommand.Execute(null);
        Assert.True(review.IsViewportMeasurement);Assert.Equal(ViewportMeasurementMode.AlignView,review.ViewportMeasurementMode);
        Assert.Equal(Strings.AlignViewHint,f.Main.StatusText);Assert.Equal(Strings.AlignViewHint,review.MeasurementStatus);
        Assert.Equal(new InputHint(Strings.HintLeftButton,Strings.HintPickPoint),f.Main.InputHints[0]);
        // A face that is not flat is not taken: the picking goes on and says why.
        review.AcceptViewportPoint(new(new(1,2,3)));
        Assert.True(review.IsViewportMeasurement);Assert.Equal(Strings.AlignViewPlanarOnly,review.MeasurementStatus);Assert.Empty(requests);
        review.RejectViewportMeasurementPick("AlignViewPlanarOnly");Assert.Equal(Strings.AlignViewPlanarOnly,review.MeasurementStatus);
        // A flat one turns the view to it and ends the picking; nothing is measured and no pick is kept.
        review.AcceptViewportPoint(new(new(1,2,3),new(0,0,1)));
        Assert.Equal(new CadViewRequest.Align(new(1,2,3),new(0,0,1)),Assert.Single(requests));
        Assert.False(review.IsViewportMeasurement);Assert.Empty(review.MeasurementPicks);Assert.Null(review.PointMeasurementResult);
        // Ending it without a click turns nothing.
        requests.Clear();f.Main.AlignViewCommand.Execute(null);review.EndViewportReviewCommand.Execute(null);
        Assert.False(review.IsViewportMeasurement);Assert.Empty(requests);
        review.AcceptViewportPoint(new(new(1,2,3),new(0,0,1)));Assert.Empty(requests);
    }

    /// <summary>Shift+D (Blender's "Duplicate"): without a selection it says what it needs; with bodies, the window test of the same day.</summary>
    [Fact]
    public async Task DuplicatingNeedsADocumentAndASelection()
    {
        await using var f=new Fixture();Assert.False(f.Main.DuplicateBodiesCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        var requests=new List<CadViewRequest>();doc.ViewRequested+=(_,request)=>requests.Add(request);
        Assert.True(f.Main.DuplicateBodiesCommand.CanExecute(null));
        var state=doc.Session.Snapshot.StateId;
        await f.Main.DuplicateBodiesCommand.ExecuteAsync(null);
        Assert.Equal(Strings.StaticStudyNoBody,f.Main.StatusText);Assert.Equal(state,doc.Session.Snapshot.StateId);Assert.Empty(requests);
        // The request a view answers by starting the move of what its gizmo stands on.
        doc.RequestKeyedMove();Assert.Equal(new CadViewRequest.StartKeyed(KeyedTransformKind.Move),Assert.Single(requests));
    }

    /// <summary>FreeCAD's dimetric and trimetric views: where their rotations put the camera.</summary>
    [Fact]
    public void TheDimetricAndTrimetricViewsLookFromTheFrontRightAbove()
    {
        Assert.Null(CadStandardViews.Rotation(CadProjection.Axonometric));Assert.Null(CadStandardViews.Rotation(CadProjection.Top));
        var camera=Looking(new(0,-300,0),new(0,0,1));
        foreach(var projection in new[]{CadProjection.Dimetric,CadProjection.Trimetric})
        {
            var rotation=CadStandardViews.Rotation(projection)!.Value;rotation.Validate();
            var view=CadStandardViews.Look(camera,rotation);var back=view.Eye-view.Target;
            // The target, the distance and the scale stay; the eye is in front of the model, to its right and above it, and Z is up in the picture.
            Assert.Equal(camera.Target,view.Target);Assert.Equal(300,back.Length,9);Assert.Equal(camera.Scale,view.Scale);
            Assert.True(back.X>0&&back.Y<0&&back.Z>0,$"{projection} looks from {back}.");
            Assert.Equal(1,view.Up.Length,12);Assert.True(Math.Abs(view.Up.Dot(back))<1e-9&&view.Up.Z>0.5,$"{projection} has up {view.Up}.");
        }
        // The dimetric view looks along (-1/3, 0.8819, -1/3): X and Z are foreshortened alike, as the name says.
        var dimetric=CadStandardViews.Look(camera,CadStandardViews.Rotation(CadProjection.Dimetric)!.Value);
        var sight=(dimetric.Target-dimetric.Eye).Normalized();
        Assert.True((sight-new Vector3d(-0.333333,0.881917,-0.333333)).Length<2e-5,$"The dimetric view looks along {sight}.");
        // The trimetric one foreshortens all three differently, and neither is the axonometric view.
        var trimetric=(CadStandardViews.Look(camera,CadStandardViews.Rotation(CadProjection.Trimetric)!.Value).Eye).Normalized();
        Assert.True(Math.Abs(Math.Abs(trimetric.X)-Math.Abs(trimetric.Z))>0.05&&Math.Abs(Math.Abs(trimetric.X)-Math.Abs(trimetric.Y))>0.05);
        Assert.True((sight*-1-new Vector3d(1,-1,1).Normalized()).Length>0.2);
    }

    [Fact]
    public async Task TheTurntableTheBoundingBoxAndTheSelectionHistoryAreAskedForFromTheMainWindow()
    {
        await using var f=new Fixture();
        Assert.False(f.Main.ToggleTurntableCommand.CanExecute(null));Assert.False(f.Main.SelectionBackCommand.CanExecute(null));
        await New(f.Main);var doc=f.Main.ActiveDocument!;
        var requests=new List<CadViewRequest>();doc.ViewRequested+=(_,request)=>requests.Add(request);
        var views=new List<CadProjection>();doc.ProjectionRequested+=(_,projection)=>views.Add(projection);
        // The two views go to the views as every standard view does.
        f.Main.SetViewCommand.Execute("Dimetric");f.Main.SetViewCommand.Execute("Trimetric");
        Assert.Equal(new[]{CadProjection.Dimetric,CadProjection.Trimetric},views);
        // The turntable: on and off, told to the views and in the status bar; a view that stopped by itself says so through the document.
        f.Main.ToggleTurntableCommand.Execute(null);
        Assert.True(doc.IsTurntable);Assert.Equal(Strings.TurntableOnStatus,f.Main.StatusText);
        f.Main.ToggleTurntableCommand.Execute(null);
        Assert.False(doc.IsTurntable);Assert.Equal(Strings.TurntableOffStatus,f.Main.StatusText);
        Assert.Equal(new CadViewRequest[]{new CadViewRequest.Turntable(true),new CadViewRequest.Turntable(false)},requests);
        doc.SetTurntable(false);Assert.Equal(2,requests.Count);
        // Nothing was selected yet: there is no earlier and no later selection, and the status bar says so.
        f.Main.SelectionBackCommand.Execute(null);Assert.Equal(Strings.SelectionBackNone,f.Main.StatusText);
        f.Main.SelectionForwardCommand.Execute(null);Assert.Equal(Strings.SelectionForwardNone,f.Main.StatusText);
        // The bounding box of the selection is a setting of the application, saved at once and told to the views.
        var changed=new List<string>();f.Main.PropertyChanged+=(_,e)=>changed.Add(e.PropertyName!);int saves=f.SettingsSaves;
        Assert.False(f.Main.ShowSelectionBounds);
        f.Main.ToggleSelectionBoundsCommand.Execute(null);
        Assert.True(f.Main.ShowSelectionBounds);Assert.True(f.Main.ApplicationSettings.Viewport.ShowSelectionBounds);Assert.Equal(saves+1,f.SettingsSaves);
        Assert.Contains(nameof(f.Main.ShowSelectionBounds),changed);Assert.Contains(nameof(f.Main.ApplicationSettings),changed);
        Assert.Equal(Strings.SelectionBoundsOnStatus,f.Main.StatusText);
        f.Main.ToggleSelectionBoundsCommand.Execute(null);Assert.False(f.Main.ShowSelectionBounds);Assert.Equal(Strings.SelectionBoundsOffStatus,f.Main.StatusText);
    }
}
