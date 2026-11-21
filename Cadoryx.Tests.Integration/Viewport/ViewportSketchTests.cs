using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>Lines clicked on the work plane in the viewport become a sketch.</summary>
public sealed class ViewportSketchTests
{
    [Fact]
    public async Task ClicksOnTheWorkPlaneChainLinesAndClosingKeepsOneOutline()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch();
            Assert.True(vm.IsViewportSketching);Assert.True(vm.IsViewportConstructing);
            // A pointer move only shows where the next line would go.
            Assert.Single(vm.ViewportSketchPointer(new(5,5,0),click:false));Assert.Empty(vm.ViewportSketchPoints);
            foreach(var p in new Vector3d[]{new(0,0,0),new(30,0,0),new(30,20,0),new(30,20,0)})vm.ViewportSketchPointer(p,click:true);
            Assert.Equal(3,vm.ViewportSketchPoints.Count); // The repeated click (a double-click) adds nothing.
            vm.ViewportSketchPointer(new(0,0,0),click:true); // Back on the first point: closed.
            Assert.True(await vm.FinishViewportSketchAsync());
            Assert.False(vm.IsViewportSketching);Assert.Empty(vm.ViewportSketchPoints);
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(part,sketch.PartId);Assert.Equal(3,sketch.Lines.Length);Assert.Equal(3,sketch.Points.Length);
            Assert.Equal(new[]{0.0,30.0},sketch.Points.Select(p=>p.Position.X).Distinct().Order());

            // Esc drops an unfinished outline; a single point is not a line.
            vm.StartViewportSketch();vm.ViewportSketchPointer(new(1,1,0),true);vm.CancelViewportSketch();
            Assert.False(vm.IsViewportSketching);Assert.Single(session.Snapshot.Sketches);
            vm.StartViewportSketch();vm.ViewportSketchPointer(new(1,1,0),true);
            Assert.False(await vm.FinishViewportSketchAsync());Assert.Single(session.Snapshot.Sketches);
            // One undo removes the sketch.
            await session.UndoAsync();Assert.Empty(session.Snapshot.Sketches);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task ArcsJoinTheLineChainAndCirclesAndRectanglesStandAlone()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            // A slot outline: a line, a half circle, a line back and a half circle closing on the first point.
            vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(new(0,0,0),true);vm.ViewportSketchPointer(new(20,0,0),true);
            vm.StartViewportSketch("Arc");Assert.Equal(ViewportSketchShape.Arc,vm.ViewportSketchShape);Assert.True(vm.IsViewportSketching);
            vm.ViewportSketchPointer(new(20,10,0),true);
            // Three points on a line make no arc; the arc waits for a point off the line.
            vm.ViewportSketchPointer(new(20,5,0),true);Assert.Equal(2,vm.ViewportSketchPoints.Count);
            // While the arc is open, the preview bends through the pointer.
            var preview=vm.ViewportSketchPointer(new(25,5,0),false);Assert.True(preview[^1].Count>10);
            vm.ViewportSketchPointer(new(25,5,0),true);Assert.Equal(3,vm.ViewportSketchPoints.Count);
            vm.StartViewportSketch("Line");vm.ViewportSketchPointer(new(0,10,0),true);
            vm.StartViewportSketch("Arc");vm.ViewportSketchPointer(new(0,0,0),true);vm.ViewportSketchPointer(new(-5,5,0),true);
            Assert.Empty(vm.ViewportSketchPoints); // Closed.

