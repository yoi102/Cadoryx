using System.Windows.Controls;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.Rendering.Occt;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05, from the candidates left after the look at Blender: selecting with a lasso (a free outline; what lies wholly
/// inside is selected) and with a circle (what it is dragged over is selected, with Ctrl taken out; the wheel sizes it).
/// The real main window and viewport; the mouse is window messages where no modifier key is needed.
/// </summary>
public sealed partial class EditorWindowTests
{
    // A stroke with the left button through the given pixels.
    private static async Task Stroke(OcctViewportHost host,params (int X,int Y)[] points)
    {
        await Move(host,points[0].X,points[0].Y);SendMessageW(host.Handle,0x201,1,At(points[0].X,points[0].Y));await HiddenDesktop.Settle(20);
        foreach(var point in points.Skip(1)){SendMessageW(host.Handle,0x200,1,At(point.X,point.Y));await HiddenDesktop.Settle(10);}
        SendMessageW(host.Handle,0x202,0,At(points[^1].X,points[^1].Y));await HiddenDesktop.Settle(60);
    }
    // An outline around a rectangle of pixels, with points along its sides as a hand would draw it.
    private static (int X,int Y)[] Around((int Left,int Top,int Right,int Bottom) box)
    {
        var points=new List<(int X,int Y)>();
        void Side((int X,int Y) from,(int X,int Y) to){for(int step=0;step<6;step++)points.Add((from.X+(to.X-from.X)*step/6,from.Y+(to.Y-from.Y)*step/6));}
        Side((box.Left,box.Top),(box.Right,box.Top));Side((box.Right,box.Top),(box.Right,box.Bottom));
        Side((box.Right,box.Bottom),(box.Left,box.Bottom));Side((box.Left,box.Bottom),(box.Left,box.Top));
        return [..points];
    }

    [ViewportFact]
    public Task TheLassoSelectsWhatLiesInsideItAndTheCircleWhatItIsDraggedOver()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;
        var pane=Tree(window).OfType<ViewportPane>().First();
        // Three bodies seen from above: the block in the middle, a small one to its right and one above it on the screen.
        var right=new BoxRecipe(10,10,10,RigidTransform3d.Translate(90,10,0));var above=new BoxRecipe(10,10,10,RigidTransform3d.Translate(15,80,0));
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        await document.Session.ExecuteAsync(new AddBodyCommand(right,"Right"));
        await document.Session.ExecuteAsync(new AddBodyCommand(above,"Above"));
        await Until(()=>viewport.VisibleBodyCount==3);
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(40);}
        main.SetViewCommand.Execute("Top");await Still();document.FitView();await Still();
        var (w,h)=Size(host);
        string[] Selected()=>[..document.Selection.Items.Select(i=>document.Session.Snapshot.Bodies[i.BodyId].Name).Order()];
        // The pixels a box of the model covers, from its eight corners.
        (int Left,int Top,int Right,int Bottom) Pixels(BoxRecipe box,int margin)
        {
            var corners=from x in new[]{0,box.X} from y in new[]{0,box.Y} from z in new[]{0,box.Z} select viewport.WorldToScreen(box.Placement.Apply(new Vector3d(x,y,z)));
            var all=corners.ToArray();
            return(all.Min(p=>p.X)-margin,all.Min(p=>p.Y)-margin,all.Max(p=>p.X)+margin,all.Max(p=>p.Y)+margin);
        }
        var blockPixels=Pixels(Block,0);var rightPixels=Pixels(right,0);var abovePixels=Pixels(above,0);
        // The picture is as the test takes it to be: the small bodies are right of and above the block, clear of it, inside the view.
        Assert.True(rightPixels.Left>blockPixels.Right+30&&abovePixels.Bottom<blockPixels.Top-30,$"block {blockPixels}, right {rightPixels}, above {abovePixels}");
        Assert.True(abovePixels.Top>30&&rightPixels.Right<w-30,$"view {w}x{h}, right {rightPixels}, above {abovePixels}");
        Assert.Empty(Selected());

        // L arms the lasso: the document says so, the view is armed, the ribbon's switch is down and the status bar tells what to do.
        pane.Shortcut(new(0x4C,0));await HiddenDesktop.Settle(80);
        Assert.Equal(CadSelectionShape.Lasso,document.SelectionShape);Assert.Equal(CadSelectionShape.Lasso,viewport.PendingSelectionShape);
        Assert.Equal(Strings.LassoSelectStatus,main.StatusText);
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();
        CheckBox Toggle(string id)=>Logical(ribbon).OfType<CheckBox>().Single(c=>System.Windows.Automation.AutomationProperties.GetAutomationId(c)==id);
        Assert.True(Toggle("LassoSelectToggle").IsChecked);Assert.False(Toggle("CircleSelectToggle").IsChecked);
        Assert.Contains(main.InputHints,hint=>hint.Action==Strings.HintLassoSelect);

        // A click is not an outline: nothing is selected and the lasso stays armed.
        await Click(host,abovePixels.Left-40,abovePixels.Top-20);
        Assert.Equal(CadSelectionShape.Lasso,document.SelectionShape);Assert.Empty(Selected());

        // Drawn around the body at the top of the screen: that body and no other. (An outline taken upside down would lie off the
        // screen and select nothing.) Then the lasso is over, and its outline is gone.
        await Stroke(host,Around(Pixels(above,14)));
        Assert.Equal(new[]{"Above"},Selected());
        Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.Equal(CadSelectionShape.None,viewport.PendingSelectionShape);
        Assert.False(viewport.HasSelectionRectangle);Assert.False(Toggle("LassoSelectToggle").IsChecked);

        // An outline that takes in only a part of the block does not select it; with Shift what it surrounds joins the selection.
        main.SelectWithShapeCommand.Execute("Lasso");await HiddenDesktop.Settle(50);
        var half=(blockPixels.Left-14,blockPixels.Top-14,(blockPixels.Left+blockPixels.Right)/2,blockPixels.Bottom+14);
        var outline=Around(half);
        viewport.PointerPressed(0,outline[0].X,outline[0].Y,1);
        foreach(var point in outline.Skip(1))viewport.PointerMoved(point.X,point.Y,1,1);
        // While it is drawn the outline shows.
        Assert.True(viewport.HasSelectionRectangle);
        viewport.PointerReleased(0,outline[^1].X,outline[^1].Y,1);await HiddenDesktop.Settle(60);
        Assert.Equal(new[]{"Above"},Selected());Assert.Equal(CadSelectionShape.None,document.SelectionShape);
        main.SelectWithShapeCommand.Execute("Lasso");await HiddenDesktop.Settle(50);
        outline=Around(Pixels(Block,14));
        viewport.PointerPressed(0,outline[0].X,outline[0].Y,1);
        foreach(var point in outline.Skip(1))viewport.PointerMoved(point.X,point.Y,1,1);
        viewport.PointerReleased(0,outline[^1].X,outline[^1].Y,1);await HiddenDesktop.Settle(60);
        Assert.Equal(new[]{"Above","Block"},Selected());

        // Without a key the lasso replaces the selection; Esc ends an armed lasso and leaves the selection alone.
        main.SelectWithShapeCommand.Execute("Lasso");await HiddenDesktop.Settle(50);
        await Stroke(host,Around(Pixels(right,14)));
        Assert.Equal(new[]{"Right"},Selected());
        main.SelectWithShapeCommand.Execute("Lasso");await HiddenDesktop.Settle(50);Assert.Equal(CadSelectionShape.Lasso,document.SelectionShape);
        pane.Shortcut(new(27,0));await HiddenDesktop.Settle(50);
        Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.Equal(CadSelectionShape.None,viewport.PendingSelectionShape);
        Assert.Equal(Strings.ShapeSelectEnded,main.StatusText);Assert.Equal(new[]{"Right"},Selected());

        // C arms the circle, which follows the mouse; the wheel alone sizes it and does not zoom, with Ctrl it zooms as ever.
        pane.Shortcut(new(0x43,0));await HiddenDesktop.Settle(80);
        Assert.Equal(CadSelectionShape.Circle,document.SelectionShape);Assert.Equal(Strings.CircleSelectStatus,main.StatusText);
        Assert.True(Toggle("CircleSelectToggle").IsChecked);
        Assert.Contains(main.InputHints,hint=>hint.Action==Strings.HintCircleSize);Assert.DoesNotContain(main.InputHints,hint=>hint.Keys==Strings.HintWheel&&hint.Action==Strings.HintZoom);
        int emptyX=(blockPixels.Right+rightPixels.Left)/2,emptyY=abovePixels.Top;
        await Move(host,emptyX,emptyY);Assert.True(viewport.HasSelectionRectangle);
        int radius=viewport.SelectionCircleRadius;double scale=viewport.CaptureCamera().Scale;
        viewport.MouseWheel(120,emptyX,emptyY,0);Assert.True(viewport.SelectionCircleRadius>radius);Assert.Equal(scale,viewport.CaptureCamera().Scale);
        viewport.MouseWheel(-120,emptyX,emptyY,0);viewport.MouseWheel(-120,emptyX,emptyY,0);Assert.True(viewport.SelectionCircleRadius<radius);
        for(int notch=0;notch<60;notch++)viewport.MouseWheel(-120,emptyX,emptyY,0);
        Assert.Equal(OcctViewport.MinSelectionCircleRadius,viewport.SelectionCircleRadius);
        for(int notch=0;notch<60;notch++)viewport.MouseWheel(120,emptyX,emptyY,0);
        Assert.Equal(OcctViewport.MaxSelectionCircleRadius,viewport.SelectionCircleRadius);
        while(viewport.SelectionCircleRadius>18)viewport.MouseWheel(-120,emptyX,emptyY,0);
        Assert.Equal(scale,viewport.CaptureCamera().Scale);
        viewport.MouseWheel(120,emptyX,emptyY,2);Assert.NotEqual(scale,viewport.CaptureCamera().Scale);
        document.FitView();await Still();
        blockPixels=Pixels(Block,0);rightPixels=Pixels(right,0);abovePixels=Pixels(above,0);

        // Dragged from the empty left over the block's edge: the block joins what was selected, at once, before the button is up.
        int midY=(blockPixels.Top+blockPixels.Bottom)/2;
        await Move(host,blockPixels.Left-60,midY);SendMessageW(host.Handle,0x201,1,At(blockPixels.Left-60,midY));await HiddenDesktop.Settle(20);
        Assert.Equal(new[]{"Right"},Selected());
        for(int x=blockPixels.Left-50;x<=blockPixels.Left+10;x+=10){SendMessageW(host.Handle,0x200,1,At(x,midY));await HiddenDesktop.Settle(15);}
        Assert.Equal(new[]{"Block","Right"},Selected());
        SendMessageW(host.Handle,0x202,0,At(blockPixels.Left+10,midY));await HiddenDesktop.Settle(60);
        Assert.Equal(new[]{"Block","Right"},Selected());
        // One stroke over two bodies takes both: the selection changing under the stroke does not end the stroke.
        document.Selection.Replace([]);await HiddenDesktop.Settle(80);Assert.Empty(Selected());
        await Move(host,blockPixels.Left-60,midY);SendMessageW(host.Handle,0x201,1,At(blockPixels.Left-60,midY));await HiddenDesktop.Settle(20);
        for(int x=blockPixels.Left-50;x<=rightPixels.Right+30;x+=10){SendMessageW(host.Handle,0x200,1,At(x,midY));await HiddenDesktop.Settle(10);}
        SendMessageW(host.Handle,0x202,0,At(rightPixels.Right+30,midY));await HiddenDesktop.Settle(60);
        Assert.True(rightPixels.Top<=midY&&midY<=rightPixels.Bottom,$"the small body is not on the stroke's line: {rightPixels}, y {midY}");
        Assert.Equal(new[]{"Block","Right"},Selected());
        // The circle stays armed after a stroke, and shows again where the mouse goes next.
        Assert.Equal(CadSelectionShape.Circle,document.SelectionShape);Assert.Equal(CadSelectionShape.Circle,viewport.PendingSelectionShape);
        await Move(host,blockPixels.Left-40,midY-30);Assert.True(viewport.HasSelectionRectangle);

        // With Ctrl what it is dragged over leaves the selection.
        int rightY=(rightPixels.Top+rightPixels.Bottom)/2,rightX=(rightPixels.Left+rightPixels.Right)/2;
        viewport.PointerMoved(rightPixels.Right+50,rightY,0,2);
        viewport.PointerPressed(0,rightPixels.Right+50,rightY,2);
        for(int x=rightPixels.Right+40;x>=rightX;x-=10)viewport.PointerMoved(x,rightY,1,2);
        viewport.PointerReleased(0,rightX,rightY,2);await HiddenDesktop.Settle(60);
        Assert.Equal(new[]{"Block"},Selected());

        // Enter ends the circle; its outline goes, the selection stays, and the wheel zooms again.
        pane.Shortcut(new(0x0D,0));await HiddenDesktop.Settle(60);
        Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.False(viewport.HasSelectionRectangle);Assert.Equal(new[]{"Block"},Selected());
        Assert.False(Toggle("CircleSelectToggle").IsChecked);
        scale=viewport.CaptureCamera().Scale;viewport.MouseWheel(120,emptyX,emptyY,0);Assert.NotEqual(scale,viewport.CaptureCamera().Scale);
        document.FitView();await Still();

        // One outline at a time, and none with the zoom window: each takes the other's place.
        main.SelectWithShapeCommand.Execute("Circle");Assert.Equal(CadSelectionShape.Circle,document.SelectionShape);
        main.SelectWithShapeCommand.Execute("Lasso");Assert.Equal(CadSelectionShape.Lasso,document.SelectionShape);Assert.Equal(CadSelectionShape.Lasso,viewport.PendingSelectionShape);
        main.ZoomWindowCommand.Execute(null);
        Assert.True(document.IsZoomWindowPending);Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.Equal(CadSelectionShape.None,viewport.PendingSelectionShape);
        main.SelectWithShapeCommand.Execute("Circle");
        Assert.False(document.IsZoomWindowPending);Assert.False(viewport.IsZoomWindowPending);Assert.Equal(CadSelectionShape.Circle,viewport.PendingSelectionShape);

        // A tool that draws in the view takes the left button: the circle ends, and no outline can be armed while it draws.
        await main.StartToolCommand.ExecuteAsync("Box");await HiddenDesktop.Settle(200);
        Assert.True(document.IsViewportConstructing);Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.Equal(CadSelectionShape.None,viewport.PendingSelectionShape);
        main.SelectWithShapeCommand.Execute("Lasso");
        Assert.Equal(CadSelectionShape.None,document.SelectionShape);Assert.Equal(Strings.ShapeSelectUnavailable,main.StatusText);
        document.CancelCommand.Execute(null);await HiddenDesktop.Settle(100);
        Assert.Equal(new[]{"Block"},Selected());
    });
}
