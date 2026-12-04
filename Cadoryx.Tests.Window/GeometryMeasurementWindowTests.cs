using System.Windows;
using System.Windows.Controls;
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
/// 2026-12-04, third batch: measuring an edge or a face with one click, in the real viewport. A block of 40 × 30 × 20 mm and a
/// cylinder of radius 8 mm and height 30 mm beside it; the clicks are window messages at the screen points of known model points.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static readonly CylinderRecipe Post=new(8,30,RigidTransform3d.Translate(70,15,0));
    // A point of the cylinder's side that faces the axonometric view (which looks from +X, −Y and above).
    private static Vector3d PostSide(double z)=>new(70+8*Math.Cos(-Math.PI/4),15+8*Math.Sin(-Math.PI/4),z);

    [ViewportFact]
    public Task AClickOnAnEdgeOrAFaceMeasuresItsLengthOrAreaAndRadius()=>desktop.Run(async ()=>
    {
        Assert.True(SoftwareOpenGl.Load());
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Sizes"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await session.ExecuteAsync(new AddBodyCommand(Post,"Post"));
        var host=new OcctViewportHost(session.Assets);Exception? error=null;host.Error+=(_,e)=>error??=e;
        var window=new Window{Width=900,Height=650,Content=host,ShowActivated=false};window.Show();
        try
        {
            await Ready(window,host);var viewport=host.Viewport!;
            viewport.SetScene(CadScene.FromDocument(session.Snapshot));viewport.FitAll();viewport.Redraw();await HiddenDesktop.Settle(50);
            var measured=new List<ViewportGeometryMeasurement>();var rejected=new List<string>();var points=new List<ViewportMeasurementPick>();
            viewport.MeasurementGeometryPicked+=(_,m)=>measured.Add(m);viewport.MeasurementPointRejected+=(_,why)=>rejected.Add(why);
            viewport.MeasurementPointPicked+=(_,p)=>points.Add(p);
            viewport.SetReviewInteraction(false,true);viewport.SetPointMeasurementMode(ViewportMeasurementMode.Geometry);viewport.Redraw();await HiddenDesktop.Settle(50);
            async Task<ViewportGeometryMeasurement> Pick(Vector3d at)
            {
                var pixel=viewport.WorldToScreen(at);measured.Clear();rejected.Clear();await Click(host,pixel.X,pixel.Y);
                Assert.True(rejected.Count==0,$"The click at {at} was refused: {string.Join(", ",rejected)}.");
                return Assert.Single(measured);
            }

            // Faces: the block's top is flat, 40 × 30 mm; the post's side is a cylinder of radius 8 mm, 30 mm high; its top a disc.
            var top=await Pick(new(20,15,20));
            Assert.Equal((MeasuredShapeKind.Plane,false),(top.Kind,top.IsEdge));Assert.Equal(1200,top.Size,6);Assert.Null(top.Radius);
            var side=await Pick(PostSide(15));
            Assert.Equal((MeasuredShapeKind.Cylinder,false),(side.Kind,side.IsEdge));Assert.Equal(8,side.Radius!.Value,9);Assert.Equal(2*Math.PI*8*30,side.Size,6);
            var disc=await Pick(new(70,15,30));
            Assert.Equal(MeasuredShapeKind.Plane,disc.Kind);Assert.Equal(Math.PI*64,disc.Size,6);

            // Edges win over the faces they bound: the block's front top edge is 40 mm, its near vertical one 20 mm; the post's top
            // rim is a whole circle of radius 8 mm.
            var front=await Pick(new(20,0,20));
            Assert.Equal((MeasuredShapeKind.Line,true),(front.Kind,front.IsEdge));Assert.Equal(40,front.Size,9);
            var upright=await Pick(new(40,0,10));Assert.Equal(MeasuredShapeKind.Line,upright.Kind);Assert.Equal(20,upright.Size,9);
            var rim=await Pick(PostSide(30));
            Assert.Equal((MeasuredShapeKind.Circle,true),(rim.Kind,rim.IsEdge));Assert.Equal(8,rim.Radius!.Value,9);
            Assert.Equal(2*Math.PI*8,rim.Size,6);Assert.Equal(360,rim.AngleDegrees!.Value,6);Assert.False(rim.IsArc);

            // Beside the model nothing is measured, and the mode says what to pick. No point measurement is made in this mode.
            measured.Clear();rejected.Clear();await Click(host,4,4);
            Assert.Empty(measured);Assert.Equal(new[]{"MeasurePickEdgeOrFace"},rejected);Assert.Empty(points);

            // The point measurements are not disturbed: the two-point distance still picks points, on faces.
            viewport.SetPointMeasurementMode(ViewportMeasurementMode.Distance);viewport.Redraw();await HiddenDesktop.Settle(50);
            var onTop=viewport.WorldToScreen(new(20,15,20));measured.Clear();await Click(host,onTop.X,onTop.Y);
            Assert.Empty(measured);Assert.Equal(20,Assert.Single(points).Point.Z,6);
            // And leaving the measurement, a click selects a body again.
            viewport.SetReviewInteraction(false,false);viewport.SetPointMeasurementMode(ViewportMeasurementMode.Body);
            IReadOnlyList<SceneItem> picked=[];viewport.SelectionChanged+=(_,items)=>picked=items;
            await Click(host,onTop.X,onTop.Y);Assert.Single(picked);
        }
        finally{host.Dispose();window.Close();}
        Assert.Null(error);
    });

    /// <summary>From the measure menu to the review panel's rows, in the main window.</summary>
    [ViewportFact]
    public Task TheMeasureMenuMeasuresAClickedEdgeOrFaceIntoTheReviewPanel()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        var host=await Ready(window);var viewport=host.Viewport!;var document=main.ActiveDocument!;var review=document.Review;
        await document.Session.ExecuteAsync(new AddBodyCommand(Block,"Block"));await document.Session.ExecuteAsync(new AddBodyCommand(Post,"Post"));
        await Until(()=>viewport.VisibleBodyCount==2);
        var pane=Tree(window).OfType<ViewportPane>().First();
        async Task Still(){await HiddenDesktop.Settle(60);await Until(()=>!pane.IsCameraAnimationActive,()=>"The camera is still moving.");await HiddenDesktop.Settle(30);}
        document.FitView();await Still();
        string Rows()=>string.Join(" | ",review.Rows.Select(row=>row.Name+" "+row.Value));

        // The measure menu on the inspect tab offers it first.
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();ribbon.InspectTab.IsSelected=true;await HiddenDesktop.Settle(80);
        var measure=Tree(ribbon).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="ViewMeasureButton");
        var entry=measure.ContextMenu!.Items.OfType<MenuItem>().First();
        Assert.Equal("Geometry",entry.CommandParameter);
        measure.ContextMenu.DataContext=main;await HiddenDesktop.Settle(30);
        Assert.Equal("边或面的尺寸",entry.Header);Assert.True(entry.Command.CanExecute(entry.CommandParameter));
        entry.Command.Execute(entry.CommandParameter);await HiddenDesktop.Settle(120);
        Assert.True(review.IsViewportMeasurement);Assert.Equal(ViewportMeasurementMode.Geometry,review.ViewportMeasurementMode);
        Assert.Equal(Strings.MeasureGeometryHint,review.MeasurementStatus);
        // The status bar says what the click does now.
        Assert.Equal(new InputHint("左键","拾取"),main.InputHints[0]);Assert.Equal(new InputHint("Esc","结束"),main.InputHints[1]);

        async Task ClickAt(Vector3d at){var pixel=viewport.WorldToScreen(at);await Click(host,pixel.X,pixel.Y);await HiddenDesktop.Settle(60);}
        await ClickAt(new(20,15,20));await Until(()=>review.Rows.Count>0,()=>review.MeasurementStatus);
        Assert.Equal("对象 平面 | 面积 1200.000 mm²",Rows());
        await ClickAt(new(20,0,20));await Until(()=>Rows().StartsWith("对象 直线边",StringComparison.Ordinal),Rows);
        Assert.Equal("对象 直线边 | 长度 40.000 mm",Rows());
        await ClickAt(PostSide(15));await Until(()=>Rows().StartsWith("对象 圆柱面",StringComparison.Ordinal),Rows);
        Assert.Equal("对象 圆柱面 | 面积 1507.964 mm² | 半径 8.000 mm | 直径 16.000 mm",Rows());
        // Measuring selects nothing in the document and edits nothing.
        Assert.Empty(document.Selection.Items);Assert.Equal(2,document.Session.Snapshot.Bodies.Count);

        // Esc ends the measurement; a click selects a body again.
        SendMessageW(host.Handle,0x100,27,0);SendMessageW(host.Handle,0x101,27,0);await HiddenDesktop.Settle(120);
        Assert.False(review.IsViewportMeasurement);Assert.Equal(new InputHint("左键","选择"),main.InputHints[0]);
        await ClickAt(new(20,15,20));await Until(()=>document.Selection.Items.Any(),()=>"The click after the measurement selected nothing.");
        Assert.Equal("Block",document.Session.Snapshot.Bodies[Assert.Single(document.Selection.Items).BodyId].Name);
    });
}