            vm.StartViewportSketch("Circle");vm.ViewportSketchPointer(new(50,0,0),true);vm.ViewportSketchPointer(new(50,0,0),true);
            vm.ViewportSketchPointer(new(53,4,0),true);
            vm.StartViewportSketch("Rectangle");vm.ViewportSketchPointer(new(60,0,0),true);vm.ViewportSketchPointer(new(70,8,0),true);
            Assert.Equal(3,vm.ViewportSketchItemCount);
            // Every item shows, with the pointer last.
            Assert.Equal(4,vm.ViewportSketchPointer(new(80,0,0),false).Count);

            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(2+4,sketch.Lines.Length);Assert.Equal(2,sketch.Arcs.Length);
            var circle=Assert.Single(sketch.Circles);Assert.Equal(5,circle.Radius,9);
            // The slot is one closed chain: its four curves share four end points.
            var slotIds=sketch.Lines.Take(2).SelectMany(l=>new[]{l.Start,l.End}).Concat(sketch.Arcs.SelectMany(a=>new[]{a.Start,a.End})).Distinct();
            Assert.Equal(4,slotIds.Count());
            var arc=sketch.Arcs[0];var middle=sketch.Points.Single(p=>p.Id==arc.Middle).Position;
            Assert.Equal(25,middle.X,9);Assert.Equal(5,middle.Y,9);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task AnArcAndOneLineBackToTheStartCloseADShape()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch("Arc");
            vm.ViewportSketchPointer(new(0,0,0),true);vm.ViewportSketchPointer(new(20,0,0),true);vm.ViewportSketchPointer(new(10,10,0),true);
            vm.StartViewportSketch("Line");vm.ViewportSketchPointer(new(0,0,0),true);
            Assert.Empty(vm.ViewportSketchPoints); // Closed on the start point.
            // A lone start point left by switching to a circle is dropped, not kept on screen.
            vm.ViewportSketchPointer(new(40,0,0),true);vm.StartViewportSketch("Circle");
            Assert.Single(vm.ViewportSketchPointer(new(50,50,0),false),line=>line.Count==1);
            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            var arc=Assert.Single(sketch.Arcs);var line=Assert.Single(sketch.Lines);
            Assert.True(new[]{arc.Start,arc.End}.ToHashSet().SetEquals(new[]{line.Start,line.End}));
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task SplinesContinueTheChainEllipsesStandAloneAndStraightLinesKeepTheirRelation()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            // A spline with too few control points is dropped (with a message) when another shape is chosen.
            vm.StartViewportSketch("Spline");
            vm.ViewportSketchPointer(new(100,0,0),true);vm.ViewportSketchPointer(new(110,5,0),true);vm.ViewportSketchPointer(new(120,0,0),true);
            vm.StartViewportSketch("Line");
            Assert.Equal(Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("ViewportSketchSplineTooShort",Cadoryx.Lang.Strings.Strings.Culture),vm.ToolStatus);
            Assert.Equal(0,vm.ViewportSketchItemCount);
            // Nearly horizontal, then nearly vertical: both snap straight.
            vm.ViewportSketchPointer(new(0,0,0),true);vm.ViewportSketchPointer(new(20,0.5,0),true);vm.ViewportSketchPointer(new(20.5,15,0),true);
            Assert.Equal(new Vector3d(20,15,0),vm.ViewportSketchPoints[^1]);
            // A spline on from there, closing on the first point.
            vm.StartViewportSketch("Spline");
            vm.ViewportSketchPointer(new(10,25,0),true);vm.ViewportSketchPointer(new(0,20,0),true);vm.ViewportSketchPointer(new(0,0,0),true);
            Assert.Empty(vm.ViewportSketchPoints);
            vm.StartViewportSketch("Ellipse");
            vm.ViewportSketchPointer(new(50,0,0),true);vm.ViewportSketchPointer(new(60,0,0),true);
            Assert.True(vm.ViewportSketchPointer(new(50,4,0),false)[^1].Count>10); // The preview is the ellipse itself.
            vm.ViewportSketchPointer(new(50,4,0),true);
            Assert.Equal(2,vm.ViewportSketchItemCount);
            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(2,sketch.Lines.Length);
            var spline=Assert.Single(sketch.Splines);var ellipse=Assert.Single(sketch.Ellipses);
            Assert.Equal(4,spline.Controls.Length);
            Assert.Equal(sketch.Lines[1].End,spline.Controls[0]);Assert.Equal(sketch.Lines[0].Start,spline.Controls[^1]);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.HorizontalConstraint h&&h.Line==sketch.Lines[0].Id);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.VerticalConstraint v&&v.Line==sketch.Lines[1].Id);
            var g=ellipse.Geometry;
            Assert.Equal(50,g.Center.X,9);Assert.Equal(0,g.Center.Y,9);
            Assert.Equal(10,g.Cosine.X,9);Assert.Equal(0,g.Cosine.Y,9);Assert.Equal(0,g.Sine.X,9);Assert.Equal(4,g.Sine.Y,9);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task OneSplineCanCloseALoopOfItsOwn()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch("Spline");
            foreach(var (x,y) in new[]{(0.0,0.0),(20.0,0.0),(20.0,20.0),(0.0,20.0),(0.0,0.0)})vm.ViewportSketchPointer(new(x,y,0),true);
            Assert.Empty(vm.ViewportSketchPoints); // Closed on the start.
            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);var spline=Assert.Single(sketch.Splines);
            Assert.Equal(5,spline.Controls.Length);
            // Its two ends are separate points held together.
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.CoincidentConstraint k&&
                new[]{k.A,k.B}.ToHashSet().SetEquals(new[]{spline.Controls[0],spline.Controls[^1]}));
        }
        finally{vm.Detach();}
    }
}
