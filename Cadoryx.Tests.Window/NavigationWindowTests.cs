using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, second batch (the hand of FreeCAD and Blender): the navigation styles in the real viewport, the middle double click
/// that fits all, a drag begun with the second press of a quick double press, the keys that hide and show, the status bar's hints
/// and "Select other" for bodies that lie behind one another.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static Vector3d LineOfSight(CadCamera camera)=>(camera.Eye-camera.Target).Normalized();

    [ViewportFact]
    public Task EachNavigationStyleOrbitsPansAndZoomsWithItsOwnButtons()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Navigation"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=800,Height=600,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            // The view takes no text: no input method is attached to it, so letter and digit keys reach it while Chinese input is on.
            Assert.False(host.HasInputMethod);
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            var (w,h)=Size(host);var home=viewport.CaptureCamera();
            // A drag of a button with modifiers (1 Shift, 2 Ctrl), given to the viewport as its window gives it; what the camera did.
            CadNavigationGesture Does(int button,int modifiers,int dx=60,int dy=-40)
            {
                viewport.RestoreCamera(home);var before=viewport.CaptureCamera();int held=1<<button;
                viewport.PointerPressed(button,w/2,h/2,modifiers);
                var during=CadNavigationGesture.None;
                for(int step=1;step<=4;step++){viewport.PointerMoved(w/2+dx*step/4,h/2+dy*step/4,held,modifiers);during=viewport.ActiveNavigation;}
                viewport.PointerReleased(button,w/2+dx,h/2+dy,modifiers);
                Assert.Equal(CadNavigationGesture.None,viewport.ActiveNavigation);Assert.False(viewport.HasPointerCapture);
                var after=viewport.CaptureCamera();
                bool turned=(LineOfSight(after)-LineOfSight(before)).Length>1e-3,moved=(after.Target-before.Target).Length>1e-6,
                    scaled=Math.Abs(after.Scale-before.Scale)>1e-9*before.Scale;
                var did=turned?CadNavigationGesture.Orbit:scaled?CadNavigationGesture.Zoom:moved?CadNavigationGesture.Pan:CadNavigationGesture.None;
                // The drag did what the viewport said it was doing.
                Assert.Equal(during,did);
                return did;
            }
            const CadNavigationGesture None=CadNavigationGesture.None,Orbit=CadNavigationGesture.Orbit,Pan=CadNavigationGesture.Pan,Zoom=CadNavigationGesture.Zoom;
            foreach(var (style,expected) in new (CadNavigationStyle,(int Button,int Modifiers,CadNavigationGesture Does)[])[]
            {
                (CadNavigationStyle.Cadoryx,[(1,0,Pan),(2,0,Orbit),(1,1,Pan),(2,2,Orbit)]),
                (CadNavigationStyle.Blender,[(1,0,Orbit),(1,1,Pan),(1,2,Zoom),(2,0,None)]),
                (CadNavigationStyle.SolidWorks,[(1,0,Orbit),(1,2,Pan),(1,1,Zoom),(2,0,None)]),
                (CadNavigationStyle.FreeCad,[(1,0,Pan),(2,1,Orbit),(2,2,Zoom),(2,0,None)]),
            })
            {
                viewport.NavigationStyle=style;
                foreach(var (button,modifiers,does) in expected)
                {var did=Does(button,modifiers);Assert.True(did==does,$"{style}: button {button} with modifiers {modifiers} did {did}, not {does}.");}
            }

            // A zoom drag comes closer upwards and goes away downwards, about the point it started on.
            viewport.NavigationStyle=CadNavigationStyle.Blender;
            Does(1,2,0,-80);double closer=viewport.CaptureCamera().Scale;Assert.True(closer<home.Scale*0.6,$"Up: {home.Scale} to {closer}.");
            Does(1,2,0,80);Assert.True(viewport.CaptureCamera().Scale>home.Scale*1.6);
            // The gesture is the one of the press: a second navigation button pressed meanwhile does not change it.
            viewport.RestoreCamera(home);viewport.PointerPressed(1,w/2,h/2,0);viewport.PointerPressed(2,w/2,h/2,0);
            Assert.Equal(Orbit,viewport.ActiveNavigation);
            viewport.PointerReleased(2,w/2,h/2,0);Assert.Equal(Orbit,viewport.ActiveNavigation);
            viewport.PointerReleased(1,w/2,h/2,0);Assert.Equal(None,viewport.ActiveNavigation);
            // Losing the mouse ends it.
            viewport.PointerPressed(1,w/2,h/2,1);Assert.Equal(Pan,viewport.ActiveNavigation);viewport.CancelInput();Assert.Equal(None,viewport.ActiveNavigation);

            // The second press of a quick double press of the right button comes as a double-click message: a drag begun with it orbits.
            viewport.NavigationStyle=CadNavigationStyle.Cadoryx;viewport.RestoreCamera(home);viewport.Redraw();await HiddenDesktop.Settle(30);
            SendMessageW(host.Handle,0x204,2,At(w/2,h/2));SendMessageW(host.Handle,0x205,0,At(w/2,h/2));
            SendMessageW(host.Handle,0x206,2,At(w/2,h/2));
            for(int step=1;step<=4;step++)SendMessageW(host.Handle,0x200,2,At(w/2+15*step,h/2-10*step));
            SendMessageW(host.Handle,0x205,0,At(w/2+60,h/2-40));await HiddenDesktop.Settle(50);
            Assert.True((LineOfSight(viewport.CaptureCamera())-LineOfSight(home)).Length>1e-3,"A drag begun with the second right press did not orbit.");
            // And of the middle button: it pans; released where it was pressed it reports a double click.
            viewport.RestoreCamera(home);int doubles=0;host.MiddleDoubleClicked+=(_,_)=>doubles++;
            SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));
            SendMessageW(host.Handle,0x209,0x10,At(w/2,h/2));
            for(int step=1;step<=4;step++)SendMessageW(host.Handle,0x200,0x10,At(w/2+15*step,h/2-10*step));
            SendMessageW(host.Handle,0x208,0,At(w/2+60,h/2-40));await HiddenDesktop.Settle(50);
            Assert.True((viewport.CaptureCamera().Target-home.Target).Length>1e-6,"A drag begun with the second middle press did not pan.");
            Assert.Equal(0,doubles);
            SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));
            SendMessageW(host.Handle,0x209,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));await HiddenDesktop.Settle(50);
            Assert.Equal(1,doubles);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>Two blocks, one behind the other: the bodies under a pixel come nearest first.</summary>
    [ViewportFact]
    public Task TheBodiesUnderAPointComeNearestFirst()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Behind"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Near"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Translate(0,80,0)),"Far"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=800,Height=600,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.SetProjection(CadProjection.Front);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            // From the front (looking along +Y) the second block is straight behind the first.
            var middle=viewport.WorldToScreen(new(20,0,10));
            string Name(SceneItem item)=>session.Snapshot.Bodies[item.BodyId].Name;
            Assert.Equal(new[]{"Near","Far"},viewport.BodiesAt(middle.X,middle.Y).Select(Name));
            viewport.SetProjection(CadProjection.Back);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            middle=viewport.WorldToScreen(new(20,110,10));
            Assert.Equal(new[]{"Far","Near"},viewport.BodiesAt(middle.X,middle.Y).Select(Name));
            // Beside the model there is nothing; from above each block is alone.
            Assert.Empty(viewport.BodiesAt(3,3));
            viewport.SetProjection(CadProjection.Top);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            var top=viewport.WorldToScreen(new(20,15,20));Assert.Equal(new[]{"Near"},viewport.BodiesAt(top.X,top.Y).Select(Name));
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>In the main window: the saved navigation style, the status bar's hints, the keys that hide and show, the middle double click and "Select other".</summary>
    [ViewportFact]
    public Task TheMainWindowNavigatesInTheSavedStyleShowsItsHintsHidesWithHAndSelectsWhatLiesBehind()=>InMainWindow(settings=>
    {settings.General.CultureLcid=2052;settings.Interaction.NavigationStyle=CadoryxNavigationStyle.Blender;},async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Near_1"));
        await document.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Translate(0,80,0)),"Far_1"));
        await Until(()=>viewport.VisibleBodyCount==2);
        var pane=Tree(window).OfType<ViewportPane>().First();
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        async Task Key(int key){SendMessageW(host.Handle,0x100,key,0);SendMessageW(host.Handle,0x101,key,0);await Still();}

        // The view navigates in the saved style, and the status bar says so.
        Assert.Equal(CadNavigationStyle.Blender,viewport.NavigationStyle);
        var hints=Tree(window).OfType<ItemsControl>().Single(i=>System.Windows.Automation.AutomationProperties.GetAutomationId(i)=="InputHints");
        string Hints()=>string.Join(" | ",hints.Items.Cast<InputHint>().Select(x=>x.Keys+" "+x.Action));
        Assert.StartsWith("左键 选择 | 中键 旋转 | Shift+中键 平移 | Ctrl+中键 缩放 | 滚轮 缩放 | 右键单击 菜单",Hints());
        // The hints have their own part of the status bar: they do not cover the message or the document's controls.
        var message=(FrameworkElement)Tree(window).OfType<TextBlock>().Single(t=>t.Name=="StatusMessage");
        var status=(FrameworkElement)Tree(window).OfType<StackPanel>().Single(p=>p.Name=="DocumentStatus");
        var bar=(Visual)VisualTreeHelper.GetParent(status);
        Assert.True(Bounds(hints,bar).Left>=Bounds(message,bar).Right-0.5&&Bounds(hints,bar).Right<=Bounds(status,bar).Left+0.5,
            $"Message to {Bounds(message,bar).Right:0}, hints {Bounds(hints,bar).Left:0}..{Bounds(hints,bar).Right:0}, document from {Bounds(status,bar).Left:0}.");
        Assert.True(hints.ActualWidth>150,$"The hints have {hints.ActualWidth:0} px.");

        // A double click with the middle button fits all (the second press comes as a double-click message).
        document.FitView();await Still();double fitted=viewport.CaptureCamera().Scale;var (w,h)=Size(host);
        main.ZoomViewCommand.Execute("In");await Still();Assert.True(viewport.CaptureCamera().Scale<fitted*0.9);
        SendMessageW(host.Handle,0x207,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));
        SendMessageW(host.Handle,0x209,0x10,At(w/2,h/2));SendMessageW(host.Handle,0x208,0,At(w/2,h/2));await Still();
        Assert.Equal(fitted,viewport.CaptureCamera().Scale,6);

        // H hides the selection; Shift+H shows only the selection; Alt+H shows everything again. The hint for H is there while something is selected.
        var near=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Near_1");var far=document.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Far_1");
        SelectionTarget Target(BodyId body)=>document.Scene.Items.Where(i=>i.BodyId==body).Select(i=>new SelectionTarget(i.Path,i.BodyId,i.Geometry.Revision)).Single();
        Assert.DoesNotContain("H 隐藏",Hints());
        document.Selection.Replace([Target(near.Id)]);await HiddenDesktop.Settle(80);Assert.EndsWith("H 隐藏 | G 移动 | R 转动",Hints());
        await Key(0x48);await Until(()=>viewport.VisibleBodyCount==1,()=>"H did not hide the selected body.");
        Assert.True(pane.RunViewKey(new(0x48,4)));await Until(()=>viewport.VisibleBodyCount==2,()=>"Alt+H did not show everything.");
        document.Selection.Replace([Target(far.Id)]);await HiddenDesktop.Settle(80);
        Assert.True(pane.RunViewKey(new(0x48,1)));await Until(()=>viewport.VisibleBodyCount==1,()=>"Shift+H did not isolate the selection.");
        Assert.Equal(far.Id,Assert.Single(document.Review.Filter(document.Scene).Items).BodyId);
        Assert.True(pane.RunViewKey(new(0x48,4)));await Until(()=>viewport.VisibleBodyCount==2);
        // Ctrl+H is not one of them.
        Assert.False(pane.RunViewKey(new(0x48,2)));
        document.Selection.Replace([]);await HiddenDesktop.Settle(80);

        // "Select other": from the front the far block is behind the near one. The menu lists both, the near one first, and a click on the far one selects it.
        main.SetViewCommand.Execute("Front");await Still();document.FitView();await Still();
        var at=viewport.WorldToScreen(new(20,0,10));var dpi=VisualTreeHelper.GetDpi(host);
        var screen=host.PointToScreen(new Point(at.X/dpi.DpiScaleX,at.Y/dpi.DpiScaleY));
        var other=pane.ReviewMenu.Items.OfType<MenuItem>().Single(m=>m.Tag is "SelectOther");
        pane.FillSelectOther(other,screen);
        Assert.Equal(Visibility.Visible,other.Visibility);
        // (Each name in a text of its own: as the header itself it lost its underscore, the mark of an access key, 2026-12-16.)
        Assert.Equal(new[]{"Near_1","Far_1"},other.Items.OfType<MenuItem>().Select(i=>Assert.IsType<TextBlock>(i.Header).Text));
        Assert.All(other.Items.OfType<MenuItem>(),i=>Assert.False(i.IsChecked));
        other.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await HiddenDesktop.Settle(80);
        Assert.Equal(far.Id,Assert.Single(document.Selection.Items).BodyId);
        // Filled again, the selected one is checked.
        pane.FillSelectOther(other,screen);
        Assert.Equal(new[]{false,true},other.Items.OfType<MenuItem>().Select(i=>i.IsChecked));
        // The check marks toggle (2026-12-14: a click replaced the selection): the near one joins it, the far one leaves it again.
        other.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await HiddenDesktop.Settle(80);
        Assert.Equal(2,document.Selection.Items.Length);
        pane.FillSelectOther(other,screen);
        other.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await HiddenDesktop.Settle(80);
        Assert.NotEqual(far.Id,Assert.Single(document.Selection.Items).BodyId);
        document.Selection.Replace([Target(far.Id)]);await HiddenDesktop.Settle(80);
        // Where one body is alone, or beside the model, the entry is not shown.
        var beside=host.PointToScreen(new Point(3,3));pane.FillSelectOther(other,beside);
        Assert.Equal(Visibility.Collapsed,other.Visibility);Assert.Empty(other.Items);
        // While the view picks points for a tool a click means something else: not offered.
        document.StartTool("Box");await HiddenDesktop.Settle(50);pane.FillSelectOther(other,screen);Assert.Equal(Visibility.Collapsed,other.Visibility);
        document.CancelViewportConstruction();await HiddenDesktop.Settle(50);
    });
}
