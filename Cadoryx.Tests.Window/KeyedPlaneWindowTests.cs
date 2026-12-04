using System.Windows;
using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, the rest of the second look at Blender (its transform keys, read from its key map): a keyed move stays in the plane
/// across an axis with Shift+X, Y or Z, follows the mouse freely with C, G and R change over while one is in progress, and Shift+D
/// copies the selection and moves the copy.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewportMovesItsGizmoTargetInAPlane()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Plane"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;var (w,h)=Size(host);
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);var before=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            var places=new List<Vector3d>();(double[] Matrix,bool Commit)? finished=null;
            viewport.KeyedPlaneFollowed+=(_,e)=>places.Add(e.Delta);viewport.OccurrenceGizmoFinished+=(_,r)=>finished=(r.WorldMatrix,r.Commit);
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);
            var origin=V(viewport.OccurrenceGizmoState!.Position.Origin);
            viewport.PointerMoved(w/2,h/2,0,0);
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            Assert.False(viewport.IsKeyedPlane);Assert.NotNull(viewport.KeyedTransformAxes);

            // The plane across Z: what of the move leaves it is dropped; the body and the gizmo go there.
            viewport.SetKeyedPlane(2,new(10,5,3));
            Assert.True(viewport.IsKeyedPlane);Assert.Equal(2,viewport.KeyedTransformAxis);Assert.Equal(new Vector3d(10,5,0),viewport.KeyedPlaneDelta);
            var moved=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            Assert.Equal(before[3]+10,moved[3],6);Assert.Equal(before[7]+5,moved[7],6);Assert.Equal(before[11],moved[11],6);
            Assert.True((V(viewport.OccurrenceGizmoState!.Position.Origin)-(origin+new Vector3d(10,5,0))).Length<1e-6);
            // The mouse: the place goes on from the one shown, stays in the plane, and is under the mouse.
            var a=viewport.WorldToScreen(origin+new Vector3d(10,5,0));
            viewport.PointerMoved(w/2+40,h/2-25,0,0);
            var place=Assert.Single(places);Assert.Equal(0,place.Z,9);
            var b=viewport.WorldToScreen(origin+place);
            Assert.True(Math.Abs(b.X-a.X-40)<=2&&Math.Abs(b.Y-a.Y+25)<=2,$"The mouse went 40, -25 px; the place went {b.X-a.X}, {b.Y-a.Y} px.");
            viewport.SetKeyedPlane(2,place);
            // The wheel zooms, and the next mouse move does not jump.
            places.Clear();viewport.MouseWheel(120,w/2+40,h/2-25,0);viewport.PointerMoved(w/2+40,h/2-25,0,0);
            Assert.True((Assert.Single(places)-place).Length<1e-6);

            // The plane that faces the eye: the move is across the line of sight.
            viewport.SetKeyedPlane(-1,default);Assert.Equal(-1,viewport.KeyedTransformAxis);Assert.Equal(default,viewport.KeyedPlaneDelta);
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"Choosing another plane with no move left the body moved.");
            places.Clear();viewport.PointerMoved(w/2+10,h/2+35,0,0);
            var free=Assert.Single(places);var camera=viewport.CaptureCamera();var sight=(camera.Target-camera.Eye).Normalized();
            Assert.True(free.Length>1&&Math.Abs(free.Dot(sight))<1e-6*free.Length+1e-9,$"The free move {free} is not across the line of sight {sight}.");
            viewport.SetKeyedPlane(-1,free);
            // Confirmed, it is reported as a move by that much.
            viewport.FinishKeyedTransform(true);
            Assert.True(finished is {Commit:true});
            Assert.True((new Vector3d(finished!.Value.Matrix[3],finished.Value.Matrix[7],finished.Value.Matrix[11])-free).Length<1e-9);
            Assert.True(viewport.RestoreDraggedPoses());

            // Back to an axis the plane is over; a turn has no plane; nothing to confirm in a plane reports nothing.
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);finished=null;
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            viewport.SetKeyedPlane(0,new(0,4,4));Assert.True(viewport.IsKeyedPlane);
            viewport.SetKeyedTransform(1,6);Assert.False(viewport.IsKeyedPlane);Assert.Equal(1,viewport.KeyedTransformAxis);Assert.Equal(6,viewport.KeyedTransformValue);
            Assert.Equal(before[7]+6,viewport.DisplayedPlacement(item.Path,item.BodyId)![7],6);Assert.Equal(before[11],viewport.DisplayedPlacement(item.Path,item.BodyId)![11],6);
            viewport.SetKeyedPlane(1,default);viewport.FinishKeyedTransform(true);Assert.Null(finished);
            Assert.Throws<ArgumentOutOfRangeException>(()=>{viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation);viewport.SetKeyedPlane(3,default);});
            viewport.FinishKeyedTransform(false);
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Rotation));
            Assert.Throws<InvalidOperationException>(()=>viewport.SetKeyedPlane(2,new(1,0,0)));
            viewport.FinishKeyedTransform(false);
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"The body is not back where it was.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>In the main window: the keys of the plane and free moves, G and R changing over, and Shift+D.</summary>
    [ViewportFact]
    public Task ShiftWithAnAxisMovesInAPlaneCMovesFreelyAndShiftDCopiesAndMoves()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var pane=Tree(window).OfType<ViewportPane>().First();var (w,h)=Size(host);
        async Task Key(int key){SendMessageW(host.Handle,0x100,key,0);SendMessageW(host.Handle,0x101,key,0);await HiddenDesktop.Settle(60);}
        async Task Chord(int key,int modifiers){Assert.True(OcctViewportHost.IsViewKey(key,modifiers));pane.Shortcut(new(key,modifiers));await HiddenDesktop.Settle(60);}
        const int G=0x47,R=0x52,X=0x58,Z=0x5A,C=0x43,D=0x44,Enter=0x0D,Esc=0x1B;
        RigidTransform3d Placement(BodyId body)
        {
            var snapshot=document.Session.Snapshot;
            return PrimitiveRecipes.Placement(snapshot.Features[snapshot.Bodies[body].Producer!.Value].Recipe);
        }
        async Task Taken(DocumentStateId from)=>await Until(()=>document.Session.Snapshot.StateId!=from&&!document.IsWorking,()=>"The document did not take it: "+main.StatusText);
        document.Selection.Replace([new(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(300);
        Assert.NotNull(viewport.OccurrenceGizmoState);
        // The viewport hands these keys over; outside a move the plane and free keys do nothing.
        Assert.True(OcctViewportHost.IsTransformKey(C,0)&&OcctViewportHost.IsTransformKey(X,1)&&OcctViewportHost.IsTransformKey(D,1));
        Assert.False(OcctViewportHost.IsTransformKey(C,1)||OcctViewportHost.IsTransformKey(D,0)||OcctViewportHost.IsTransformKey(G,1));
        var idle=document.Session.Snapshot.StateId;await Key(C);await Chord(Z,1);Assert.Null(pane.KeyedTransform);Assert.Equal(idle,document.Session.Snapshot.StateId);

        // The grid is 5 mm and does not snap (a change of the document during a move would end the move).
        await document.SetGridAsync(spacingMm:5,snap:false);await HiddenDesktop.Settle(300);
        // G says the planes and the free move too. Shift+Z: the XY plane; the mouse says where to.
        await Move(host,w/2,h/2);await Key(G);
        Assert.Equal("移动：按 X、Y 或 Z 选轴；Shift+X、Y、Z 在平面内移动，C 自由移动（Esc 取消）。",main.StatusText);
        await Chord(Z,1);
        Assert.True(pane.KeyedTransform is {IsPlane:true,Axis:2});Assert.True(viewport.IsKeyedPlane);
        Assert.Equal("在 XY 平面内移动：X 0 mm，Y 0 mm。移动鼠标；Enter 或单击确认，Esc 取消。",main.StatusText);
        // Digits are no amount in a plane.
        await Key(0x35);Assert.Equal("",pane.KeyedTransform!.Text);
        await Move(host,w/2+45,h/2-20);
        var place=viewport.KeyedPlaneDelta;
        Assert.True(place.Length>1&&Math.Abs(place.Z)<1e-9,$"The place is {place}.");
        Assert.Equal(Math.Round(place.X,3),place.X,12);Assert.Equal(Math.Round(place.Y,3),place.Y,12);
        Assert.Equal($"在 XY 平面内移动：X {place.X:0.###} mm，Y {place.Y:0.###} mm。移动鼠标；Enter 或单击确认，Esc 取消。",main.StatusText);
        // With Ctrl the place goes in steps of the grid (5 mm here) along both axes.
        viewport.PointerMoved(w/2+47,h/2-22,0,2);await HiddenDesktop.Settle(60);
        var stepped=viewport.KeyedPlaneDelta;
        Assert.True(Math.Abs(stepped.X/5-Math.Round(stepped.X/5))<1e-9&&Math.Abs(stepped.Y/5-Math.Round(stepped.Y/5))<1e-9&&stepped.Length>=5,$"With Ctrl the place is {stepped}.");
        var state=document.Session.Snapshot.StateId;var from=Placement(item.BodyId);
        await Key(Enter);await Taken(state);await HiddenDesktop.Settle(300);
        Assert.Null(pane.KeyedTransform);
        Assert.True((Placement(item.BodyId).Translation-(from.Translation+stepped)).Length<1e-6,$"The body went {Placement(item.BodyId).Translation-from.Translation}, not {stepped}.");

        // C: the move follows the mouse across the line of sight; Esc puts the body back.
        state=document.Session.Snapshot.StateId;
        await Move(host,w/2,h/2);await Key(G);await Key(C);
        Assert.True(pane.KeyedTransform is {IsPlane:true,Axis:-1});Assert.StartsWith("自由移动：X 0，Y 0，Z 0 mm。",main.StatusText);
        await Move(host,w/2-30,h/2+40);
        var free=viewport.KeyedPlaneDelta;var camera=viewport.CaptureCamera();
        Assert.True(free.Length>1&&Math.Abs(free.Dot((camera.Target-camera.Eye).Normalized()))<0.01*free.Length+0.002,$"The free move is {free}.");
        Assert.StartsWith($"自由移动：X {free.X:0.###}，Y {free.Y:0.###}，Z {free.Z:0.###} mm。",main.StatusText);
        // A plain axis key takes the move back onto that axis.
        await Key(X);Assert.True(pane.KeyedTransform is {IsPlane:false,Axis:0});Assert.False(viewport.IsKeyedPlane);
        await Key(Esc);Assert.Null(pane.KeyedTransform);Assert.Equal(state,document.Session.Snapshot.StateId);

        // R during a move starts a turn instead, G during a turn a move.
        await Key(G);await Key(X);await Key(0x38);Assert.Equal(8,viewport.KeyedTransformValue,9);
        await Key(R);
        Assert.Equal(KeyedTransformKind.Turn,pane.KeyedTransform?.Kind);Assert.Equal(-1,viewport.KeyedTransformAxis);Assert.Equal("转动：按 X、Y 或 Z 选轴（Esc 取消）。",main.StatusText);
        // A turn has no plane and no free move.
        await Chord(Z,1);await Key(C);Assert.True(pane.KeyedTransform is {IsPlane:false,Axis:-1});
        await Key(G);Assert.Equal(KeyedTransformKind.Move,pane.KeyedTransform?.Kind);
        await Key(Esc);Assert.Null(pane.KeyedTransform);Assert.Equal(state,document.Session.Snapshot.StateId);

        // Shift+D: a copy in place, selected, and a move of it under way; X 25 Enter puts it 25 mm along X. The first body stays.
        var first=Placement(item.BodyId);
        Assert.True(pane.RunViewKey(new(D,1)));
        await Until(()=>document.Session.Snapshot.Bodies.Count==2&&!document.IsWorking,()=>"Shift+D did not copy the body: "+main.StatusText);
        await Until(()=>pane.KeyedTransform is not null,()=>"The move of the copy did not start: "+main.StatusText);
        var copy=Assert.Single(document.Selection.Items).BodyId;Assert.NotEqual(item.BodyId,copy);
        Assert.Equal(KeyedTransformKind.Move,pane.KeyedTransform!.Kind);
        Assert.True((Placement(copy).Translation-first.Translation).Length<1e-9,"The copy is not in place.");
        state=document.Session.Snapshot.StateId;
        await Key(X);await Key(0x32);await Key(0x35);await Key(Enter);await Taken(state);await HiddenDesktop.Settle(300);
        var gizmoX=Placement(copy).Translation-first.Translation;
        Assert.Equal(25,gizmoX.Length,6);Assert.True((Placement(item.BodyId).Translation-first.Translation).Length<1e-9,"The first body moved.");
        Assert.Equal(copy,Assert.Single(document.Selection.Items).BodyId);

        // Two bodies selected: both are copied and the copies selected; the gizmo stands on no single one, so no move starts.
        main.SelectAllCommand.Execute(null);await HiddenDesktop.Settle(200);Assert.Equal(2,document.Selection.Items.Length);
        main.DuplicateBodiesCommand.Execute(null);
        await Until(()=>document.Session.Snapshot.Bodies.Count==4&&!document.IsWorking,()=>"The two bodies were not copied: "+main.StatusText);
        await HiddenDesktop.Settle(400);
        Assert.Equal(2,document.Selection.Items.Length);Assert.DoesNotContain(document.Selection.Items,i=>i.BodyId==item.BodyId||i.BodyId==copy);
        Assert.Null(pane.KeyedTransform);Assert.Equal("已复制 2 个实体，副本已选中。",main.StatusText);
        // The viewport's menu has it, with its key.
        var entry=pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>System.Windows.Automation.AutomationProperties.GetAutomationId(m)=="ViewportDuplicate");
        Assert.Equal("Shift+D",entry.InputGestureText);
    });
}
