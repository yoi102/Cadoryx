using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Lang.Strings;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-04, third batch (ODA Viewer's markups): red-line marks drawn over the real viewport with the mouse (window messages),
/// shown over the model without being picked, and kept by the document's markup in the main window.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task MarksAreDrawnWithTheMouseShownOverTheModelAndNeverPicked()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Marks"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=800,Height=600,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetViewCubeVisible(false);viewport.SetTrihedronVisible(false);
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.SetProjection(CadProjection.Front);viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            var (w,h)=Size(host);var frame=ViewMarkupFrame.Facing(viewport.CaptureCamera());
            var drawn=new List<ViewMarkupShape>();var notes=new List<Point2d>();int selections=0;
            viewport.MarkupDrawn+=(_,shape)=>drawn.Add(shape);viewport.MarkupTextRequested+=(_,at)=>notes.Add(at);viewport.SelectionChanged+=(_,_)=>selections++;
            // Where a sheet point is seen on screen.
            (int X,int Y) Seen(Point2d point)=>viewport.WorldToScreen(frame.ToWorld(point));
            bool SeenAt(Point2d point,(int X,int Y) pixel)=>Math.Abs(Seen(point).X-pixel.X)<=2&&Math.Abs(Seen(point).Y-pixel.Y)<=2;

            // The rectangle tool: a drag makes a rectangle from where it began to where it ended; while it is dragged it is shown.
            viewport.SetMarkupTool(ViewMarkupKind.Rectangle,frame);Assert.Equal(ViewMarkupKind.Rectangle,viewport.MarkupTool);
            (int X,int Y) from=(w/2-120,h/2-80),to=(w/2+100,h/2+60);
            SendMessageW(host.Handle,0x201,1,At(from.X,from.Y));await HiddenDesktop.Settle(20);
            SendMessageW(host.Handle,0x200,1,At((from.X+to.X)/2,(from.Y+to.Y)/2));await HiddenDesktop.Settle(20);
            Assert.True(viewport.MarkupCounts.Preview>0,"The rectangle being dragged is not shown.");
            SendMessageW(host.Handle,0x200,1,At(to.X,to.Y));SendMessageW(host.Handle,0x202,0,At(to.X,to.Y));await HiddenDesktop.Settle(50);
            Assert.Equal(0,viewport.MarkupCounts.Preview);
            var rectangle=Assert.Single(drawn);Assert.Equal(ViewMarkupKind.Rectangle,rectangle.Kind);
            Assert.True(SeenAt(rectangle.Points[0],from)&&SeenAt(rectangle.Points[1],to),$"The rectangle runs from {Seen(rectangle.Points[0])} to {Seen(rectangle.Points[1])}, dragged from {from} to {to}.");
            // A click is no mark, and with a tool on nothing is selected.
            await Click(host,w/2,h/2);Assert.Single(drawn);Assert.Equal(0,selections);

            // Free hand keeps the stroke; the circle and the cloud keep the two ends of the drag.
            viewport.SetMarkupTool(ViewMarkupKind.Freehand,frame);drawn.Clear();
            SendMessageW(host.Handle,0x201,1,At(100,100));
            foreach(var (x,y) in new[]{(120,110),(140,130),(170,125),(200,150)})SendMessageW(host.Handle,0x200,1,At(x,y));
            SendMessageW(host.Handle,0x202,0,At(200,150));await HiddenDesktop.Settle(50);
            var stroke=Assert.Single(drawn);Assert.Equal(ViewMarkupKind.Freehand,stroke.Kind);Assert.Equal(5,stroke.Points.Length);
            Assert.True(SeenAt(stroke.Points[0],(100,100))&&SeenAt(stroke.Points[2],(140,130))&&SeenAt(stroke.Points[4],(200,150)));
            foreach(var kind in new[]{ViewMarkupKind.Circle,ViewMarkupKind.Cloud})
            {
                viewport.SetMarkupTool(kind,frame);drawn.Clear();await Drag(host,(w/2,h/2),(w/2+70,h/2+50));
                var shape=Assert.Single(drawn);Assert.Equal(kind,shape.Kind);Assert.True(SeenAt(shape.Points[0],(w/2,h/2))&&SeenAt(shape.Points[1],(w/2+70,h/2+50)));
            }
            // The text tool asks for a note where it is clicked; a drag with it places nothing.
            viewport.SetMarkupTool(ViewMarkupKind.Text,frame);drawn.Clear();
            await Click(host,w/2+30,h/2-40);Assert.True(SeenAt(Assert.Single(notes),(w/2+30,h/2-40)));Assert.Empty(drawn);
            await Drag(host,(w/2,h/2),(w/2+70,h/2+50));Assert.Single(notes);Assert.Empty(drawn);
            // The other buttons navigate as always while a tool is on.
            var before=viewport.CaptureCamera();SendMessageW(host.Handle,0x20A,120<<16,At(w/2,h/2));await HiddenDesktop.Settle(30);
            Assert.True(viewport.CaptureCamera().Scale<before.Scale);viewport.RestoreCamera(before);

            // Shown: a line for each of four marks and one note; the rectangle's edge is red over the model.
            ViewMarkupShape[] marks=[rectangle,stroke,new(ViewMarkupKind.Circle,[new(0,0),new(6,0)]),new(ViewMarkupKind.Cloud,[new(-18,-8),new(-6,-2)]),
                new(ViewMarkupKind.Text,[new(4,6)],"注意这个孔")];
            // The pointer rests beside the model for the pictures, so that no body is highlighted under it.
            viewport.SetMarkupTool(null,null);viewport.ClearSelection();await Move(host,3,3);viewport.Redraw();await HiddenDesktop.Settle(50);
            var view=viewport.CaptureCamera();var plain=Picture(host);
            viewport.SetMarkups(frame,marks);await HiddenDesktop.Settle(80);
            Assert.Equal((4,1,0),viewport.MarkupCounts);
            // The note reached the viewer as its five characters (read as single bytes it would be fifteen and show as nonsense).
            Assert.Equal(new[]{5},viewport.MarkupTextLengths);
            // The marks are what changed in the picture, and they are red (a thin line may share its pixels with what is behind it).
            var picture=Picture(host);
            bool Marked(int index)=>picture.Pixels[index]!=plain.Pixels[index]&&Rgb(picture.Pixels[index]) is var (r,g,b)&&r>100&&r-g>50&&r-b>40;
            int red=Enumerable.Range(0,picture.Pixels.Length).Count(Marked);
            Assert.True(red>600,$"{red} pixels turned red.");
            var edge=(X:(from.X+to.X)/2,Y:from.Y);
            Assert.Contains(Enumerable.Range(-2,5).SelectMany(dy=>Enumerable.Range(-2,5).Select(dx=>(edge.Y+dy)*picture.Width+edge.X+dx)),Marked);
            if(Environment.GetEnvironmentVariable("CADORYX_VIEW_SCREENSHOTS") is {Length:>0} folder)viewport.SaveScreenshot(Path.Combine(folder,"markups.png"));
            // A click on a mark's line over the body selects the body behind it: the marks are never picked.
            IReadOnlyList<SceneItem> picked=[];viewport.SelectionChanged+=(_,items)=>picked=items;
            var circleTop=Seen(new(0,6));await Click(host,circleTop.X,circleTop.Y);Assert.Single(picked);
            // Seen from another side the marks stay on their sheet in the model.
            viewport.SetProjection(CadProjection.Top);viewport.Redraw();await HiddenDesktop.Settle(50);
            var sideways=Seen(rectangle.Points[0]);var along=Seen(rectangle.Points[1]);Assert.True(Math.Abs(sideways.Y-along.Y)<=2,"From above the sheet is not seen edge on.");
            // Taken away, nothing is left of them.
            viewport.SetMarkups(null,[]);Assert.Equal((0,0,0),viewport.MarkupCounts);
            viewport.ClearSelection();viewport.RestoreCamera(view);await Move(host,3,3);viewport.Redraw();await HiddenDesktop.Settle(50);
            int left=Different(plain.Pixels,Picture(host).Pixels);
            Assert.True(left<plain.Pixels.Length/500,$"{left} pixels differ from the picture before the marks.");
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>The markup group of the inspect tab in the main window: tools, a note, remove last, the sheet's view, clear, save and load.</summary>
    [ViewportFact]
    public Task TheMarkupGroupDrawsNotesRemovesAndReloadsTheMarksOfTheDocument()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;var markup=document.Markup;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await Until(()=>viewport.VisibleBodyCount==1);
        var state=document.Session.Snapshot.StateId;
        var pane=Tree(window).OfType<ViewportPane>().First();
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        document.FitView();await Still();
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.InspectTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var click=typeof(ButtonBase).GetMethod("OnClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        ButtonBase Control(string id)=>Tree(ribbon).OfType<ButtonBase>().Single(b=>AutomationProperties.GetAutomationId(b)==id);
        async Task Press(string id){var control=Control(id);Assert.True(control.IsEnabled,id);click.Invoke(control,null);await Still();}
        bool Down(string id)=>((CheckBox)Control(id)).IsChecked==true;
        var (w,h)=Size(host);

        // The rectangle tool: its toggle stays down, the status line says what to do, the sheet faces the view, and a drag adds a mark.
        await Press("MarkupRectangle");
        Assert.Equal(ViewMarkupKind.Rectangle,markup.Tool);Assert.True(Down("MarkupRectangle"));Assert.Equal(Strings.MarkupRectangleHint,main.StatusText);
        Assert.Equal(new InputHint("左键拖动","画批注"),main.InputHints[0]);Assert.Equal(new InputHint("Esc","结束"),main.InputHints[1]);
        var made=viewport.CaptureCamera();Assert.True(((markup.Sheet!.Camera.Eye-markup.Sheet.Camera.Target).Normalized()-(made.Eye-made.Target).Normalized()).Length<1e-9);
        await Drag(host,(w/2-90,h/2-60),(w/2+90,h/2+60));await Until(()=>markup.Count==1,()=>"The drag added no mark.");
        Assert.Equal(ViewMarkupKind.Rectangle,markup.Sheet.Shapes[0].Kind);await Until(()=>viewport.MarkupCounts.Lines==1);
        // Another tool takes over: the cloud's toggle is down and the rectangle's up.
        await Press("MarkupCloud");Assert.True(Down("MarkupCloud"));Assert.False(Down("MarkupRectangle"));
        await Drag(host,(w/2-40,h/2-30),(w/2+40,h/2+30));await Until(()=>markup.Count==2);
        // A note: the text tool is clicked and the text typed (here given by the test in place of the small window).
        var ask=ViewportPane.AskMarkupText;ViewportPane.AskMarkupText=_=>"注意这个孔";
        try
        {
            await Press("MarkupText");Assert.Equal(new InputHint("左键","放置文字"),main.InputHints[0]);
            await Click(host,w/2+20,h/2-80);await Until(()=>markup.Count==3,()=>"The click placed no note.");
            Assert.Equal("注意这个孔",markup.Sheet.Shapes[2].Text);await Until(()=>viewport.MarkupCounts.Texts==1);
            // No text typed, no note.
            ViewportPane.AskMarkupText=_=>null;await Click(host,w/2+20,h/2+90);await HiddenDesktop.Settle(120);Assert.Equal(3,markup.Count);
        }
        finally{ViewportPane.AskMarkupText=ask;}
        // Esc ends the tool and keeps the marks; a click then selects the body again.
        SendMessageW(host.Handle,0x100,27,0);SendMessageW(host.Handle,0x101,27,0);await HiddenDesktop.Settle(120);
        Assert.Null(markup.Tool);Assert.False(Down("MarkupText"));Assert.Equal(3,markup.Count);Assert.Equal(new InputHint("左键","选择"),main.InputHints[0]);
        await Click(host,w/2,h/2);await Until(()=>document.Selection.Items.Any(),()=>"The click after the tool selected nothing.");
        document.Selection.Replace([]);await HiddenDesktop.Settle(50);

        // Remove last takes the note; the view turned away comes back to the sheet's view on request.
        await Press("MarkupUndoButton");Assert.Equal(2,markup.Count);await Until(()=>viewport.MarkupCounts.Texts==0);
        main.SetViewCommand.Execute("Top");await Still();
        Assert.True(((viewport.CaptureCamera().Eye-viewport.CaptureCamera().Target).Normalized()-new Vector3d(0,0,1)).Length<1e-6);
        await Press("MarkupSheetViewButton");var back=viewport.CaptureCamera();
        Assert.True(((back.Eye-back.Target).Normalized()-(made.Eye-made.Target).Normalized()).Length<1e-6,"The markup view is not the view the marks were made in.");
        Assert.Equal(markup.Sheet.Camera.Scale,back.Scale,6);

        // Saved, cleared and loaded back: the same marks are shown again. None of this touches the document.
        string file=markup.Save();
        await Press("MarkupClearButton");Assert.Equal(0,markup.Count);Assert.Null(markup.Sheet);await Until(()=>viewport.MarkupCounts==(0,0,0));
        Assert.Equal(Strings.MarkupCleared,main.StatusText);
        await Press("MarkupUndoButton");Assert.Equal(Strings.MarkupEmpty,main.StatusText);
        markup.Load(file);await Still();Assert.Equal(2,markup.Count);await Until(()=>viewport.MarkupCounts.Lines==2);
        Assert.Equal(state,document.Session.Snapshot.StateId);Assert.Single(document.Session.Snapshot.Bodies);
    });
}
