using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using System.Collections.Immutable;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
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
/// How the mouse feels (review of 2026-11-30): what is shown while dragging is what the release or the last click makes,
/// and a drag starts where it was pressed. The mouse is window messages or the controls' own pointer methods on the
/// hidden desktop; the user's mouse is not involved.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Point2d At(CadSketch sketch,SketchEntityId id)=>sketch.Points.Single(p=>p.Id==id).Position;
    private static double Distance(Point2d a,Point2d b)=>Math.Sqrt((a.X-b.X)*(a.X-b.X)+(a.Y-b.Y)*(a.Y-b.Y));
    private static SketchEntityId PointAt(CadSketch sketch,double x,double y)=>sketch.Points.Single(p=>Math.Abs(p.Position.X-x)<1e-9&&Math.Abs(p.Position.Y-y)<1e-9).Id;

    /// <summary>
    /// Dragging a corner of a constrained rectangle moves its neighbours with it while the mouse moves (they used to stay
    /// until the release and then jump), and the release keeps exactly what the drag showed.
    /// </summary>
    [Fact]
    public Task ARectangleCornerDraggedPullsItsNeighboursAlongAndTheReleaseKeepsWhatWasShown()=>Show(async ()=>
    {
        // A rectangle with its corner fixed but no width or height dimension: two degrees of freedom.
        var d=await Document((Block,"Block"));var part=d.Session.Snapshot.Features.Values.Single().PartId;
        var draft=new SketchDraft(CadSketch.Create(part,"Drag",RigidTransform3d.Identity));draft.AddRectangle(new(0,0),new(50,40));
        var free=draft.Value with{Constraints=draft.Value.Constraints.Where(c=>c is not OffsetXConstraint and not OffsetYConstraint).ToImmutableArray()};
        return(new SketchEditorWindow(new SketchEditorViewModel(d,Kernel,new Cadoryx.Sketching.ManagedSketchConstraintSolver(),free,true)),d);
    },async (window,_)=>
    {
        var editor=((SketchEditorWindow)window).Editor;var canvas=Find<SketchCanvas>(window,"Canvas");
        await Until(()=>!editor.IsWorking,()=>editor.Status);editor.Snap=false;editor.Tool="Select";
        var sketch=editor.Sketch;
        SketchEntityId corner=PointAt(sketch,50,40),right=PointAt(sketch,50,0),top=PointAt(sketch,0,40),fixedCorner=PointAt(sketch,0,0);

        canvas.PointerPressed(canvas.ToScreen(new(50,40)),MouseButton.Left,ModifierKeys.None);
        foreach(var to in new Point2d[]{new(51,40.5),new(54,42),new(57,44),new(60,45)}){canvas.PointerMoved(canvas.ToScreen(to));await HiddenDesktop.Settle();}
        await Until(()=>canvas.DragShown is {} s&&Distance(At(s,corner),new(60,45))<1e-4,()=>(canvas.DragShown is {} s?At(s,corner).ToString():"no solve yet")+" constraints: "+string.Join(",",editor.Sketch.Constraints.Select(c=>c.GetType().Name))+" dof "+editor.LiveDegreesOfFreedom);
        var shown=canvas.DragShown!;
        // Still dragging: the rectangle is a rectangle at the new corner, its fixed corner stays.
        Assert.Equal(60,At(shown,right).X,6);Assert.Equal(45,At(shown,top).Y,6);Assert.Equal(new Point2d(0,0),At(shown,fixedCorner));

        await canvas.PointerReleased(MouseButton.Left);await Until(()=>!editor.IsWorking,()=>editor.Status);
        Assert.Null(canvas.DragShown);
        foreach(var point in shown.Points)Assert.True(Distance(At(editor.Sketch,point.Id),point.Position)<1e-6,$"A point moved on release: {point.Position} became {At(editor.Sketch,point.Id)}.");
    });

    /// <summary>
    /// A cylinder drawn by mouse in the main viewport: after quick moves the ghost shows the latest size once the mouse stops
    /// (a move inside the 40 ms redraw throttle used to be dropped, so the body came out larger or smaller than its ghost),
    /// and the click makes the body the ghost showed.
    /// </summary>
    [ViewportFact]
    public Task ACylinderDrawnByMouseIsMadeAsItsGhostLastShowedIt()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);await HiddenDesktop.Settle(50);
        document.StartTool("Cylinder");Assert.True(document.IsViewportConstructing);
        var (w,h)=Size(host);int x=w/2-60,y=h/2+40;

        await Click(host,x,y);
        // The radius, in quick small steps as a hand moves, then held still.
        for(int i=1;i<=13;i++)await Move(host,x+i*7,y);
        await HiddenDesktop.Settle(150);
        var ghost=Assert.IsType<CylinderRecipe>(viewport.ConstructionGhostRecipe);
        Assert.Equal(document.SizeX,ghost.Radius,9);
        await Click(host,x+91,y);

        // The height, the same way.
        for(int i=1;i<=11;i++)await Move(host,x+91,y-i*6);
        await HiddenDesktop.Settle(150);
        ghost=Assert.IsType<CylinderRecipe>(viewport.ConstructionGhostRecipe);
        Assert.Equal(document.SizeZ,ghost.Height,9);Assert.Equal(document.SizeX,ghost.Radius,9);
        var camera=viewport.CaptureCamera();
        await Click(host,x+91,y-66);

        await Until(()=>document.Session.Snapshot.Features.Values.Any(f=>f.Recipe is CylinderRecipe)&&!document.IsWorking,()=>document.ToolStatus);
        var made=document.Session.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<CylinderRecipe>().Single();
        Assert.Equal(ghost.Radius,made.Radius,9);Assert.Equal(ghost.Height,made.Height,9);
        Assert.True((made.Placement.Translation-ghost.Placement.Translation).Length<1e-9,$"The body moved on the click: {ghost.Placement.Translation} became {made.Placement.Translation}.");
        // The body is in view, so the camera stays where the user had it (every commit used to fit the whole scene).
        await HiddenDesktop.Settle(500);Assert.False(pane.IsCameraAnimationActive);
        Assert.Equal(camera.Scale,viewport.CaptureCamera().Scale,9);Assert.True(Angle(camera,viewport.CaptureCamera())<1e-9,"The camera turned after the commit.");
    });

    /// <summary>
    /// Switching the language from the title bar while the window is open: the idle status, the command lines and the level
    /// column of the messages already shown follow it (they stayed "Ready", "Info" and "Information" when switching to Chinese).
    /// </summary>
    [ViewportFact]
    public Task SwitchingToChineseInTheWindowTranslatesTheStatusAndTheRowsAlreadyShown()=>InMainWindow(s=>s.General.CultureLcid=1033,async (window,main,_)=>
    {
        Assert.Equal("Ready",main.StatusText);
        main.ChangeCultureCommand.Execute("2052");await HiddenDesktop.Settle(300);
        Assert.Equal("就绪",main.StatusText);
        Assert.All(main.CommandLine.Entries,e=>Assert.DoesNotMatch("^(Info|Action)$",e.KindLabel));
        // The messages share the bottom panel with the commands and are closed at first.
        main.Messages.IsOpen=true;await HiddenDesktop.Settle(200);
        var levels=Tree(window).OfType<Cadoryx.wpf.Views.Toolboxes.MessagesToolboxView>().Single().FindName("MessagesList") is System.Windows.Controls.ItemsControl list
            ?Tree(list).OfType<System.Windows.Controls.TextBlock>().Select(t=>t.Text).ToList():[];
        Assert.Contains("信息",levels);Assert.DoesNotContain("Information",levels);
    });

    /// <summary>
    /// The shell editor starts on the only body (the list was empty and the 3D view blank until it was chosen) and, before
    /// a face is picked, says what to pick instead of reporting a parameter error.
    /// </summary>
    [ViewportFact]
    public Task TheShellEditorStartsOnTheOnlyBodyAndAsksForFacesWithoutAnError()=>Show(async ()=>
    {
        SoftwareOpenGl.Load();var d=await Document((Block,"Block"));
        return(new FaceFeatureEditorWindow(new FaceFeatureEditorViewModel(d,Kernel,FaceFeatureKind.Shell)),d);
    },async (window,_)=>
    {
        var editor=(FaceFeatureEditorViewModel)window.DataContext;
        Assert.NotNull(editor.SelectedSource);
        await editor.PreviewCommand.ExecuteAsync(null);
        Assert.Equal(editor.Hint,editor.Status);Assert.False(editor.HasCandidate);
    });

    /// <summary>A body made out of view (typed far away in the modeling panel) brings the camera to it, eased; one in view leaves it alone.</summary>
    [ViewportFact]
    public Task ABodyConfirmedOutOfViewIsShownAndTheCameraMovesOnlyThen()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        main.FitViewCommand.Execute(null);await Until(()=>!pane.IsCameraAnimationActive);await HiddenDesktop.Settle(100);
        async Task Confirm(double x)
        {
            document.StartTool("Box");document.CancelViewportConstruction();
            document.PositionX=x;document.PositionY=0;document.PositionZ=0;document.SizeX=10;document.SizeY=10;document.SizeZ=10;
            await document.PreviewCommand.ExecuteAsync(null);await document.ConfirmCommand.ExecuteAsync(null);
            await Until(()=>!document.IsWorking,()=>document.ToolStatus);await HiddenDesktop.Settle(100);
        }
        var before=viewport.CaptureCamera();
        await Confirm(5);
        Assert.False(pane.IsCameraAnimationActive,"A box made inside the view moved the camera.");Assert.Equal(before.Scale,viewport.CaptureCamera().Scale,9);
        await Confirm(4000);
        Assert.True(pane.IsCameraAnimationActive||Math.Abs(viewport.CaptureCamera().Scale-before.Scale)>1e-6,"A box made far out of view was not brought into it.");
        await Until(()=>!pane.IsCameraAnimationActive);
        Assert.Equal(3,document.Session.Snapshot.Bodies.Count);
    });

    /// <summary>
    /// A body row of the model tree offers by right click what the viewport menu offers for it (it had only rename and delete):
    /// isolating it from there selects it and hides the other bodies until "show all".
    /// </summary>
    [ViewportFact]
    public Task ABodyRowOfTheTreeIsolatesFocusesAndHidesFromItsMenu()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(5,5,5,RigidTransform3d.Translate(80,0,0)),"Small"));
        await HiddenDesktop.Settle(200);
        System.Windows.Controls.TreeViewItem? row=null;
        await Until(()=>{foreach(var r in Tree(window).OfType<System.Windows.Controls.TreeViewItem>())r.IsExpanded=true;return (row=Tree(window).OfType<System.Windows.Controls.TreeViewItem>().FirstOrDefault(r=>r.DataContext is Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel{Name:"Small",Target:not null}))is not null;},()=>string.Join(" | ",Tree(window).OfType<System.Windows.Controls.TreeViewItem>().Select(r=>r.DataContext is Cadoryx.ViewModels.Toolboxes.ModelTreeItemViewModel m?m.Name+"/"+m.Kind+"/"+(m.Target is not null):r.DataContext?.GetType().Name)));
        // The row has its menu before the first right click: a menu made during the opening event showed only on the second one.
        var before=Assert.IsType<System.Windows.Controls.ContextMenu>(row!.ContextMenu);
        var inside=Tree(row!).OfType<System.Windows.Controls.TextBlock>().First(t=>t.Text=="Small");
        var opening=(System.Windows.Controls.ContextMenuEventArgs)typeof(System.Windows.Controls.ContextMenuEventArgs)
            .GetConstructor(System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance,[typeof(object),typeof(bool)])!.Invoke([inside,true]);
        opening.RoutedEvent=System.Windows.FrameworkElement.ContextMenuOpeningEvent;inside.RaiseEvent(opening);
        var menu=Assert.IsType<System.Windows.Controls.ContextMenu>(row!.ContextMenu);Assert.Same(before,menu);
        var headers=menu.Items.OfType<System.Windows.Controls.MenuItem>().Select(m=>(string)m.Header).ToArray();
        foreach(var expected in new[]{Cadoryx.Lang.Strings.Strings.ReviewFocus,Cadoryx.Lang.Strings.Strings.ReviewIsolate,Cadoryx.Lang.Strings.Strings.ReviewHide,Cadoryx.Lang.Strings.Strings.Rename,Cadoryx.Lang.Strings.Strings.Delete})
            Assert.Contains(expected,headers);
        menu.Items.OfType<System.Windows.Controls.MenuItem>().Single(m=>(string)m.Header==Cadoryx.Lang.Strings.Strings.ReviewIsolate)
            .RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        await HiddenDesktop.Settle(100);
        Assert.True(document.Review.IsFiltered);
        Assert.Equal("Small",document.Session.Snapshot.Bodies[Assert.Single(document.Selection.Items).BodyId].Name);
        document.Review.ShowAllCommand.Execute(null);Assert.False(document.Review.IsFiltered);
    });

    /// <summary>The move arrow of the gizmo takes the part along with the cursor from the press on: no jump on the first pixel, no lag or overshoot after.</summary>
    [ViewportFact]
    public Task TheMoveArrowOfTheGizmoFollowsTheCursorFromThePress()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Gizmo"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new System.Windows.Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.Redraw();
            static Vector3d V(ViewerXyz v)=>new(v.X,v.Y,v.Z);
            var origin=V(viewport.OccurrenceGizmoState!.Position.Origin);var center=viewport.WorldToScreen(origin);
            var arrow=new TransformGizmoPart(ViewerManipulatorMode.Translation,0);
            (int X,int Y)? grip=null;
            for(int r=8;r<=140&&grip is null;r+=2)for(int a=0;a<360;a+=3)
            {
                int gx=center.X+(int)Math.Round(r*Math.Cos(a*Math.PI/180)),gy=center.Y+(int)Math.Round(r*Math.Sin(a*Math.PI/180));
                if(viewport.HitTransformGizmo(gx,gy)==arrow){grip=(gx,gy);break;}
            }
            Assert.NotNull(grip);
            // The screen direction of the X axis at the gizmo, per millimetre.
            var ahead=viewport.WorldToScreen(origin+new Vector3d(10,0,0));
            double ux=(ahead.X-center.X)/10d,uy=(ahead.Y-center.Y)/10d,perMm=Math.Sqrt(ux*ux+uy*uy);ux/=perMm;uy/=perMm;
            Assert.True(perMm>0.5,"The X arrow is seen end on.");

            viewport.PointerPressed(0,grip.Value.X,grip.Value.Y,0);
            double Moved()=>(V(viewport.OccurrenceGizmoState!.Position.Origin)-origin).Length*perMm;
            viewport.PointerMoved(grip.Value.X+(int)Math.Round(ux),grip.Value.Y+(int)Math.Round(uy),1,0);
            Assert.True(Moved()<2.5,$"The first pixel moved the part {Moved():0.0} px.");
            foreach(int px in new[]{10,25,40,60})
            {
                viewport.PointerMoved(grip.Value.X+(int)Math.Round(ux*px),grip.Value.Y+(int)Math.Round(uy*px),1,0);
                Assert.True(Math.Abs(Moved()-px)<2.5,$"After {px} px along the arrow the part moved {Moved():0.0} px.");
            }
            double[]? finished=null;viewport.OccurrenceGizmoFinished+=(_,r)=>finished=r.WorldMatrix;
            viewport.PointerReleased(0,grip.Value.X+(int)Math.Round(ux*60),grip.Value.Y+(int)Math.Round(uy*60),0);
            Assert.NotNull(finished);
            var (moved,_)=OccurrenceGizmoMath.Decompose(finished!);
            Assert.True(Math.Abs(moved.Translation.X*perMm-60)<2.5&&Math.Abs(moved.Translation.Y)<1e-6&&Math.Abs(moved.Translation.Z)<1e-6,$"Released at {moved.Translation}.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// A size ball sits on the face center, which lies on the gizmo arrow of the same axis. A press on the ball resizes,
    /// a press on the arrow beside it moves, and the hover shows which of the two a press would take.
    /// </summary>
    [ViewportFact]
    public Task ASizeBallOnTheGizmoArrowAndTheArrowBesideItEachTakeTheirOwnPress()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Gizmo"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new System.Windows.Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.SetSolidHandles(Block,item.WorldTransform);viewport.Redraw();
            Assert.Equal(TransformGizmoMath.ArrowLength*viewport.HandleScale,viewport.OccurrenceGizmoState!.Size,6);
            static Vector3d V(ViewerXyz v)=>new(v.X,v.Y,v.Z);
            double Distance((int X,int Y) a,(int X,int Y) b)=>Math.Sqrt(Math.Pow(a.X-b.X,2)+Math.Pow(a.Y-b.Y,2));
            // Zoom until the +X face center (the BoxX ball) lies on the X arrow, between the plane square and the tip.
            (int X,int Y) center=default,ball=default;
            for(int step=0;step<40;step++)
            {
                center=viewport.WorldToScreen(V(viewport.OccurrenceGizmoState!.Position.Origin));
                ball=viewport.WorldToScreen(item.WorldTransform.Apply(new(Block.X,Block.Y/2,Block.Z/2)));
                double along=Distance(center,ball)/viewport.HandleScale;
                if(along>TransformGizmoMath.ShaftLength-20&&along<TransformGizmoMath.ArrowLength-8)break;
                viewport.MouseWheel(along>TransformGizmoMath.ArrowLength-8?-120:120,center.X,center.Y,0);
                viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.SetSolidHandles(Block,item.WorldTransform);
            }
            double reach=Distance(center,ball)/viewport.HandleScale;
            Assert.True(reach>TransformGizmoMath.ShaftLength-20&&reach<TransformGizmoMath.ArrowLength-8,$"The ball is {reach:0} px from the gizmo center.");
            var arrow=new TransformGizmoPart(ViewerManipulatorMode.Translation,0);
            double ux=(ball.X-center.X)/Distance(center,ball),uy=(ball.Y-center.Y)/Distance(center,ball);
            double ballRadius=viewport.SolidHandleScreenRadii.Max();
            // On the ball the press is the ball's: no gizmo part is offered there.
            Assert.Null(viewport.HitTransformGizmo(ball.X,ball.Y));
            // A point on the same arrow just clear of the ball, still inside the ball's catch area, belongs to the arrow.
            (int X,int Y)? onArrow=null;
            foreach(double offset in new[]{-12d,-13,-11,12,13,11})
            {
                var p=(X:ball.X+(int)Math.Round(ux*offset),Y:ball.Y+(int)Math.Round(uy*offset));
                if(Distance(p,ball)>ballRadius+2&&viewport.HitTransformGizmo(p.X,p.Y)==arrow){onArrow=p;break;}
            }
            Assert.NotNull(onArrow);

            var sized=new List<SolidDimension>();bool sizeFinished=false;double[]? moved=null;
            viewport.SolidHandleChanged+=(_,c)=>sized.Add(c.Dimension);
            viewport.SolidHandleFinished+=(_,_)=>sizeFinished=true;
            viewport.OccurrenceGizmoFinished+=(_,r)=>moved=r.WorldMatrix;

            viewport.PointerMoved(ball.X,ball.Y,0,0);
            Assert.Equal(ViewerManipulatorMode.None,viewport.OccurrenceGizmoState!.ActiveMode);
            viewport.PointerPressed(0,ball.X,ball.Y,0);
            viewport.PointerMoved(ball.X+(int)Math.Round(ux*20),ball.Y+(int)Math.Round(uy*20),1,0);
            viewport.PointerReleased(0,ball.X+(int)Math.Round(ux*20),ball.Y+(int)Math.Round(uy*20),0);
            Assert.True(sizeFinished,"A press on the ball did not take the size handle.");
            Assert.Contains(SolidDimension.BoxX,sized);Assert.Null(moved);

            sized.Clear();sizeFinished=false;
            viewport.SetOccurrenceHandles(item.Path,item.BodyId);viewport.SetSolidHandles(Block,item.WorldTransform);
            viewport.PointerMoved(onArrow.Value.X,onArrow.Value.Y,0,0);
            Assert.Equal(0,viewport.OccurrenceGizmoState!.ActiveAxis);
            viewport.PointerPressed(0,onArrow.Value.X,onArrow.Value.Y,0);
            viewport.PointerMoved(onArrow.Value.X+(int)Math.Round(ux*20),onArrow.Value.Y+(int)Math.Round(uy*20),1,0);
            viewport.PointerReleased(0,onArrow.Value.X+(int)Math.Round(ux*20),onArrow.Value.Y+(int)Math.Round(uy*20),0);
            Assert.NotNull(moved);Assert.False(sizeFinished);Assert.Empty(sized);
            var (delta,_)=OccurrenceGizmoMath.Decompose(moved!);
            Assert.True(delta.Translation.X>0&&Math.Abs(delta.Translation.Y)<1e-6&&Math.Abs(delta.Translation.Z)<1e-6,$"Moved by {delta.Translation}.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// Zoomed out so far that one millimetre is under two pixels, a size ball still takes a press, and the drag changes
    /// the size by what the mouse travelled along the axis on screen.
    /// </summary>
    [ViewportFact]
    public Task ASizeBallZoomedOutStillTakesThePressAndFollowsTheMouse()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Ball"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new System.Windows.Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var item=Assert.Single(scene.Items);
            var ballWorld=item.WorldTransform.Apply(new(Block.X,Block.Y/2,Block.Z/2));
            for(int step=0;step<80&&viewport.PixelsPerMillimeter(ballWorld)>=1.5;step++)
            {
                var c=viewport.WorldToScreen(item.WorldTransform.Apply(new(Block.X/2,Block.Y/2,Block.Z/2)));
                viewport.MouseWheel(-120,c.X,c.Y,0);
            }
            double perMillimetre=viewport.PixelsPerMillimeter(ballWorld);
            Assert.True(perMillimetre<1.5,$"Still {perMillimetre:0.00} px/mm.");
            viewport.SetSolidHandles(Block,item.WorldTransform);viewport.Redraw();
            var ball=viewport.WorldToScreen(ballWorld);
            var far=viewport.WorldToScreen(ballWorld+item.WorldTransform.Rotation.Rotate(new Vector3d(100,0,0)));
            double pixels=Math.Sqrt(Math.Pow(far.X-ball.X,2)+Math.Pow(far.Y-ball.Y,2));
            double ux=(far.X-ball.X)/pixels,uy=(far.Y-ball.Y)/pixels;
            var end=(X:ball.X+(int)Math.Round(ux*30),Y:ball.Y+(int)Math.Round(uy*30));
            double travelled=(end.X-ball.X)*ux+(end.Y-ball.Y)*uy;
            double expected=Block.X+travelled*100/pixels;

            double? last=null;bool finished=false;
            viewport.SolidHandleChanged+=(_,c)=>{if(c.Dimension==SolidDimension.BoxX)last=c.Value;};
            viewport.SolidHandleFinished+=(_,_)=>finished=true;
            viewport.PointerPressed(0,ball.X,ball.Y,0);
            viewport.PointerMoved(end.X,end.Y,1,0);
            viewport.PointerReleased(0,end.X,end.Y,0);
            Assert.True(finished,"A press on the zoomed-out ball did not take the size handle.");
            Assert.NotNull(last);
            Assert.True(Math.Abs(last!.Value-expected)<expected*0.03,$"Size {last:0.00}, expected {expected:0.00}.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>
    /// Every ball marker (measurement point, sketch point, control point, size ball) is drawn filled. Their presentations
    /// used the wireframe default, which draws only a sphere's seam, a faint ring.
    /// </summary>
    [ViewportFact]
    public Task BallMarkersAreDrawnFilled()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Markers"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new System.Windows.Window{Width=640,Height=480,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            var scene=CadScene.FromDocument(session.Snapshot);viewport.SetScene(scene);viewport.FitAll();await HiddenDesktop.Settle(50);
            var top=new Vector3d(Block.X/2,Block.Y/2,Block.Z);
            async Task<int> Covered(Action show,Action hide)
            {
                viewport.Redraw();await HiddenDesktop.Settle(50);var before=Picture(host).Pixels;
                show();viewport.Redraw();await HiddenDesktop.Settle(50);var after=Picture(host).Pixels;
                hide();viewport.Redraw();await HiddenDesktop.Settle(20);
                return Different(before,after);
            }
            // A filled ball of radius r covers at least πr² pixels (shading and smoothing add a rim); a seam ring about 2πr.
            double Disc(double radius)=>Math.PI*radius*radius*viewport.HandleScale*viewport.HandleScale;
            var counts=new Dictionary<string,(int Pixels,double Least)>
            {
                ["measurement point"]=(await Covered(()=>viewport.SetMeasurementOverlay([top]),()=>viewport.SetMeasurementOverlay([])),Disc(6)),
                ["sketch point"]=(await Covered(()=>viewport.SetSketchOverlay([[top]]),()=>viewport.SetSketchOverlay([])),Disc(4)),
                ["chosen control point"]=(await Covered(()=>viewport.SetControlPoints([top],1,0),()=>viewport.SetControlPoints([],1,null)),Disc(7)),
                ["size balls"]=(await Covered(()=>viewport.SetSolidHandles(Block,RigidTransform3d.Identity),()=>viewport.SetSolidHandles(null,RigidTransform3d.Identity)),3*Disc(8)),
            };
            foreach(var (name,(pixels,least)) in counts)
                Assert.True(pixels>=least,$"The {name} covers {pixels} pixels, a filled one at least {least:0}.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });
}
