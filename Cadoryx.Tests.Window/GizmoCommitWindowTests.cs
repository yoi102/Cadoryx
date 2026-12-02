using System.Windows.Threading;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The gizmo after a drag (2026-12-02: "Gizmo 的旋转的刷新逻辑也有问题吧、会闪一下的"). The commit refreshed the handles
/// several times (the new scene, the new selection), and each refresh took the gizmo away, drew a frame without it and
/// made a new one, so it blinked after every turn. Now the gizmo stays where the drag left it until the document has the
/// move, a refresh for the same part keeps the gizmo and only places and turns it, and no frame is drawn without it. The
/// turned body also stays selected: its new geometry made the selection keep only its part, and the gizmo jumped to the
/// part's axes.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TurningABodyWithTheGizmoKeepsTheGizmoOnScreenAndTheBodySelected()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var document=main.ActiveDocument!;
        // A box made with the tool, as the user makes one: a primitive, which turns on its own (its recipe takes the turn).
        document.StartTool("Box");document.CancelViewportConstruction();
        document.PositionX=0;document.PositionY=0;document.PositionZ=0;document.SizeX=40;document.SizeY=30;document.SizeZ=20;
        await document.PreviewCommand.ExecuteAsync(null);await document.ConfirmCommand.ExecuteAsync(null);
        await Until(()=>!document.IsWorking,()=>document.ToolStatus);
        await HiddenDesktop.Settle(300);main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(600);
        var item=Assert.Single(document.Scene.Items);
        document.Selection.Replace([new(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(300);
        var viewport=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible).Viewport!;
        Assert.NotNull(viewport.OccurrenceGizmoState);
        static Vector3d V(ViewerXyz v)=>new(v.X,v.Y,v.Z);
        var start=viewport.OccurrenceGizmoState!.Position;var center=viewport.WorldToScreen(V(start.Origin));
        var ring=new TransformGizmoPart(ViewerManipulatorMode.Rotation,2);
        (int X,int Y)? knob=null;
        for(int dy=-120;dy<=120&&knob is null;dy+=2)for(int dx=-120;dx<=120;dx+=2)
            if(viewport.HitTransformGizmo(center.X+dx,center.Y+dy)==ring){knob=(center.X+dx,center.Y+dy);break;}
        Assert.NotNull(knob);

        // Every dispatcher step from the release until the move is in the document: the gizmo is there.
        int built=viewport.TransformGizmosBuilt,cleared=viewport.HandleClearRedraws,gaps=0;var state=document.Session.Snapshot.StateId;
        void Check(object? s,DispatcherHookEventArgs e){if(viewport.OccurrenceGizmoState is null)gaps++;}
        var hooks=Dispatcher.CurrentDispatcher.Hooks;hooks.OperationCompleted+=Check;
        try
        {
            viewport.PointerPressed(0,knob.Value.X,knob.Value.Y,0);
            int ax=knob.Value.X-center.X,ay=knob.Value.Y-center.Y;var to=(X:center.X-ay,Y:center.Y+ax);
            viewport.PointerMoved((knob.Value.X+to.X)/2,(knob.Value.Y+to.Y)/2,1,0);viewport.PointerMoved(to.X,to.Y,1,0);
            var turning=viewport.OccurrenceGizmoState!.Position;
            viewport.PointerReleased(0,to.X,to.Y,0);
            await Until(()=>document.Session.Snapshot.StateId!=state,()=>"the turn was not committed");
            await HiddenDesktop.Settle(400);
            Assert.Equal(0,gaps);
            Assert.Equal(built,viewport.TransformGizmosBuilt);
            // The turned body is still the selection (its new geometry made the selection keep only its part).
            Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);
            Assert.Equal(cleared,viewport.HandleClearRedraws);
            var after=viewport.OccurrenceGizmoState!.Position;
            Assert.True((V(after.XDirection)-V(turning.XDirection)).Length<1e-6,"The gizmo is not on the turned part's axes after the commit.");
            Assert.True((V(after.XDirection)-new Vector3d(1,0,0)).Length>0.5,"The part did not turn.");
        }
        finally{hooks.OperationCompleted-=Check;}
    });
}
