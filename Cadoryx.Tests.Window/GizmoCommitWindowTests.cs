using System.Windows;
using System.Windows.Threading;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.wpf;
using Cadoryx.wpf.Controls;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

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
    /// <summary>A 40×30×20 box made with the tool, as the user makes one: a primitive, which moves and turns on its own.</summary>
    private static async Task<(CadDocumentViewModel Document,SceneItem Item,OcctViewport Viewport)> ToolBox(MainWindow window,MainWindowViewModel main)
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var document=main.ActiveDocument!;
        document.StartTool("Box");document.CancelViewportConstruction();
        document.PositionX=0;document.PositionY=0;document.PositionZ=0;document.SizeX=40;document.SizeY=30;document.SizeZ=20;
        await document.PreviewCommand.ExecuteAsync(null);await document.ConfirmCommand.ExecuteAsync(null);
        await Until(()=>!document.IsWorking,()=>document.ToolStatus);
        await HiddenDesktop.Settle(300);main.FitViewCommand.Execute(null);await HiddenDesktop.Settle(600);
        var item=Assert.Single(document.Scene.Items);
        return (document,item,Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible).Viewport!);
    }
    private static Vector3d V(ViewerXyz v)=>new(v.X,v.Y,v.Z);
    /// <summary>A screen point on the gizmo part, searched outward from the gizmo center.</summary>
    private static (int X,int Y) GizmoPoint(OcctViewport viewport,TransformGizmoPart part)
    {
        var center=viewport.WorldToScreen(V(viewport.OccurrenceGizmoState!.Position.Origin));
        for(int dy=-120;dy<=120;dy+=2)for(int dx=-120;dx<=120;dx+=2)
            if(viewport.HitTransformGizmo(center.X+dx,center.Y+dy)==part)return (center.X+dx,center.Y+dy);
        throw new Xunit.Sdk.XunitException($"No screen point grabs the gizmo part {part}.");
    }
    /// <summary>Presses the X arrow and drags it the given pixels along the arrow, without releasing; returns where the drag ends.</summary>
    private static (int X,int Y) PressAndDragXArrow(OcctViewport viewport,int pixels)
    {
        var grab=GizmoPoint(viewport,new(ViewerManipulatorMode.Translation,0));
        var origin=V(viewport.OccurrenceGizmoState!.Position.Origin);
        var a=viewport.WorldToScreen(origin);var b=viewport.WorldToScreen(origin+new Vector3d(10,0,0));
        double dx=b.X-a.X,dy=b.Y-a.Y,length=Math.Sqrt(dx*dx+dy*dy);
        viewport.PointerPressed(0,grab.X,grab.Y,0);
        viewport.PointerMoved(grab.X+(int)Math.Round(dx/length*pixels/2),grab.Y+(int)Math.Round(dy/length*pixels/2),1,0);
        var end=(X:grab.X+(int)Math.Round(dx/length*pixels),Y:grab.Y+(int)Math.Round(dy/length*pixels));
        viewport.PointerMoved(end.X,end.Y,1,0);
        return end;
    }
    private static void SamePlacement(double[] expected,double[]? actual,string because)
    {
        Assert.NotNull(actual);
        Assert.True(expected.Zip(actual!).All(p=>Math.Abs(p.First-p.Second)<1e-6),
            $"{because} Expected [{string.Join(", ",expected.Select(v=>v.ToString("G6")))}], shown [{string.Join(", ",actual!.Select(v=>v.ToString("G6")))}].");
    }

    [ViewportFact]
    public Task TurningABodyWithTheGizmoKeepsTheGizmoOnScreenAndTheBodySelected()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        document.Selection.Replace([new(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(300);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        var start=viewport.OccurrenceGizmoState!.Position;var center=viewport.WorldToScreen(V(start.Origin));
        var knob=GizmoPoint(viewport,new TransformGizmoPart(ViewerManipulatorMode.Rotation,2));

        // Every dispatcher step from the release until the move is in the document: the gizmo is there.
        int built=viewport.TransformGizmosBuilt,cleared=viewport.HandleClearRedraws,gaps=0;var state=document.Session.Snapshot.StateId;
        void Check(object? s,DispatcherHookEventArgs e){if(viewport.OccurrenceGizmoState is null)gaps++;}
        var hooks=Dispatcher.CurrentDispatcher.Hooks;hooks.OperationCompleted+=Check;
        try
        {
            viewport.PointerPressed(0,knob.X,knob.Y,0);
            int ax=knob.X-center.X,ay=knob.Y-center.Y;var to=(X:center.X-ay,Y:center.Y+ax);
            viewport.PointerMoved((knob.X+to.X)/2,(knob.Y+to.Y)/2,1,0);viewport.PointerMoved(to.X,to.Y,1,0);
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

    /// <summary>
    /// A drag the document does not take (2026-12-02, "被拒绝的移动仍停在拖动位置"). The drag moves the body's presentation;
    /// a refused or failed move, or one the grid rounds away, leaves the scene as it was, and showing that scene again kept
    /// the presentation, at the dragged pose. The viewport now remembers the pose before the drag and puts the body back,
    /// when the caller asks or when an unchanged scene is shown; a move the document takes is shown at its new place.
    /// </summary>
    [ViewportFact]
    public Task ADragTheDocumentDoesNotTakePutsTheBodyBack()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Gizmo"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);
            var before=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            double[]? finished=null;viewport.OccurrenceGizmoFinished+=(_,r)=>finished=r.WorldMatrix;
            double[] Drag()
            {
                viewport.SetOccurrenceHandles(item.Path,item.BodyId);finished=null;
                var end=PressAndDragXArrow(viewport,40);
                var dragged=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
                Assert.True(Math.Abs(dragged[3]-before[3])>0.5,"The drag did not move the body.");
                viewport.PointerReleased(0,end.X,end.Y,0);
                Assert.NotNull(finished);
                SamePlacement(dragged,viewport.DisplayedPlacement(item.Path,item.BodyId),"The body left the dragged pose before the document answered.");
                return dragged;
            }

            // Refused: the caller puts the body back once the document has answered.
            Drag();
            Assert.True(viewport.RestoreDraggedPoses());
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"The refused move left the body at the dragged pose.");
            Assert.False(viewport.RestoreDraggedPoses());

            // Rounded away: the unchanged scene is shown again.
            Drag();
            viewport.SetScene(scene);
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"Showing the unchanged scene kept the body at the dragged pose.");
            Assert.False(viewport.RestoreDraggedPoses());

            // Taken: the new scene shows the body where the drag left it, and nothing is put back afterwards.
            var dragged=Drag();
            var (delta,_)=OccurrenceGizmoMath.Decompose(finished!);
            var occurrence=Assert.Single(session.Snapshot.EnumerateOccurrences());
            await session.ExecuteAsync(DocumentEdits.MoveOccurrence(occurrence.Path,delta*occurrence.WorldTransform));
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));
            SamePlacement(dragged,viewport.DisplayedPlacement(item.Path,item.BodyId),"The taken move is not shown where the drag left the body.");
            Assert.False(viewport.RestoreDraggedPoses());
            SamePlacement(dragged,viewport.DisplayedPlacement(item.Path,item.BodyId),"Settling after a taken move put the body back.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// In the main window: grid snap turned on while the part is selected, then a small drag (2026-12-02). Turning on the
    /// snap was a new document state without a new scene, so the gizmo refused the drag ("document changed during
    /// manipulation") and the body stayed where the drag left it. Now the drag is taken, the grid rounds it away, nothing
    /// changes in the document, no error is shown, and the body and the gizmo are back where they were.
    /// </summary>
    [ViewportFact]
    public Task ASmallDragTheGridRoundsAwayLeavesThePartWhereItWas()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        document.Selection.SelectOccurrence(item.Path);await HiddenDesktop.Settle(300);
        Assert.Empty(document.Selection.Items);Assert.NotNull(viewport.OccurrenceGizmoState);
        await document.SetGridAsync(spacingMm:100,snap:true);await HiddenDesktop.Settle(300);
        Assert.True(document.SnapToGrid);
        var before=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
        var gizmoBefore=V(viewport.OccurrenceGizmoState!.Position.Origin);
        var state=document.Session.Snapshot.StateId;var status=document.ToolStatus;

        var end=PressAndDragXArrow(viewport,30);
        var dragged=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
        Assert.True(Math.Abs(dragged[3]-before[3]) is >0.5 and <40,$"The drag moved the part {dragged[3]-before[3]:G4} mm; it must move it a little.");
        viewport.PointerReleased(0,end.X,end.Y,0);
        await HiddenDesktop.Settle(400);

        Assert.Equal(state,document.Session.Snapshot.StateId);
        Assert.Equal(status,document.ToolStatus);
        SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"The part stayed where the drag left it.");
        Assert.True((V(viewport.OccurrenceGizmoState!.Position.Origin)-gizmoBefore).Length<1e-6,"The gizmo did not come back with the part.");
    });
}
