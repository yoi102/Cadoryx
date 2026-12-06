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

    [Fact]
    public async Task PerpendicularParallelTangentAndCoincidentAreInferredAndSplinePointsCanBeDragged()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            // A slanted line, then one nearly square to it: snapped square.
            vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(new(0,0,0),true);vm.ViewportSketchPointer(new(20,10,0),true);vm.ViewportSketchPointer(new(14.9,20,0),true);
            var corner=vm.ViewportSketchPoints[^1];
            Assert.Equal(0,(corner-new Vector3d(20,10,0)).Dot(new Vector3d(20,10,0)),9);
            // A second outline starting near the end of the first lands on it; its line nearly parallel to the first line snaps.
            vm.StartViewportSketch("Circle");vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(corner+new Vector3d(0.3,-0.2,0),true);Assert.Equal(corner,vm.ViewportSketchPoints[0]);
            vm.ViewportSketchPointer(corner+new Vector3d(20,10.3,0),true);
            var along=vm.ViewportSketchPoints[^1]-corner;Assert.Equal(0,along.X*10-along.Y*20,9);

            // A line, an arc leaving it nearly along it (made tangent) and a line leaving the arc nearly along it (made tangent).
            vm.StartViewportSketch("Circle");vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(new(0,50,0),true);vm.ViewportSketchPointer(new(20,50,0),true);
            vm.StartViewportSketch("Arc");
            var eighth=new Vector3d(20+10*Math.Sin(Math.PI/4),60-10*Math.Cos(Math.PI/4),0);
            vm.ViewportSketchPointer(eighth,true);vm.ViewportSketchPointer(new(23.9,50.7,0),true);
            vm.StartViewportSketch("Line");vm.ViewportSketchPointer(eighth+new Vector3d(10,10.2,0),true);
            var leaving=vm.ViewportSketchPoints[^1]-eighth;Assert.Equal(leaving.X,leaving.Y,9);

            // A spline leaving a line nearly along it starts tangent; its control points can be dragged (the tangent one only
            // along the tangent).
            vm.StartViewportSketch("Circle");vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(new(0,100,0),true);vm.ViewportSketchPointer(new(20,100,0),true);
            vm.StartViewportSketch("Spline");
            vm.ViewportSketchPointer(new(30,100.3,0),true);vm.ViewportSketchPointer(new(40,110,0),true);vm.ViewportSketchPointer(new(55,90,0),true);
            vm.StartViewportSketch("Line");
            Assert.Equal(2,vm.ViewportSketchHandles.Count);Assert.Contains(new Vector3d(30,100,0),vm.ViewportSketchHandles);
            Assert.False(vm.BeginViewportSketchDrag(new(80,80,0),1));
            Assert.True(vm.BeginViewportSketchDrag(new(40.4,110,0),1));Assert.True(vm.IsViewportSketchDragging);
            vm.ViewportSketchDrag(new(41,112,0),false);vm.ViewportSketchDrag(new(42,115,0),true);Assert.False(vm.IsViewportSketchDragging);
            Assert.True(vm.BeginViewportSketchDrag(new(30,100,0),1));vm.ViewportSketchDrag(new(35,103,0),true);
            Assert.Contains(new Vector3d(42,115,0),vm.ViewportSketchHandles);Assert.Contains(new Vector3d(35,100,0),vm.ViewportSketchHandles);
            // A spline whose first leg runs along the line between its ends (no side of it to keep) is held tangent too.
            vm.StartViewportSketch("Circle");vm.StartViewportSketch("Line");
            vm.ViewportSketchPointer(new(0,150,0),true);vm.ViewportSketchPointer(new(20,150,0),true);
            vm.StartViewportSketch("Spline");
            vm.ViewportSketchPointer(new(30,150.2,0),true);vm.ViewportSketchPointer(new(40,160,0),true);vm.ViewportSketchPointer(new(55,150,0),true);

            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Cadoryx.Db.Features.Point2d At(Cadoryx.Db.Sketches.SketchEntityId id)=>sketch.Points.Single(p=>p.Id==id).Position;
            Cadoryx.Db.Sketches.SketchLine LineFrom(double x,double y)=>sketch.Lines.Single(l=>Math.Abs(At(l.Start).X-x)<1e-9&&Math.Abs(At(l.Start).Y-y)<1e-9);
            var first=LineFrom(0,0);var square=LineFrom(20,10);var parallel=LineFrom(corner.X,corner.Y);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.PerpendicularConstraint p&&p.A==first.Id&&p.B==square.Id);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.ParallelConstraint p&&p.B==parallel.Id&&(p.A==first.Id||p.A==square.Id));
            // The second outline's start is held on the first outline's end.
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.CoincidentConstraint k&&new[]{k.A,k.B}.ToHashSet().SetEquals(new[]{square.End,parallel.Start}));
            var arc=Assert.Single(sketch.Arcs);var middle=At(arc.Middle);
            Assert.Equal(20+10*Math.Sin(Math.PI/8),middle.X,9);Assert.Equal(60-10*Math.Cos(Math.PI/8),middle.Y,9);
            var before=LineFrom(0,50);var after=LineFrom(eighth.X,eighth.Y);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.EndpointTangentConstraint t&&t.A==before.Id&&t.B==arc.Id&&t.Joint==arc.Start);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.EndpointTangentConstraint t&&t.A==arc.Id&&t.B==after.Id&&t.Joint==after.Start);
            var spline=sketch.Splines.Single(s=>At(s.Controls[0]).Y==100);var lead=LineFrom(0,100);
            Assert.Equal(new Cadoryx.Db.Features.Point2d(35,100),At(spline.Controls[1]));Assert.Equal(new Cadoryx.Db.Features.Point2d(42,115),At(spline.Controls[2]));
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.EndpointTangentConstraint t&&t.A==lead.Id&&t.B==spline.Id&&t.Joint==spline.Controls[0]);
            var straight=sketch.Splines.Single(s=>At(s.Controls[0]).Y==150);
            Assert.Contains(sketch.Constraints,c=>c is Cadoryx.Db.Sketches.EndpointTangentConstraint t&&t.A==LineFrom(0,150).Id&&t.B==straight.Id&&t.Joint==straight.Controls[0]);
            Assert.True((await new Cadoryx.Sketching.ManagedSketchConstraintSolver().SolveAsync(sketch)).Succeeded);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task ASnappedLineEndingByTheFirstPointClosesTheOutline()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch("Line");
            foreach(var p in new Vector3d[]{new(0,0,0),new(20,0,0),new(20,20,0),new(0,20,0)})vm.ViewportSketchPointer(p,true);
            // The pointer is more than half a grid step from the first point, but the line snapped vertical ends within it: closed.
            vm.ViewportSketchPointer(new(1.2,-4.9,0),true);
            Assert.Empty(vm.ViewportSketchPoints);
            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(4,sketch.Lines.Length);Assert.Equal(4,sketch.Points.Length);
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task ASketchThatCannotBeKeptStaysOnScreenToBeFixed()
    {
        // Two parts and none chosen: keeping the sketch fails, and what was drawn stays so a part can be chosen and it kept.
        var (initial,part)=TestDocuments.SinglePart();var other=DefinitionId.New();
        var root=(AssemblyDefinition)initial.Definitions[initial.RootAssemblyId];
        initial=initial with{Definitions=initial.Definitions.Add(other,new PartDefinition(other,"Other",[],[]))
            .SetItem(root.Id,root with{Children=root.Children.Add(new(ComponentSlotId.New(),other,"Other",RigidTransform3d.Identity))})};
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch("Line");
            foreach(var p in new Vector3d[]{new(0,0,0),new(20,0,0),new(20,10,0)})vm.ViewportSketchPointer(p,true);
            vm.SelectedTargetPart=null;
            Assert.False(await vm.FinishViewportSketchAsync());
            Assert.Empty(session.Snapshot.Sketches);
            Assert.True(vm.IsViewportSketching);Assert.Equal(3,vm.ViewportSketchPoints.Count);
            vm.SelectedTargetPart=part;
            Assert.True(await vm.FinishViewportSketchAsync());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(part,sketch.PartId);Assert.Equal(2,sketch.Lines.Length);Assert.False(vm.IsViewportSketching);
        }
        finally{vm.Detach();}
    }

    /// <summary>
    /// 2026-12-06: the sketch just drawn in the view is the one the sketch commands act on next. Before, it was added and not
    /// chosen: "Extrude sketch" took the first sketch of the document, and "Edit sketch" asked for one to be clicked in the tree.
    /// </summary>
    [Fact]
    public async Task TheSketchJustDrawnIsTheOneTheSketchCommandsUse()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            async Task<SketchId> Draw(double at)
            {
                vm.StartViewportSketch("Line");
                foreach(var p in new Vector3d[]{new(at,0,0),new(at+30,0,0),new(at+30,20,0),new(at,0,0)})vm.ViewportSketchPointer(p,true);
                Assert.True(await vm.FinishViewportSketchAsync());
                return session.Snapshot.Sketches.Keys.Single(id=>id==vm.SelectedSketchId);
            }
            Assert.Null(vm.SelectedSketchId);
            var first=await Draw(0);Assert.Equal(part,vm.SelectedTargetPart);
            var second=await Draw(100);
            Assert.NotEqual(first,second);Assert.Equal(2,session.Snapshot.Sketches.Count);Assert.Equal(second,vm.SelectedSketchId);
            // The second of two sketches: the extrusion starts from it, not from the first of the document.
            vm.StartSketchFeature("Extrude");
            Assert.Equal(second,vm.SelectedSketchProfile?.Source.SketchId);
            vm.CancelCommand.Execute(null);
        }
        finally{vm.Detach();}
    }

    /// <summary>
    /// 2026-12-06: a new document has no part. The first sketch drawn in the view was refused with "Select a target part", with
    /// none to select, while the sketch editor made the part itself. The view's sketch makes it too.
    /// </summary>
    [Fact]
    public async Task TheFirstSketchDrawnInANewDocumentMakesItsPart()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("New"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            Assert.Empty(session.Snapshot.Definitions.Values.OfType<PartDefinition>());
            vm.StartViewportSketch("Line");
            foreach(var p in new Vector3d[]{new(0,0,0),new(30,0,0),new(30,20,0),new(0,0,0)})vm.ViewportSketchPointer(p,true);
            Assert.True(await vm.FinishViewportSketchAsync(),vm.ToolStatus);
            var part=Assert.Single(session.Snapshot.Definitions.Values.OfType<PartDefinition>());
            var sketch=Assert.Single(session.Snapshot.Sketches.Values);
            Assert.Equal(part.Id,sketch.PartId);Assert.Equal(sketch.Id,vm.SelectedSketchId);Assert.Equal(part.Id,vm.SelectedTargetPart);
            // The part is in the assembly, and a second sketch goes into the same part.
            Assert.Contains(session.Snapshot.EnumerateOccurrences(),o=>o.DefinitionId==part.Id);
            vm.StartViewportSketch("Line");
            foreach(var p in new Vector3d[]{new(50,0,0),new(80,0,0),new(80,20,0),new(50,0,0)})vm.ViewportSketchPointer(p,true);
            Assert.True(await vm.FinishViewportSketchAsync(),vm.ToolStatus);
            Assert.Single(session.Snapshot.Definitions.Values.OfType<PartDefinition>());Assert.Equal(2,session.Snapshot.Sketches.Count);
            // One undo takes the first sketch and its part away together.
            await session.UndoAsync();await session.UndoAsync();
            Assert.Empty(session.Snapshot.Sketches);Assert.Empty(session.Snapshot.Definitions.Values.OfType<PartDefinition>());
        }
        finally{vm.Detach();}
    }

    [Fact]
    public async Task PressingNearAControlPointDragsItAndReleasingOffThePlaneEndsTheDrag()
    {
        var (initial,_)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.StartViewportSketch("Spline");
            foreach(var p in new Vector3d[]{new(0,0,0),new(10,10,0),new(20,-10,0),new(30,0,0)})vm.ViewportSketchPointer(p,true);
            vm.StartViewportSketch("Line");
            var handle=new Vector3d(10,10,0);Assert.Contains(handle,vm.ViewportSketchHandles);
            // At 2 pixels per millimetre the grip is 8 px = 4 mm: a press 5 mm away stays a click, 3 mm away grabs the point.
            Assert.False(vm.ViewportSketchPress(handle+new Vector3d(5,0,0),2));Assert.False(vm.IsViewportSketchDragging);
            Assert.False(vm.ViewportSketchPress(handle,0));Assert.False(vm.ViewportSketchPress(handle,double.NaN));
            Assert.True(vm.ViewportSketchPress(handle+new Vector3d(3,0,0),2));Assert.True(vm.IsViewportSketchDragging);
            // Moving drags it; what is shown ends with a 6 px (3 mm) cross on the plane on each draggable point.
            var shown=vm.ViewportSketchSample(new(12,14,0),false,2)!;
            Assert.Contains(new Vector3d(12,14,0),vm.ViewportSketchHandles);Assert.True(vm.IsViewportSketchDragging);
            var marks=vm.ViewportSketchHandleMarks(2);Assert.Equal(2*vm.ViewportSketchHandles.Count,marks.Count);
            Assert.Equal(marks.Select(m=>(m[0],m[1])),shown.TakeLast(marks.Count).Select(m=>(m[0],m[1])));
            Assert.All(marks,m=>{Assert.Equal(3,(m[1]-m[0]).Length,9);Assert.Equal(0,m[0].Z,9);});
            Assert.Contains(marks,m=>m[0]==new Vector3d(10.5,14,0)&&m[1]==new Vector3d(13.5,14,0));
            Assert.Empty(vm.ViewportSketchHandleMarks(0));
            // Released off the work plane: the drag ends there (the point stays where it was dragged), nothing is drawn and the
            // status asks for another view; the next move on the plane is an ordinary pointer move.
            vm.ToolStatus="";Assert.Null(vm.ViewportSketchSample(null,true,0));
            Assert.False(vm.IsViewportSketchDragging);Assert.Contains(new Vector3d(12,14,0),vm.ViewportSketchHandles);
            Assert.False(string.IsNullOrEmpty(vm.ToolStatus));
            Assert.NotNull(vm.ViewportSketchSample(new(40,40,0),false,2));Assert.Contains(new Vector3d(12,14,0),vm.ViewportSketchHandles);
            // Off the plane without a release keeps a drag going.
            Assert.True(vm.ViewportSketchPress(new(12,14,0),2));Assert.Null(vm.ViewportSketchSample(null,false,2));
            Assert.True(vm.IsViewportSketchDragging);
            vm.ViewportSketchSample(new(11,15,0),true,2);Assert.False(vm.IsViewportSketchDragging);
            Assert.Contains(new Vector3d(11,15,0),vm.ViewportSketchHandles);
        }
        finally{vm.Detach();}
    }
}
