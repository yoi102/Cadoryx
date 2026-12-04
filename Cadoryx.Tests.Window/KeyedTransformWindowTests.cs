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
/// 2026-12-04, fourth batch (Blender's G and R): a move or a turn steered from the keyboard. G or R starts it on what the move
/// gizmo stands on, X, Y or Z chooses one of the gizmo's axes, the mouse or typed digits give the amount, Enter or a click
/// confirms and Esc or the right button cancels. The document takes the result as it takes a drag of the gizmo; a typed amount
/// is taken as typed, also when the grid snaps.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewportMovesAndTurnsItsGizmoTargetByAnAxisAndAnAmount()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Keyed"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;var (w,h)=Size(host);
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);
            var before=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            int ended=0,clicked=0,selections=0;var followed=new List<double>();
            (ViewerManipulatorMode Mode,double[] Matrix,bool Commit)? finished=null;
            viewport.KeyedTransformEnded+=(_,_)=>ended++;viewport.KeyedTransformClicked+=(_,_)=>clicked++;
            viewport.KeyedTransformFollowed+=(_,e)=>followed.Add(e.Amount);
            viewport.OccurrenceGizmoFinished+=(_,r)=>finished=(r.Mode,r.WorldMatrix,r.Commit);
            viewport.SelectionChanged+=(_,_)=>selections++;

            // Nothing to move without the gizmo.
            Assert.False(viewport.CanKeyTransform);Assert.False(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            Assert.Throws<ArgumentOutOfRangeException>(()=>viewport.BeginKeyedTransform(ViewerManipulatorMode.Scaling));
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);
            var origin=V(viewport.OccurrenceGizmoState!.Position.Origin);
            var a=viewport.WorldToScreen(origin);var b=viewport.WorldToScreen(origin+new Vector3d(10,0,0));
            Assert.True(Math.Abs(b.X-a.X)+Math.Abs(b.Y-a.Y)>8,"The X axis is seen end on; the test needs it across the screen.");

            // A move: no axis and no amount yet, and no second one beside it.
            viewport.PointerMoved(w/2,h/2,0,0);
            Assert.True(viewport.CanKeyTransform);Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            Assert.True(viewport.IsKeyedTransform);Assert.Equal(-1,viewport.KeyedTransformAxis);Assert.False(viewport.CanKeyTransform);
            Assert.False(viewport.BeginKeyedTransform(ViewerManipulatorMode.Rotation));
            // Without an axis the mouse measures along nothing.
            viewport.PointerMoved(w/2+20,h/2,0,0);Assert.Empty(followed);
            viewport.PointerMoved(w/2,h/2,0,0);
            // 25 mm along X: the body and the gizmo go there.
            viewport.SetKeyedTransform(0,25);
            Assert.Equal(0,viewport.KeyedTransformAxis);Assert.Equal(25,viewport.KeyedTransformValue);
            var moved=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            Assert.Equal(before[3]+25,moved[3],6);Assert.Equal(before[7],moved[7],6);Assert.Equal(before[11],moved[11],6);
            Assert.True((V(viewport.OccurrenceGizmoState!.Position.Origin)-(origin+new Vector3d(25,0,0))).Length<1e-6,"The gizmo did not go with the body.");
            // The mouse along the axis: the amount goes on from the one shown, by what the mouse moved along the axis.
            viewport.PointerMoved(w/2+(b.X-a.X)*3,h/2+(b.Y-a.Y)*3,0,0);
            var onAxis=viewport.WorldToScreen(origin+new Vector3d(Assert.Single(followed)-25,0,0));
            Assert.True(Math.Abs(onAxis.X-(a.X+(b.X-a.X)*3))<=2&&Math.Abs(onAxis.Y-(a.Y+(b.Y-a.Y)*3))<=2&&followed[0]>40,
                $"The mouse went {(b.X-a.X)*3}, {(b.Y-a.Y)*3} px along the axis; the amount {followed[0]:G6} mm is {onAxis.X-a.X}, {onAxis.Y-a.Y} px along it.");
            // The wheel zooms during it, and the next mouse move does not jump.
            double scale=viewport.CaptureCamera().Scale;viewport.SetKeyedTransform(0,followed[0]);followed.Clear();
            viewport.MouseWheel(120,w/2+(b.X-a.X)*3,h/2+(b.Y-a.Y)*3,0);Assert.NotEqual(scale,viewport.CaptureCamera().Scale);
            viewport.PointerMoved(w/2+(b.X-a.X)*3,h/2+(b.Y-a.Y)*3,0,0);
            Assert.Equal(viewport.KeyedTransformValue,Assert.Single(followed),6);
            // The left button is reported to the owner; no button navigates, drags or selects during it.
            viewport.SetKeyedTransform(0,25);
            var camera=viewport.CaptureCamera();
            viewport.PointerPressed(2,w/2,h/2,0);viewport.PointerMoved(w/2+40,h/2+30,4,0);viewport.PointerReleased(2,w/2+40,h/2+30,0);
            Assert.Equal(camera,viewport.CaptureCamera());Assert.Equal(0,clicked);
            viewport.PointerPressed(0,10,10,0);Assert.Equal(1,clicked);Assert.True(viewport.IsKeyedTransform);
            // Confirmed: it ends, then the move is reported as a finished drag; the release of the click selects nothing.
            viewport.FinishKeyedTransform(true);
            Assert.Equal(1,ended);Assert.False(viewport.IsKeyedTransform);
            Assert.True(finished is {Mode:ViewerManipulatorMode.Translation,Commit:true});
            Assert.Equal(25,finished!.Value.Matrix[3],6);Assert.Equal(0,finished.Value.Matrix[7],6);Assert.Equal(0,finished.Value.Matrix[11],6);
            viewport.PointerReleased(0,10,10,0);Assert.Equal(0,selections);
            Assert.True(viewport.RestoreDraggedPoses());
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"The body did not go back after the move the document did not take.");

            // A turn: 90 degrees about Z turns the body's X axis to Y, about the gizmo's center; cancelled, the body is back.
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);finished=null;
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Rotation));
            viewport.SetKeyedTransform(2,90);
            var turned=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
            Assert.Equal(0,turned[0],6);Assert.Equal(1,turned[4],6);Assert.Equal(1,turned[10],6);
            Assert.True((V(viewport.OccurrenceGizmoState!.Position.Origin)-origin).Length<1e-6,"A turn moved the gizmo.");
            Assert.Throws<ArgumentOutOfRangeException>(()=>viewport.SetKeyedTransform(3,1));
            Assert.Throws<ArgumentOutOfRangeException>(()=>viewport.SetKeyedTransform(0,double.NaN));
            viewport.FinishKeyedTransform(false);
            Assert.Equal(2,ended);Assert.True(finished is {Commit:false});
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"The cancelled turn left the body turned.");
            Assert.False(viewport.RestoreDraggedPoses());

            // An amount of nothing is nothing to confirm: no move is reported.
            finished=null;Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            viewport.SetKeyedTransform(1,5);viewport.SetKeyedTransform(1,0);
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"An amount of nothing left the body moved.");
            viewport.FinishKeyedTransform(true);Assert.Equal(3,ended);Assert.Null(finished);

            // Whatever ends the gizmo's drag ends a keyed transform too: a cancelled input, a new target for the handles.
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));
            // The end of the mouse capture, which every release of a button brings, is not one of them.
            viewport.CancelInput(keepKeyedTransform:true);Assert.Equal(3,ended);Assert.True(viewport.IsKeyedTransform);
            viewport.CancelInput();Assert.Equal(4,ended);Assert.False(viewport.IsKeyedTransform);Assert.True(viewport.CanKeyTransform);
            Assert.True(viewport.BeginKeyedTransform(ViewerManipulatorMode.Translation));viewport.SetKeyedTransform(2,8);
            viewport.SetOccurrenceHandles(null);Assert.Equal(5,ended);Assert.False(viewport.IsKeyedTransform);
            SamePlacement(before,viewport.DisplayedPlacement(item.Path,item.BodyId),"Taking the gizmo away left the body moved.");
            Assert.False(viewport.CanKeyTransform);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>In the main window: the keys reach the view, the status bar follows, and the document takes the result.</summary>
    [ViewportFact]
    public Task GAndRWithAnAxisAndATypedAmountMoveAndTurnTheSelectedBodyExactly()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var pane=Tree(window).OfType<ViewportPane>().First();
        var hints=Tree(window).OfType<ItemsControl>().Single(i=>System.Windows.Automation.AutomationProperties.GetAutomationId(i)=="InputHints");
        string Hints()=>string.Join(" | ",hints.Items.Cast<InputHint>().Select(x=>x.Keys+" "+x.Action));
        async Task Key(int key){SendMessageW(host.Handle,0x100,key,0);SendMessageW(host.Handle,0x101,key,0);await HiddenDesktop.Settle(60);}
        async Task Keys(params int[] keys){foreach(var key in keys)await Key(key);}
        const int G=0x47,R=0x52,X=0x58,Y=0x59,Z=0x5A,Enter=0x0D,Esc=0x1B,Back=0x08,Point=0xBE,Minus=0xBD;
        RigidTransform3d Placement()
        {
            var snapshot=document.Session.Snapshot;
            return PrimitiveRecipes.Placement(snapshot.Features[snapshot.Bodies[item.BodyId].Producer!.Value].Recipe);
        }
        async Task Taken(DocumentStateId from)=>await Until(()=>document.Session.Snapshot.StateId!=from&&!document.IsWorking,()=>"The document did not take it: "+main.StatusText);

        // Nothing selected: G says what is missing and starts nothing.
        await Key(G);Assert.Null(pane.KeyedTransform);Assert.Equal("请先选中一个可以移动的实体或实例。",main.StatusText);
        // The other keys of a keyed transform do nothing outside one.
        var idle=document.Session.Snapshot.StateId;await Keys(X,0x35,Back,Minus,Point);Assert.Equal(idle,document.Session.Snapshot.StateId);Assert.Null(pane.KeyedTransform);

        document.Selection.Replace([new(item.Path,item.BodyId,item.Geometry.Revision)]);await HiddenDesktop.Settle(300);
        Assert.NotNull(viewport.OccurrenceGizmoState);Assert.EndsWith("H 隐藏 | G 移动 | R 转动",Hints());
        // The grid snaps to 100 mm: a typed amount is taken as typed all the same.
        await document.SetGridAsync(spacingMm:100,snap:true);await HiddenDesktop.Settle(300);
        var start=Placement();var shown=viewport.DisplayedPlacement(item.Path,item.BodyId)!;

        // G: the status bar asks for the axis, and the hints are the keyed transform's own.
        await Key(G);
        Assert.Equal(KeyedTransformKind.Move,pane.KeyedTransform?.Kind);Assert.True(document.IsKeyedTransform);Assert.True(viewport.IsKeyedTransform);
        Assert.Equal("移动：按 X、Y 或 Z 选轴；Shift+X、Y、Z 在平面内移动，C 自由移动（Esc 取消）。",main.StatusText);
        Assert.Equal("X Y Z 选轴 | 0–9 数值 | Ctrl 按步长 | Enter 确认 | Esc 取消 | 滚轮 缩放",Hints());
        // X, then 12.5 typed: the body is shown there, and the status bar says so.
        await Keys(X,0x31,0x62,Point,0x35);
        Assert.Equal("沿 X 移动：12.5 mm。输入数值或移动鼠标；Enter 或单击确认，Esc 取消。",main.StatusText);
        Assert.Equal(shown[3]+12.5,viewport.DisplayedPlacement(item.Path,item.BodyId)![3],6);
        // A typed amount is not the mouse's any more; Backspace and the minus sign edit it.
        await Move(host,300,200);await Move(host,360,240);Assert.Equal(12.5,viewport.KeyedTransformValue,9);
        await Keys(Back,Back,Minus);Assert.Equal(-12,viewport.KeyedTransformValue,9);
        await Keys(Minus,Point,0x35);Assert.Equal(12.5,viewport.KeyedTransformValue,9);
        var state=document.Session.Snapshot.StateId;
        await Key(Enter);await Taken(state);await HiddenDesktop.Settle(300);
        Assert.Null(pane.KeyedTransform);Assert.False(document.IsKeyedTransform);Assert.False(viewport.IsKeyedTransform);
        var moved=Placement();
        Assert.Equal(start.Translation.X+12.5,moved.Translation.X,9);Assert.Equal(start.Translation.Y,moved.Translation.Y,9);Assert.Equal(start.Translation.Z,moved.Translation.Z,9);
        // The body is still selected, the gizmo is on it, and the plain view's hints are back.
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);Assert.NotNull(viewport.OccurrenceGizmoState);
        Assert.EndsWith("H 隐藏 | G 移动 | R 转动",Hints());

        // R, Z, 90: the body turns a quarter about the gizmo's Z axis, which is the world's for this body.
        state=document.Session.Snapshot.StateId;
        await Keys(R,Z,0x39,0x30);
        Assert.Equal(KeyedTransformKind.Turn,pane.KeyedTransform?.Kind);
        Assert.Equal("绕 Z 转动：90°。输入角度或移动鼠标；Enter 或单击确认，Esc 取消。",main.StatusText);
        await Key(Enter);await Taken(state);await HiddenDesktop.Settle(300);
        var turnedX=Placement().Rotation.Rotate(new Vector3d(1,0,0));
        Assert.True((turnedX-new Vector3d(0,1,0)).Length<1e-9,$"The body's X axis points to {turnedX}.");

        // Esc cancels: nothing changes in the document, the body is back and stays selected.
        state=document.Session.Snapshot.StateId;var resting=viewport.DisplayedPlacement(item.Path,item.BodyId)!;
        await Keys(G,Y,0x37);Assert.Equal(7,viewport.KeyedTransformValue,9);
        await Key(Esc);
        Assert.Null(pane.KeyedTransform);Assert.False(viewport.IsKeyedTransform);Assert.Equal("已取消，没有移动。",main.StatusText);
        Assert.Equal(state,document.Session.Snapshot.StateId);Assert.Single(document.Selection.Items);
        SamePlacement(resting,viewport.DisplayedPlacement(item.Path,item.BodyId),"The cancelled move left the body moved.");
        // Enter with nothing to do cancels as well.
        await Keys(G,Enter);Assert.Null(pane.KeyedTransform);Assert.Equal(state,document.Session.Snapshot.StateId);

        // The middle button does nothing during it: neither its press nor its release (which ends the mouse capture) ends the turn.
        var (w,h)=Size(host);
        await Keys(R,X,0x34,0x35);Assert.True(viewport.IsKeyedTransform);var held=viewport.CaptureCamera();
        SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x200,0x10,At(w/2+40,h/2+25));SendMessageW(host.Handle,0x208,0,At(w/2+40,h/2+25));await HiddenDesktop.Settle(80);
        Assert.Equal(KeyedTransformKind.Turn,pane.KeyedTransform?.Kind);Assert.True(viewport.IsKeyedTransform);Assert.Equal(45,viewport.KeyedTransformValue,9);Assert.Equal(held,viewport.CaptureCamera());
        // The right button cancels, and no menu opens.
        SendMessageW(host.Handle,0x204,2,At(w-30,h-30));SendMessageW(host.Handle,0x205,0,At(w-30,h-30));await HiddenDesktop.Settle(120);
        Assert.Null(pane.KeyedTransform);Assert.False(viewport.IsKeyedTransform);Assert.Equal(state,document.Session.Snapshot.StateId);
        var menu=(ContextMenu)pane.Resources["ReviewContextMenu"];Assert.False(menu.IsOpen);
        SamePlacement(resting,viewport.DisplayedPlacement(item.Path,item.BodyId),"The cancelled turn left the body turned.");

        // The mouse gives the amount until one is typed, and a click confirms it. The grid does not snap now.
        await document.SetGridAsync(spacingMm:100,snap:false);await HiddenDesktop.Settle(300);
        state=document.Session.Snapshot.StateId;var from=Placement();
        var origin=V(viewport.OccurrenceGizmoState!.Position.Origin);var axis=V(viewport.OccurrenceGizmoState!.Position.XDirection);
        var a=viewport.WorldToScreen(origin);var b=viewport.WorldToScreen(origin+axis*10);
        await Move(host,w/2,h/2);await Keys(G,X);await Move(host,w/2+(b.X-a.X)*2,h/2+(b.Y-a.Y)*2);
        double amount=viewport.KeyedTransformValue;
        var onAxis=viewport.WorldToScreen(origin+axis*amount);
        Assert.True(Math.Abs(onAxis.X-(a.X+(b.X-a.X)*2))<=3&&Math.Abs(onAxis.Y-(a.Y+(b.Y-a.Y)*2))<=3&&amount>10,
            $"The mouse went {(b.X-a.X)*2}, {(b.Y-a.Y)*2} px along the axis; the amount {amount:G6} mm is {onAxis.X-a.X}, {onAxis.Y-a.Y} px along it.");
        Assert.Equal(Math.Round(amount,3),amount,12);
        Assert.Equal($"沿 X 移动：{amount:0.###} mm。输入数值或移动鼠标；Enter 或单击确认，Esc 取消。",main.StatusText);
        // The click is off the body: it confirms the move and does not change the selection.
        SendMessageW(host.Handle,0x201,1,At(6,h-6));SendMessageW(host.Handle,0x202,0,At(6,h-6));
        await Taken(state);await HiddenDesktop.Settle(300);
        Assert.Null(pane.KeyedTransform);
        Assert.True((Placement().Translation-(from.Translation+axis*amount)).Length<1e-6,$"The body went {Placement().Translation-from.Translation}, not {amount:G6} along {axis}.");
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);

        // With Ctrl held the mouse gives the amount in steps (Blender's Ctrl): the grid's spacing along an axis, 5 degrees about one.
        // Space confirms as Enter does.
        await document.SetGridAsync(spacingMm:5,snap:false);await HiddenDesktop.Settle(300);
        state=document.Session.Snapshot.StateId;from=Placement();
        origin=V(viewport.OccurrenceGizmoState!.Position.Origin);axis=V(viewport.OccurrenceGizmoState!.Position.XDirection);
        a=viewport.WorldToScreen(origin);b=viewport.WorldToScreen(origin+axis*10);
        await Move(host,w/2,h/2);await Keys(G,X);
        viewport.PointerMoved(w/2+(b.X-a.X)*2+3,h/2+(b.Y-a.Y)*2+1,0,2);await HiddenDesktop.Settle(60);
        double stepped=viewport.KeyedTransformValue;
        Assert.True(Math.Abs(stepped)>=5&&Math.Abs(stepped/5-Math.Round(stepped/5))<1e-9,$"With Ctrl the mouse gave {stepped:G9} mm, not a multiple of the 5 mm grid.");
        // Without Ctrl the same place gives what the mouse stands at.
        viewport.PointerMoved(w/2+(b.X-a.X)*2+3,h/2+(b.Y-a.Y)*2+1,0,0);await HiddenDesktop.Settle(60);
        Assert.True(Math.Abs(viewport.KeyedTransformValue-stepped)<=2.5&&viewport.KeyedTransformValue!=stepped,$"Without Ctrl the amount is {viewport.KeyedTransformValue:G9}, with it {stepped:G9}.");
        viewport.PointerMoved(w/2+(b.X-a.X)*2+3,h/2+(b.Y-a.Y)*2+1,0,2);await HiddenDesktop.Settle(60);Assert.Equal(stepped,viewport.KeyedTransformValue,9);
        await Key(0x20);await Taken(state);await HiddenDesktop.Settle(300);
        Assert.Null(pane.KeyedTransform);
        Assert.True((Placement().Translation-(from.Translation+axis*stepped)).Length<1e-6,$"The body went {Placement().Translation-from.Translation}, not {stepped:G6} along {axis}.");
        await Keys(R,Z);viewport.PointerMoved(w/2+70,h/2-50,0,2);await HiddenDesktop.Settle(60);
        double quarter=viewport.KeyedTransformValue/ViewportPane.KeyedTurnStepDegrees;
        Assert.True(Math.Abs(quarter-Math.Round(quarter))<1e-9,$"With Ctrl the mouse turned {viewport.KeyedTransformValue:G9} degrees, not a multiple of 5.");
        await Key(Esc);Assert.Null(pane.KeyedTransform);

        // The menu's entries start the same thing, and are there only while something can be moved.
        var entry=menu.Items.OfType<MenuItem>().Single(m=>m.Tag is "KeyedTurn");Assert.Equal("R",entry.InputGestureText);
        Assert.Equal("G",menu.Items.OfType<MenuItem>().Single(m=>m.Tag is "KeyedMove").InputGestureText);
        entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(()=>pane.KeyedTransform is not null,()=>"The menu entry did not start the turn.");
        Assert.Equal(KeyedTransformKind.Turn,pane.KeyedTransform!.Kind);
        // Another selection ends it.
        document.Selection.Replace([]);await HiddenDesktop.Settle(200);
        Assert.Null(pane.KeyedTransform);Assert.False(document.IsKeyedTransform);Assert.Equal("已取消，没有移动。",main.StatusText);
    });
}
