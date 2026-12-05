using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (Blender's walk navigation, from the candidates left): Shift+F walks through the model in the real viewport.
/// The keys that are held are given by the test (it has no keyboard), and the walk is stepped by hand for exact amounts.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task ShiftFWalksThroughTheModelAndTheViewIsKeptOrPutBack()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(40);}
        main.SetViewCommand.Execute("Front");await Still();document.FitView();await Still();
        var (w,h)=Size(host);
        Assert.True(OcctViewportHost.IsWalkKey(0x46,1));Assert.False(OcctViewportHost.IsWalkKey(0x46,0)||OcctViewportHost.IsWalkKey(0x46,3)||OcctViewportHost.IsWalkKey(0x47,1));
        var keys=new HashSet<int>();var keyboard=ViewportPane.IsKeyDown;ViewportPane.IsKeyDown=keys.Contains;
        try
        {
            var start=viewport.CaptureCamera();Assert.False(start.Perspective);Assert.False(document.IsPerspective);
            var ribbon=Tree(window).OfType<MainRibbonView>().Single();
            var toggle=Logical(ribbon).OfType<CheckBox>().Single(c=>System.Windows.Automation.AutomationProperties.GetAutomationId(c)=="WalkViewToggle");

            // Shift+F in the view: the walk begins, in perspective, from where the view was.
            pane.Shortcut(new(0x46,1));await HiddenDesktop.Settle(80);
            Assert.True(document.IsWalking);Assert.True(pane.IsWalking);Assert.True(viewport.IsWalking);Assert.True(toggle.IsChecked);
            Assert.Equal(Strings.WalkViewStatus,main.StatusText);Assert.Equal("W A S D",main.InputHints.First().Keys);
            var camera=viewport.CaptureCamera();Assert.True(camera.Perspective);
            Assert.True((camera.Eye-start.Eye).Length<1e-6&&(camera.Target-start.Target).Length<1e-6,$"{start.Eye} -> {camera.Eye}");
            // The front view looks along +Y.
            var sight=(camera.Target-camera.Eye).Normalized();Assert.True(sight.Y>0.999,$"sight {sight}");
            double distance=(camera.Target-camera.Eye).Length,speed=distance*0.4;

            // No key held: nothing moves. W for half a second: half a second's way along the line of sight.
            pane.WalkStep(0.5);Assert.True((viewport.CaptureCamera().Eye-camera.Eye).Length<1e-9);
            keys.Add(0x57);pane.WalkStep(0.5);keys.Clear();
            var walked=viewport.CaptureCamera();
            Assert.Equal(speed*0.5,(walked.Eye-camera.Eye).Dot(sight),6);Assert.True((walked.Eye-camera.Eye-sight*(speed*0.5)).Length<1e-6);
            Assert.Equal(distance,(walked.Target-walked.Eye).Length,6);
            // With Shift three times as far; S goes back; D to the right (+X seen from the front), A to the left; E up, Q down.
            keys.UnionWith([0x53,0x10]);pane.WalkStep(0.1);keys.Clear();
            Assert.Equal(speed*0.5-speed*0.3,(viewport.CaptureCamera().Eye-camera.Eye).Dot(sight),6);
            var before=viewport.CaptureCamera();
            keys.Add(0x44);pane.WalkStep(0.25);keys.Clear();Assert.Equal(speed*0.25,viewport.CaptureCamera().Eye.X-before.Eye.X,6);
            keys.Add(0x41);pane.WalkStep(0.25);keys.Clear();Assert.Equal(before.Eye.X,viewport.CaptureCamera().Eye.X,6);
            keys.Add(0x45);pane.WalkStep(0.25);keys.Clear();Assert.Equal(speed*0.25,viewport.CaptureCamera().Eye.Z-before.Eye.Z,6);
            keys.Add(0x51);pane.WalkStep(0.25);keys.Clear();Assert.Equal(before.Eye.Z,viewport.CaptureCamera().Eye.Z,6);
            // Opposite keys held together cancel.
            keys.UnionWith([0x57,0x53]);pane.WalkStep(0.5);keys.Clear();Assert.True((viewport.CaptureCamera().Eye-before.Eye).Length<1e-6);

            // The wheel sets the speed: a notch up is a quarter faster, and it does not zoom.
            viewport.MouseWheel(120,w/2,h/2,0);Assert.Equal(1.25,viewport.WalkSpeedFactor,9);
            keys.Add(0x57);pane.WalkStep(0.2);keys.Clear();
            Assert.Equal(speed*1.25*0.2,(viewport.CaptureCamera().Eye-before.Eye).Dot(sight),6);
            viewport.MouseWheel(-120,w/2,h/2,0);viewport.MouseWheel(-120,w/2,h/2,0);Assert.Equal(0.8,viewport.WalkSpeedFactor,9);
            for(int notch=0;notch<60;notch++)viewport.MouseWheel(-120,w/2,h/2,0);Assert.Equal(OcctViewport.MinWalkSpeedFactor,viewport.WalkSpeedFactor,9);

            // The mouse turns the line of sight about the eye, counted from where it is first seen in the walk: to the right it looks
            // to the right (+X), upwards it looks up.
            before=viewport.CaptureCamera();
            viewport.PointerMoved(w/2,h/2,0,0);viewport.PointerMoved(w/2+100,h/2,0,0);
            var turned=viewport.CaptureCamera();var looking=(turned.Target-turned.Eye).Normalized();
            Assert.True((turned.Eye-before.Eye).Length<1e-9);
            Assert.Equal(100*OcctViewport.WalkLookDegreesPerPixel,Math.Atan2(looking.X,looking.Y)*180/Math.PI,4);Assert.True(Math.Abs(looking.Z)<1e-6);
            viewport.PointerMoved(w/2+100,h/2-50,0,0);
            looking=(viewport.CaptureCamera().Target-turned.Eye).Normalized();
            Assert.Equal(50*OcctViewport.WalkLookDegreesPerPixel,Math.Asin(looking.Z)*180/Math.PI,4);
            // The arrow keys turn too, by their degrees a second.
            before=viewport.CaptureCamera();var was=(before.Target-before.Eye).Normalized();
            keys.Add(0x25);pane.WalkStep(0.5);keys.Clear();
            var now=(viewport.CaptureCamera().Target-before.Eye).Normalized();
            Assert.Equal(-ViewportPane.WalkTurnDegreesPerSecond*0.5,(Math.Atan2(now.X,now.Y)-Math.Atan2(was.X,was.Y))*180/Math.PI,4);
            // At the view's edge the mouse is put back into the middle so that turning can go on. A move that was on its way from
            // the old place is then not a turn back; the turning counts from the middle again.
            before=viewport.CaptureCamera();was=(before.Target-before.Eye).Normalized();
            viewport.RebaseWalk(w/2,h/2);
            viewport.PointerMoved(w-5,h/2-3,0,0);
            Assert.True((viewport.CaptureCamera().Target-before.Target).Length<1e-9,"A move from before the mouse was put back turned the view.");
            viewport.PointerMoved(w/2+2,h/2,0,0);
            Assert.True((viewport.CaptureCamera().Target-before.Target).Length<1e-9);
            viewport.PointerMoved(w/2+52,h/2,0,0);
            now=(viewport.CaptureCamera().Target-before.Eye).Normalized();
            Assert.Equal(50*OcctViewport.WalkLookDegreesPerPixel,(Math.Atan2(now.X,now.Y)-Math.Atan2(was.X,was.Y))*180/Math.PI,4);

            // The keys that are commands elsewhere do nothing during the walk: nothing is copied, hidden or fitted.
            int bodies=document.Session.Snapshot.Bodies.Count;before=viewport.CaptureCamera();
            foreach(var key in new ViewportShortcut[]{new(0x44,1),new(0x48,0),new(0x46,0),new(0x43,0),new(0x47,0),new(0x2E,0)})pane.Shortcut(key);
            await HiddenDesktop.Settle(80);
            Assert.Equal(bodies,document.Session.Snapshot.Bodies.Count);Assert.True(document.IsWalking);Assert.False(document.IsKeyedTransform);
            Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.True((viewport.CaptureCamera().Eye-before.Eye).Length<1e-9);

            // Esc gives it up: the view is as it was before the walk, parallel again, and the ribbon's switch is up.
            pane.Shortcut(new(27,0));await HiddenDesktop.Settle(80);
            Assert.False(document.IsWalking);Assert.False(pane.IsWalking);Assert.False(viewport.IsWalking);Assert.False(toggle.IsChecked);
            Assert.Equal(Strings.WalkViewCanceled,main.StatusText);
            var back=viewport.CaptureCamera();
            Assert.False(back.Perspective);Assert.False(document.IsPerspective);
            Assert.True((back.Eye-start.Eye).Length<1e-6&&(back.Target-start.Target).Length<1e-6&&Math.Abs(back.Scale-start.Scale)<1e-9,$"{start.Eye} -> {back.Eye}");
            // The wheel zooms again, and the keys are commands again.
            viewport.MouseWheel(120,w/2,h/2,0);Assert.NotEqual(start.Scale,viewport.CaptureCamera().Scale);
            document.FitView();await Still();

            // Begun from the ribbon, walked, and kept with Enter: the view stays where the walk ended, in perspective, and the document knows.
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(80);Assert.True(pane.IsWalking);
            keys.Add(0x57);pane.WalkStep(0.3);keys.Clear();
            var reached=viewport.CaptureCamera();
            pane.Shortcut(new(0x0D,0));await HiddenDesktop.Settle(80);
            Assert.False(document.IsWalking);Assert.Equal(Strings.WalkViewKept,main.StatusText);
            var kept=viewport.CaptureCamera();
            Assert.True(kept.Perspective);Assert.True(document.IsPerspective);Assert.True((kept.Eye-reached.Eye).Length<1e-6);

            // A click keeps it too, and selects nothing; the right button gives it up.
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(80);
            var centre=viewport.WorldToScreen(new(Block.X/2,Block.Y/2,Block.Z/2));
            viewport.PointerPressed(0,centre.X,centre.Y,0);viewport.PointerReleased(0,centre.X,centre.Y,0);await HiddenDesktop.Settle(80);
            Assert.False(document.IsWalking);Assert.Equal(Strings.WalkViewKept,main.StatusText);Assert.Empty(document.Selection.Items);
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(80);
            var from=viewport.CaptureCamera();keys.Add(0x45);pane.WalkStep(0.4);keys.Clear();
            viewport.PointerPressed(2,centre.X,centre.Y,0);viewport.PointerReleased(2,centre.X,centre.Y,0);await HiddenDesktop.Settle(80);
            Assert.False(document.IsWalking);Assert.Equal(Strings.WalkViewCanceled,main.StatusText);
            Assert.True((viewport.CaptureCamera().Eye-from.Eye).Length<1e-6);

            // Its timer walks by itself while a key is held, and stops with the walk.
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(50);
            from=viewport.CaptureCamera();keys.Add(0x57);await HiddenDesktop.Settle(300);keys.Clear();
            Assert.True((viewport.CaptureCamera().Eye-from.Eye).Length>1e-3,"The walk did not move by itself.");
            // The view losing the keyboard ends the walk where it is; a tool that draws ends it too.
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(50);Assert.False(document.IsWalking);
            var rest=viewport.CaptureCamera();keys.Add(0x57);await HiddenDesktop.Settle(150);keys.Clear();
            Assert.True((viewport.CaptureCamera().Eye-rest.Eye).Length<1e-9,"The camera still moved after the walk.");
            main.WalkViewCommand.Execute(null);await HiddenDesktop.Settle(50);Assert.True(document.IsWalking);
            await main.StartToolCommand.ExecuteAsync("Box");await HiddenDesktop.Settle(150);
            Assert.False(document.IsWalking);Assert.False(pane.IsWalking);Assert.False(viewport.IsWalking);Assert.True(document.IsViewportConstructing);
            document.CancelCommand.Execute(null);await HiddenDesktop.Settle(100);
        }
        finally{ViewportPane.IsKeyDown=keyboard;}
    });
}
