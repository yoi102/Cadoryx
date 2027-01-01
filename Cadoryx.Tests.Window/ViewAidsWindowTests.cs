using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, the rest of the second look at FreeCAD (its commands, read from the installed program): the dimetric and trimetric
/// views, the bounding box of the selection, the turntable, the selection before and after, and the selection of faces by a
/// dragged window, which the view already had.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewHasDimetricAndTrimetricViewsABoundingBoxATurntableAndASelectionHistory()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,provider)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var pane=Tree(window).OfType<ViewportPane>().First();var (w,h)=Size(host);
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        static string? Id(DependencyObject element)=>System.Windows.Automation.AutomationProperties.GetAutomationId(element);
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(80,0,0)),"Second"));
        await Until(()=>viewport.VisibleBodyCount==2);document.FitView();await Still();
        var second=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Second").Id;
        SelectionTarget Target(BodyId body)=>document.Scene.Items.Where(i=>i.BodyId==body).Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)).Single();

        // The dimetric and trimetric views, from the "more views" menu: the eye in front, to the right and above, Z up.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.ViewTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var more=Tree(ribbon).OfType<Button>().Single(b=>Id(b)=="AxonometricMenuButton");more.ContextMenu!.DataContext=main;await HiddenDesktop.Settle(30);
        var views=more.ContextMenu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(new object[]{"二等轴测","三等轴测"},views.Skip(10).Take(2).Select(e=>e.Header));
        views[10].Command.Execute(views[10].CommandParameter);await Still();
        var dimetric=viewport.CaptureCamera();var sight=(dimetric.Target-dimetric.Eye).Normalized();
        Assert.True((sight-new Vector3d(-0.333333,0.881917,-0.333333)).Length<1e-4,$"The dimetric view looks along {sight}.");Assert.True(dimetric.Up.Z>0.5);
        views[11].Command.Execute(views[11].CommandParameter);await Still();
        var trimetric=viewport.CaptureCamera();var from=(trimetric.Eye-trimetric.Target).Normalized();
        Assert.True(from.X>0&&from.Y<0&&from.Z>0&&(from+sight).Length>0.05,$"The trimetric view looks from {from}.");
        main.SetViewCommand.Execute("Axonometric");await Still();document.FitView();await Still();

        // The bounding box of the selection, from the effects menu: drawn around what is selected, its size in the status bar.
        var effects=Tree(ribbon).OfType<Button>().Single(b=>Id(b)=="VisualEffectsMenuButton");effects.ContextMenu!.DataContext=main;await HiddenDesktop.Settle(30);
        var box=effects.ContextMenu.Items.OfType<MenuItem>().Single(m=>Id(m)=="VisualEffectsSelectionBounds");
        Assert.Equal("选择的包围盒",box.Header);Assert.False(box.IsChecked);Assert.False(viewport.SelectionBoundsDrawn);
        static int Orange((int Width,int Height,int[] Pixels) picture)=>picture.Pixels.Count(pixel=>{var (r,g,b)=Rgb(pixel);return r>200&&g>90&&g<190&&b<90;});
        document.Selection.Replace([Target(item.BodyId)]);await HiddenDesktop.Settle(200);await Move(host,3,3);
        int before=Orange(Picture(host));
        box.Command.Execute(null);await HiddenDesktop.Settle(200);
        Assert.True(box.IsChecked);Assert.True(viewport.SelectionBoundsDrawn);
        var bounds=viewport.SelectionBounds!.Value;var size=bounds.Max-bounds.Min;
        Assert.Equal(40,size.X,6);Assert.Equal(30,size.Y,6);Assert.Equal(20,size.Z,6);
        Assert.True(Orange(Picture(host))>before+100,"The box is not in the picture.");
        var store=(IApplicationSettingsStore)provider.GetService(typeof(IApplicationSettingsStore))!;Assert.True(store.Load().Viewport.ShowSelectionBounds);
        // Selecting says the size; both bodies give the box around both; nothing selected, no box.
        document.Selection.Replace([Target(second)]);await HiddenDesktop.Settle(200);
        Assert.Equal("包围盒：10 × 10 × 10 mm（X × Y × Z）",main.StatusText);
        document.Selection.Replace([Target(item.BodyId),Target(second)]);await HiddenDesktop.Settle(200);
        var both=viewport.SelectionBounds!.Value;
        Assert.Equal($"包围盒：{both.Max.X-both.Min.X:0.###} × 30 × 20 mm（X × Y × Z）",main.StatusText);Assert.True(both.Max.X-both.Min.X>=90);
        document.Selection.Replace([]);await HiddenDesktop.Settle(200);
        Assert.Null(viewport.SelectionBounds);Assert.False(viewport.SelectionBoundsDrawn);
        // The box is never picked: a click where an edge of it was selects the body behind or nothing, and the box is no body.
        document.Selection.Replace([Target(item.BodyId)]);await HiddenDesktop.Settle(200);Assert.True(viewport.SelectionBoundsDrawn);
        box.Command.Execute(null);await HiddenDesktop.Settle(200);
        Assert.False(viewport.SelectionBoundsDrawn);Assert.False(store.Load().Viewport.ShowSelectionBounds);Assert.Equal("不再显示选择的包围盒。",main.StatusText);

        // The selection before and after (Alt+Left and Alt+Right are the window's keys for them).
        Assert.True(OcctViewportHost.IsSelectionHistoryKey(0x25,4)&&OcctViewportHost.IsSelectionHistoryKey(0x27,4)&&!OcctViewportHost.IsSelectionHistoryKey(0x25,0));
        var back=ViewportPane.MatchingBinding(window.InputBindings,System.Windows.Input.Key.Left,ModifierKeys.Alt)!.Command;
        var forward=ViewportPane.MatchingBinding(window.InputBindings,System.Windows.Input.Key.Right,ModifierKeys.Alt)!.Command;
        Assert.Same(main.SelectionBackCommand,back);Assert.Same(main.SelectionForwardCommand,forward);
        BodyId[] Selected()=>document.Selection.Items.Select(i=>i.BodyId).ToArray();
        // So far: the first body, the second, both, the first. Now nothing is selected.
        document.Selection.Replace([]);await HiddenDesktop.Settle(100);
        back.Execute(null);Assert.Equal(new[]{item.BodyId},Selected());
        back.Execute(null);Assert.Equal(2,Selected().Length);
        back.Execute(null);Assert.Equal(new[]{second},Selected());
        forward.Execute(null);Assert.Equal(2,Selected().Length);
        forward.Execute(null);Assert.Equal(new[]{item.BodyId},Selected());
        forward.Execute(null);Assert.Equal(new[]{item.BodyId},Selected());Assert.Equal("没有更新的选择。",main.StatusText);
        // A new selection after going back forgets what lay ahead.
        back.Execute(null);back.Execute(null);Assert.Equal(new[]{second},Selected());
        document.Selection.Replace([Target(item.BodyId)]);
        forward.Execute(null);Assert.Equal(new[]{item.BodyId},Selected());Assert.Equal("没有更新的选择。",main.StatusText);
        // A body that is gone is left out; a selection of which nothing is left is passed over.
        back.Execute(null);Assert.Equal(new[]{second},Selected());
        document.Selection.Replace([Target(second)]);await document.DeleteSelectionAsync();await Until(()=>viewport.VisibleBodyCount==1,()=>"The second body was not deleted.");
        await HiddenDesktop.Settle(200);
        document.Selection.Replace([]);back.Execute(null);
        Assert.Equal(new[]{item.BodyId},Selected());
        // The viewport's menu has both.
        Assert.Equal("Alt+←",pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>Id(m)=="ViewportSelectionBack").InputGestureText);
        Assert.Equal("Alt+→",pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>Id(m)=="ViewportSelectionForward").InputGestureText);
        document.Selection.Replace([]);await HiddenDesktop.Settle(100);

        // The turntable: the view turns about the vertical by itself; Esc stops it, and so does a mouse button in the view.
        var turn=views.Single(v=>ReferenceEquals(v.Command,main.ToggleTurntableCommand));Assert.Equal("转台展示",turn.Header);
        var start=viewport.CaptureCamera();
        turn.Command.Execute(null);await HiddenDesktop.Settle(700);
        Assert.True(document.IsTurntable&&pane.IsTurntableRunning);Assert.Equal("转台展示：视图绕竖直方向转动，Esc 或按下鼠标停止。",main.StatusText);
        var turned=viewport.CaptureCamera();var a=start.Eye-start.Target;var b=turned.Eye-turned.Target;
        double angle=Math.Acos(Math.Clamp((a.X*b.X+a.Y*b.Y)/Math.Sqrt((a.X*a.X+a.Y*a.Y)*(b.X*b.X+b.Y*b.Y)),-1,1))*180/Math.PI;
        Assert.True(angle is >5 and <60,$"In about 0.7 s the view turned {angle:0.#} degrees.");
        Assert.True((turned.Target-start.Target).Length<1e-6&&Math.Abs(a.Z-b.Z)<1e-6&&Math.Abs(a.Length-b.Length)<1e-6,"The turntable moved the target, the height or the distance.");
        SendMessageW(host.Handle,0x100,27,0);SendMessageW(host.Handle,0x101,27,0);await HiddenDesktop.Settle(150);
        Assert.False(document.IsTurntable||pane.IsTurntableRunning);Assert.Equal("转台展示已停止。",main.StatusText);
        var stopped=viewport.CaptureCamera();await HiddenDesktop.Settle(200);Assert.Equal(stopped,viewport.CaptureCamera());
        turn.Command.Execute(null);await HiddenDesktop.Settle(200);Assert.True(pane.IsTurntableRunning);
        SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));await HiddenDesktop.Settle(150);
        Assert.False(document.IsTurntable||pane.IsTurntableRunning);

        // A window dragged at the face level selects the faces it surrounds (FreeCAD's box element selection): the view already did.
        main.SetViewCommand.Execute("Axonometric");await Still();document.FitView();await Still();
        document.Review.SelectionLevel=CadSelectionLevel.Face;await HiddenDesktop.Settle(200);
        int faces=0;viewport.GeometrySelectionChanged+=(_,picked)=>faces=picked.Item2;
        SendMessageW(host.Handle,0x201,1,At(20,20));for(int step=1;step<=5;step++)SendMessageW(host.Handle,0x200,1,At(20+(w-40)*step/5,20+(h-40)*step/5));
        SendMessageW(host.Handle,0x202,0,At(w-20,h-20));await HiddenDesktop.Settle(200);
        Assert.True(faces>=3,$"The window selected {faces} faces.");
        // G4 (2026-12-09): at the vertex level the same window selects the corners it surrounds, and the status bar says how many.
        document.Review.SelectionLevel=CadSelectionLevel.Vertex;await HiddenDesktop.Settle(200);
        int vertices=0;viewport.GeometrySelectionChanged+=(_,picked)=>{if(picked.Item1==CadSelectionLevel.Vertex)vertices=picked.Item2;};
        SendMessageW(host.Handle,0x201,1,At(20,20));for(int step=1;step<=5;step++)SendMessageW(host.Handle,0x200,1,At(20+(w-40)*step/5,20+(h-40)*step/5));
        SendMessageW(host.Handle,0x202,0,At(w-20,h-20));await HiddenDesktop.Settle(200);
        Assert.True(vertices>=4,$"The window selected {vertices} vertices.");
        Assert.Equal(string.Format(Strings.GeometrySelectionCount,vertices,Strings.SelectionVertex),main.StatusText);
        document.Review.SelectionLevel=CadSelectionLevel.Entity;await HiddenDesktop.Settle(100);
    });

    /// <summary>
    /// FreeCAD's "Hide all objects", "Toggle all objects" and "Toggle transparency" in the main window: all bodies hidden, the shown
    /// and the hidden swapped, and single bodies drawn see-through so that what is behind them shows.
    /// </summary>
    [ViewportFact]
    public Task BodiesAreHiddenAllAtOnceSwappedAndDrawnSeeThroughOneByOne()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var (document,item,viewport)=await ToolBox(window,main);
        var host=Tree(window).OfType<OcctViewportHost>().Single(h=>h.IsVisible);var pane=Tree(window).OfType<ViewportPane>().First();var review=document.Review;
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        static string? Id(DependencyObject element)=>System.Windows.Automation.AutomationProperties.GetAutomationId(element);
        // A small red block stands behind the big one, seen from the front.
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(15,60,5)),"Behind"));
        await Until(()=>viewport.VisibleBodyCount==2);
        var behind=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Behind").Id;
        SelectionTarget Target(BodyId body)=>document.Scene.Items.Where(i=>i.BodyId==body).Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)).Single();
        main.SetViewCommand.Execute("Front");await Still();document.FitView();await Still();
        var menu=pane.ReviewMenu;menu.DataContext=review;await HiddenDesktop.Settle(30);
        MenuItem Entry(string id)=>menu.Items.OfType<MenuItem>().Single(m=>Id(m)==id);
        Assert.Equal(new object[]{"全部隐藏","显示和隐藏互换","切换透明","全部恢复不透明"},
            new[]{"ViewportHideAll","ViewportInvertVisibility","ViewportSeeThrough","ViewportClearSeeThrough"}.Select(id=>Entry(id).Header));

        // See-through: nothing selected, nothing to toggle. The big block selected and toggled: the point where the small one stands
        // behind it changes its colour, and the big block is still there (the point is not the background's).
        Assert.False(Entry("ViewportSeeThrough").Command.CanExecute(null));Assert.False(Entry("ViewportClearSeeThrough").Command.CanExecute(null));
        var through=viewport.WorldToScreen(new(20,0,10));await Move(host,3,3);
        var solid=Picture(host);
        document.Selection.Replace([Target(item.BodyId)]);await HiddenDesktop.Settle(200);
        Assert.True(Entry("ViewportSeeThrough").Command.CanExecute(null));
        Entry("ViewportSeeThrough").Command.Execute(null);await HiddenDesktop.Settle(200);
        Assert.True(review.HasSeeThrough);Assert.Equal(item.BodyId,Assert.Single(viewport.SeeThroughBodies).Body);
        // Still selected and with its gizmo: the presentation made anew took the selection and the handles with it.
        Assert.Equal(item.BodyId,Assert.Single(document.Selection.Items).BodyId);Assert.NotNull(viewport.OccurrenceGizmoState);
        document.Selection.Replace([]);await HiddenDesktop.Settle(200);await Move(host,3,3);
        var seen=Picture(host);
        Assert.True(Brightness(seen,through)!=Brightness(solid,through),"The see-through block looks as the solid one did.");
        Assert.Equal(2,viewport.VisibleBodyCount);
        // The other displays and back: it is see-through again in the shaded one.
        main.SetDisplayCommand.Execute("Wireframe");await HiddenDesktop.Settle(150);main.SetDisplayCommand.Execute("Shaded");await HiddenDesktop.Settle(200);await Move(host,3,3);
        Assert.Equal(0,Different(seen.Pixels,Picture(host).Pixels));
        main.SetDisplayCommand.Execute("HiddenLine");await HiddenDesktop.Settle(150);main.SetDisplayCommand.Execute("Shaded");await HiddenDesktop.Settle(200);await Move(host,3,3);
        Assert.Equal(0,Different(seen.Pixels,Picture(host).Pixels));
        // Toggled again while selected it is solid; "make all solid" does the same for every body at once.
        document.Selection.Replace([Target(item.BodyId)]);await HiddenDesktop.Settle(150);
        Entry("ViewportSeeThrough").Command.Execute(null);await HiddenDesktop.Settle(200);Assert.False(review.HasSeeThrough);Assert.Empty(viewport.SeeThroughBodies);
        document.Selection.Replace([Target(item.BodyId),Target(behind)]);await HiddenDesktop.Settle(150);
        Entry("ViewportSeeThrough").Command.Execute(null);await HiddenDesktop.Settle(200);Assert.Equal(2,viewport.SeeThroughBodies.Count);
        Assert.True(Entry("ViewportClearSeeThrough").Command.CanExecute(null));
        Entry("ViewportClearSeeThrough").Command.Execute(null);await HiddenDesktop.Settle(200);Assert.Empty(viewport.SeeThroughBodies);
        document.Selection.Replace([]);await HiddenDesktop.Settle(200);await Move(host,3,3);
        Assert.Equal(0,Different(solid.Pixels,Picture(host).Pixels));

        // Hide all, then swap: everything is back. Hide one and swap: only that one is shown.
        Entry("ViewportHideAll").Command.Execute(null);await Until(()=>viewport.VisibleBodyCount==0,()=>"Hide all left a body shown.");
        Assert.False(Entry("ViewportHideAll").Command.CanExecute(null));Assert.True(review.IsFiltered);
        Entry("ViewportInvertVisibility").Command.Execute(null);await Until(()=>viewport.VisibleBodyCount==2,()=>"Swapping did not show the hidden bodies.");
        document.Selection.Replace([Target(behind)]);await HiddenDesktop.Settle(150);
        review.HideCommand.Execute(null);await Until(()=>viewport.VisibleBodyCount==1);
        Entry("ViewportInvertVisibility").Command.Execute(null);await Until(()=>viewport.VisibleBodyCount==1,()=>"Swapping changed the number of bodies shown.");
        Assert.Equal(behind,Assert.Single(review.Filter(document.Scene).Items).BodyId);
        // "Select all" and "Invert" select what the views show, not what they hide.
        document.Selection.Replace([]);main.SelectAllCommand.Execute(null);
        Assert.Equal(behind,Assert.Single(document.Selection.Items).BodyId);
        main.InvertSelectionCommand.Execute(null);Assert.Empty(document.Selection.Items);
        review.ShowAllCommand.Execute(null);await Until(()=>viewport.VisibleBodyCount==2);
        main.SelectAllCommand.Execute(null);Assert.Equal(2,document.Selection.Items.Length);
    });

    [ViewportFact]
    public Task ExplodeTrailsRenderInTheViewportAndClearWhenCollapsed()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var (document,_,viewport)=await ToolBox(window,main);
        var part=document.Session.Snapshot.Bodies.Values.Single().PartId;
        await document.Session.ExecuteAsync(new EditDocumentCommand("Second instance",s=>
        {
            var root=(AssemblyDefinition)s.Definitions[s.RootAssemblyId];
            return s with{Definitions=s.Definitions.SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),part,"Second",RigidTransform3d.Translate(80,0,0)))})};
        }));
        await Until(()=>viewport.VisibleBodyCount==2);
        Assert.Equal(0,viewport.ExplodeTrailCount);
        document.ExplodeFactor=1;
        await Until(()=>viewport.ExplodeTrailCount==2,()=>"Explode trails were not drawn.");
        document.ExplodeFactor=0;
        await Until(()=>viewport.ExplodeTrailCount==0,()=>"Explode trails did not clear.");
    });
}
