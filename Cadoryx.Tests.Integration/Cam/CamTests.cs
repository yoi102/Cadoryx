using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Cam;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Cam;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Xunit;
using Xunit.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Cam;

/// <summary>2.5-axis machining of real bodies: boundaries, gouge check, references, storage and undo.</summary>
public sealed class CamTests(ITestOutputHelper output)
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static readonly Point2d[] Square=[new(0,0),new(30,0),new(30,20),new(0,20)];

    internal sealed class Part:IAsyncDisposable
    {
        public CadDocumentSession Session {get;}=new(DocumentSnapshot.Create("Cam"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        public DocumentSnapshot Doc=>Session.Snapshot;
        public CadBody Body=>Doc.Bodies.Values.Single();
        public CamTool Mill {get;set;}=new(Guid.NewGuid(),"Mill 6",1,CamToolKind.EndMill,6,30,180,8000,600,200);
        public CamTool Drill {get;set;}=new(Guid.NewGuid(),"Drill 6",2,CamToolKind.Drill,6,60,118,2000,150,120);
        public RigidTransform3d Frame {get;set;}=RigidTransform3d.Identity;
        public static async Task<Part> Create(GeometryRecipe recipe){var p=new Part();await p.Session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));return p;}
        public Task Cut(SketchProfile profile,double depth,double x,double y,double z)=>Session.ExecuteAsync(new AddExtrusionCommand(new ExtrudeRecipe(profile,depth,RigidTransform3d.Translate(x,y,z),new(Operation:ExtrusionOperation.Cut,Source:Body.Geometry)),"Cut",null,Body.Id));
        public Task Add(SketchProfile profile,double height,double x,double y,double z)=>Session.ExecuteAsync(new AddExtrusionCommand(new ExtrudeRecipe(profile,height,RigidTransform3d.Translate(x,y,z),new(Operation:ExtrusionOperation.Fuse,Source:Body.Geometry)),"Boss",null,Body.Id));
        public Task<CamBodyFeatures> Features()=>Kernel.InspectCamBodyAsync(Doc,Body.Id,Frame,Session.Assets);
        public async Task<CamFaceReference> Face(Func<CamPlanarFace,bool> choose)=>new((await Features()).Faces.Single(choose).Face);
        public CamOperation Op(CamOperationKind kind,params CamFaceReference[] faces)=>new(Guid.NewGuid(),kind.ToString(),kind,kind==CamOperationKind.Drill?Drill.Id:Mill.Id,[..faces],new(CamHeightKind.StockTop),new(CamHeightKind.Geometry)){Entry=CamEntry.Plunge,StepDown=3,StepOver=3};
        public CamSetup Setup(params CamOperation[] ops)=>new(Guid.NewGuid(),"Setup 1",Body.Id,Frame,new(2,2,0,0),10,2,[..ops]);
        public CamBook Book(params CamOperation[] ops)=>new([Mill,Drill],[Setup(ops)]);
        public Task<CamResult> Generate(CamOperation op){var book=Book(op);return Generate(book,op.Id);}
        public Task<CamResult> Generate(CamBook book,Guid op)=>CamService.GenerateAsync(Doc,book,book.Setups[0].Id,op,Kernel,Kernel,Session.Assets);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }
    private static Task<Part> Block()=>Part.Create(new BoxRecipe(60,40,20,RigidTransform3d.Identity));
    /// <summary>The block with a 30 x 20 x 8 pocket from the top at (15,10).</summary>
    private static async Task<Part> Pocketed(){var p=await Block();await p.Cut(new([..Square]),8,15,10,12);return p;}
    private static async Task Refused(Task task,string reason){var e=await Assert.ThrowsAsync<CadValidationException>(()=>task);Assert.Contains(reason,e.Message);}

    [Fact]
    public async Task FeaturesAreFoundInSetupCoordinates()
    {
        await using var p=await Pocketed();await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(6,6),5,true,0),"Hole"));
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(54,6),5,false,7),"Hole"));
        var f=await p.Features();
        Assert.True((f.Bounds.Max-new Vector3d(60,40,20)).Length<1e-9&&f.Bounds.Min.Length<1e-9,f.Bounds.ToString());
        var floor=Assert.Single(f.Faces,x=>Math.Abs(x.Z-12)<1e-9);Assert.True(floor.FacesUp);Assert.Equal(600,floor.AreaMm2,6);Assert.Equal(30,floor.Center.X,6);
        Assert.Equal(2,f.Holes.Length);
        var through=f.Holes.Single(h=>h.Through);Assert.Equal((6,6,5,20,0),(Math.Round(through.Center.X,6),Math.Round(through.Center.Y,6),Math.Round(through.Diameter,6),Math.Round(through.TopZ,6),Math.Round(through.BottomZ,6)));
        Assert.Equal(13,f.Holes.Single(h=>!h.Through).BottomZ,6);
        // From below: the frame turned over about X with its origin on the bottom face.
        p.Frame=new(new(0,40,0),Quaterniond.FromAxisAngle(new(1,0,0),Math.PI));
        var g=await p.Features();Assert.Equal(0,g.Bounds.Max.Z,6);Assert.Equal(-20,g.Bounds.Min.Z,6);Assert.Equal(34,g.Holes.Single(h=>h.Through).Center.Y,6);Assert.False(g.Faces.Single(x=>Math.Abs(x.Z+12)<1e-6).FacesUp);
        // A tilted frame has no horizontal face and no vertical hole.
        p.Frame=new(Vector3d.Zero,Quaterniond.FromAxisAngle(new(1,0,0),.1));var t=await p.Features();Assert.Empty(t.Faces);Assert.Empty(t.Holes);
    }

    [Fact]
    public async Task AnOutsideContourHasItsAnalyticLengthAndIsClear()
    {
        await using var p=await Block();var top=await p.Face(f=>f.FacesUp);
        var op=p.Op(CamOperationKind.Contour,top) with{Bottom=new(CamHeightKind.StockBottom,-1),StepDown=5,StepOver=1};
        var r=await p.Generate(op);
        // 21 mm in passes of 5 at most: five passes round 200 mm of straights and one circle of the tool radius.
        Assert.Equal(5*(200+Math.Tau*3),r.Path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Sum(m=>m.Length),6);
        Assert.Contains(r.Messages,m=>m.Contains("below the stock"));Assert.True(r.Check.IsClear);Assert.InRange(r.Check.SmallestExcessMm,-1e-6,1e-6);Assert.True(r.Check.MeshTriangles>=12);
        Assert.Equal(9,r.Check.WallFaces);
        // Stock on the side keeps that distance.
        var left=await p.Generate(op with{StockSide=.4});Assert.Equal(double.PositiveInfinity,left.Check.SmallestExcessMm);Assert.Equal(.05,(await p.Generate(op with{StockSide=.05})).Check.SmallestExcessMm,6);
        // Inside the same boundary the tool would be in the part.
        await Refused(p.Generate(op with{Side=CamSide.Inside}),"finished part");
        // Too deep for the flutes, the wrong tool, the bottom above the top.
        await Refused(p.Generate(op with{Bottom=new(CamHeightKind.Value,-15)}),"flutes");
        await Refused(p.Generate(op with{Bottom=new(CamHeightKind.Value,30)}),"not below");
        await Refused(p.Generate(op with{Top=new(CamHeightKind.StockTop,5)}),"retract");
    }

    [Fact]
    public async Task APocketWithIslandAndOpeningIsMachined()
    {
        await using var p=await Pocketed();await p.Add(SketchProfile.FromCircle(new(0,0),3),5,30,20,12);
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,12),new(20,15),4,true,0),"Hole"));
        var floor=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9);
        var boundary=await Kernel.CamFaceBoundaryAsync(p.Doc,p.Body.Id,floor.Face,p.Frame,.01,p.Session.Assets);
        Assert.Equal(3,boundary.Loops.Length);Assert.False(boundary.IsApproximate);Assert.True(boundary.Loops.Single(l=>l.IsOuter).HasWall);
        Assert.Equal([false,true],boundary.Loops.Where(l=>!l.IsOuter).Select(l=>l.HasWall!.Value).Order());
        Assert.Equal(600-Math.PI*9-Math.PI*4,CamOffset.Area(boundary.Loops.Select(l=>l.Segments)),6);
        var r=await p.Generate(p.Op(CamOperationKind.Pocket,floor));
        Assert.Equal(12,r.Path.Moves.Min(m=>m.To.Z),9);Assert.True(r.Check.IsClear);
        // The corners of the pocket stay: (4 - pi) r².
        Assert.Contains(r.Messages,m=>m.Contains(((4-Math.PI)*9).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)));
        output.WriteLine($"{r.Check.WallFaces} walls, {r.Check.MeshTriangles} triangles, {r.Path.Moves.Length} moves, {r.Generated.Seconds:0} s");
        // A step over beyond the radius could leave material; a tool wider than the pocket does not fit; a floor allowance lifts the bottom.
        await Refused(p.Generate(p.Op(CamOperationKind.Pocket,floor) with{StepOver=3.01}),"step over");
        p.Mill=p.Mill with{Diameter=21};await Refused(p.Generate(p.Op(CamOperationKind.Pocket,floor)),"does not fit");
        p.Mill=p.Mill with{Diameter=6};Assert.Equal(12.25,(await p.Generate(p.Op(CamOperationKind.Pocket,floor) with{StockFloor=.25,StockSide=.1})).Path.Moves.Min(m=>m.To.Z),9);
        // Below the floor the tool cuts the part.
        await Refused(p.Generate(p.Op(CamOperationKind.Pocket,floor) with{Bottom=new(CamHeightKind.Geometry,-.01)}),"finished part");
        // A pocket is a walled floor: the top face is not, and a step open to the side is not supported.
        var top=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-20)<1e-9);await Refused(p.Generate(p.Op(CamOperationKind.Pocket,top) with{Bottom=new(CamHeightKind.Geometry,-1)}),"not a pocket floor");
        await using var step=await Block();await step.Cut(new([new(0,0),new(20,0),new(20,20),new(0,20)]),8,-5,10,12);
        await Refused(step.Generate(step.Op(CamOperationKind.Pocket,await step.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9))),"open pocket");
    }

    /// <summary>The pocket with a round island of radius 3 at (30,20) up to Z16.5, or stepped: radius 3 to Z15, radius 1.5 to Z17.</summary>
    private static async Task<Part> WithIsland(bool stepped)
    {
        var p=await Pocketed();
        if(!stepped)await p.Add(SketchProfile.FromCircle(new(0,0),3),4.5,30,20,12);
        else{await p.Add(SketchProfile.FromCircle(new(0,0),3),3,30,20,12);await p.Add(SketchProfile.FromCircle(new(0,0),1.5),2,30,20,15);}
        return p;
    }

    [Fact]
    public async Task TheStockOverALowIslandIsCutDownToItsTop()
    {
        // Found by the FreeCAD comparison of 2026-11-26: the island stood at every level, and the stock over it stayed without a word.
        await using var p=await WithIsland(false);
        var r=await p.Generate(p.Op(CamOperationKind.Pocket,await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9)));Assert.True(r.Check.IsClear);
        static bool Over(CamMove m,double radius)=>m.Kind==CamMoveKind.Cut&&Enumerable.Range(0,11).Any(k=>CamGeometry.Distance(m.Plan.At(k/10.0),new(30,20))<radius-1e-6);
        // The passes of 3 mm and the island top: above the island the tool passes over it, the lowest time flush with its top; below it, never.
        Assert.Equal([17,16.5,14,12],r.Path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Select(m=>m.To.Z).Distinct().OrderDescending().ToArray());
        Assert.Equal(16.5,r.Path.Moves.Where(m=>Over(m,3)).Min(m=>m.LowestZ),9);
        Assert.DoesNotContain(r.Messages,m=>m.Contains("island",StringComparison.Ordinal));
        // A stepped island: its outline stands up to its top, and the stock over the lower step that this leaves is said exactly (pi (9·5 − 9·3 − 2.25·2)).
        await using var s=await WithIsland(true);
        var t=await s.Generate(s.Op(CamOperationKind.Pocket,await s.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9)));Assert.True(t.Check.IsClear);
        Assert.Equal(17,t.Path.Moves.Where(m=>Over(m,3)).Min(m=>m.LowestZ),9);
        Assert.Contains(t.Messages,m=>m.Contains("not a straight prism",StringComparison.Ordinal)&&m.Contains((13.5*Math.PI).ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)+" mm³",StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnIslandOfAFloorKnowsItsTop()
    {
        foreach(bool stepped in new[]{false,true})
        {
            await using var p=await WithIsland(stepped);
            await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,12),new(20,15),4,true,0),"Hole"));
            var floor=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9);
            var b=await Kernel.CamFaceBoundaryAsync(p.Doc,p.Body.Id,floor.Face,p.Frame,.01,p.Session.Assets);
            var island=b.Loops.Single(l=>!l.IsOuter&&l.HasWall==true);Assert.Equal(stepped?17:16.5,island.Top!.Value,7);
            Assert.Equal(stepped?13.5*Math.PI:0,island.OpenBelowTop,4);
            // An opening and the outer boundary have no top.
            Assert.Null(b.Loops.Single(l=>l.HasWall==false).Top);Assert.Null(b.Loops.Single(l=>l.IsOuter).Top);
        }
    }

    [Fact]
    public async Task AMaterialAboveTheFloorIsNeverCut()
    {
        // A wall leaning over the pocket floor: the floor's boundary is clear, the wall above it is not.
        await using var p=await Pocketed();await p.Add(new([new(0,0),new(8,0),new(8,20),new(0,20)]),2,14,10,18);
        var floor=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9);
        await Refused(p.Generate(p.Op(CamOperationKind.Pocket,floor)),"finished part");
        // The same operation in the sound pocket passes.
        await using var q=await Pocketed();Assert.True((await q.Generate(q.Op(CamOperationKind.Pocket,await q.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9)))).Check.IsClear);
    }

    [Fact]
    public async Task TheCheckSeesEveryWayIntoThePart()
    {
        await using var p=await Pocketed();
        Task<CamGougeReport> Check(double radius,double z,params CamSegment[] path)=>Kernel.CheckCamGougeAsync(new(p.Body.Geometry,p.Frame,radius,[new(z,[..path])],[]),p.Session.Assets);
        // Along the wall of the pocket at exactly the radius, then one micrometre to a tenth closer.
        CamSegment Along(double y)=>new(new(20,y),new(40,y));
        Assert.True((await Check(3,12,Along(13))).IsClear);Assert.True((await Check(3,12,Along(13-5e-5))).IsClear);
        foreach(double closer in new[]{2e-4,1e-3,.1}){var bad=await Check(3,12,Along(13-closer));Assert.False(bad.IsClear);if(closer<.005)Assert.Equal(-closer,bad.SmallestExcessMm,7);else Assert.Contains("triangulated",bad.Reason);}
        // Into the floor, across the wall, wholly inside the part, and over the part.
        Assert.False((await Check(3,11.99,Along(20))).IsClear);Assert.False((await Check(3,12,new CamSegment(new(20,20),new(50,20)))).IsClear);
        Assert.False((await Check(1,5,new CamSegment(new(5,5),new(7,5)))).IsClear);Assert.True((await Check(1,20,new CamSegment(new(5,5),new(7,5)))).IsClear);
        // Arcs: a circle in the pocket, and one that is too large.
        CamSegment Circle(double r)=>new(new(30+r,20),new(30+r,20),new(30,20),Math.Tau);
        Assert.True((await Check(3,12,Circle(7))).IsClear);Assert.False((await Check(3,12,Circle(7.001))).IsClear);
        // A drafted wall: only what is above the cutting height counts, measured on the exact plane.
        await using var d=await Part.Create(new WedgeRecipe(40,30,20,20,RigidTransform3d.Identity));
        Task<CamGougeReport> Draft(double x,double z)=>Kernel.CheckCamGougeAsync(new(d.Body.Geometry,d.Frame,3,[new(z,[new(new(x,5),new(x,25))])],[]),d.Session.Assets);
        var bounds=(await d.Features()).Faces;Assert.Equal(1200,bounds.Single(f=>!f.FacesUp).AreaMm2,6);Assert.Equal(600,bounds.Single(f=>f.FacesUp).AreaMm2,6);
        Assert.True((await Draft(33,10)).IsClear);Assert.Equal(1e-4,(await Draft(33,10)).SmallestExcessMm,6);Assert.False((await Draft(32.999,10)).IsClear);Assert.False((await Draft(33,9.99)).IsClear);
        // A sphere bulging over the path, and one wholly below it.
        await using var s=await Block();await s.Session.ExecuteAsync(new AddBodyCommand(new SphereRecipe(6,RigidTransform3d.Translate(60,20,10)),"Ball",s.Body.PartId));
        await s.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse,s.Doc.Bodies.Keys.ToArray()));
        Task<CamGougeReport> Beside(double x,double z)=>Kernel.CheckCamGougeAsync(new(s.Body.Geometry,s.Frame,3,[new(z,[new(new(x,0),new(x,40))])],[]),s.Session.Assets);
        Assert.True((await Beside(69,0)).IsClear);Assert.Equal(0,(await Beside(69,0)).SmallestExcessMm,5);Assert.False((await Beside(68.999,0)).IsClear);
        Assert.True((await Beside(63,16)).IsClear);double half=Math.Sqrt(36-9);Assert.True((await Beside(63+half,13)).IsClear);Assert.False((await Beside(63+half-.001,13)).IsClear);
        await Assert.ThrowsAsync<CadValidationException>(()=>Kernel.CheckCamGougeAsync(new(p.Body.Geometry,p.Frame,3,[],[]),p.Session.Assets));
    }

    [Fact]
    public async Task RoundAndFreeformBoundariesAreHandled()
    {
        // A cylinder: an exact contour of one full circle.
        await using var c=await Part.Create(new CylinderRecipe(15,20,RigidTransform3d.Identity));var top=await c.Face(f=>f.FacesUp);
        var r=await c.Generate(c.Op(CamOperationKind.Contour,top) with{Bottom=new(CamHeightKind.StockBottom),StepDown=20});
        Assert.Equal(Math.Tau*18,r.Path.Moves.Where(m=>m.Kind==CamMoveKind.Cut).Sum(m=>m.Length),9);Assert.Empty(r.Messages.Where(m=>m.Contains("Approximation")));Assert.InRange(r.Check.SmallestExcessMm,-1e-6,1e-6);
        // Inside a bore: helical ramp on an exact circle.
        await using var b=await Block();await b.Session.ExecuteAsync(new AddHoleCommand(b.Body.Id,new(b.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(30,20),16,true,0),"Bore"));
        var bore=await b.Generate(b.Op(CamOperationKind.Contour,await b.Face(f=>f.FacesUp)) with{InnerBoundaries=true,Side=CamSide.Inside,Bottom=new(CamHeightKind.StockBottom),Entry=CamEntry.Ramp,RampAngleDegrees=5,StepDown=20});
        Assert.Equal(20/Math.Tan(5*Math.PI/180),bore.Path.Moves.Where(m=>m.Kind==CamMoveKind.Plunge&&!m.IsVertical).Sum(m=>m.Plan.Length),6);
        Assert.All(bore.Path.Moves.Where(m=>m.Kind==CamMoveKind.Cut),m=>Assert.Equal(5,m.Plan.Radius,9));
        // An elliptic extrusion: a labelled polyline that keeps the tolerance as extra stock.
        await using var e=await Block();var sketch=CadSketch.Create(e.Body.PartId,"Ellipse",RigidTransform3d.Translate(0,0,20));
        var ellipse=new SketchEllipse(SketchEntityId.New(),new(new(30,20),new(20,0),new(0,10),0,Math.Tau));
        await e.Session.ExecuteAsync(new UpsertSketchCommand(sketch with{Ellipses=[ellipse]},new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        var chain=CamService.Chains(e.Doc.Sketches.Values.Single()).Single();
        var free=e.Op(CamOperationKind.Contour) with{Chain=chain,Side=CamSide.Outside,Bottom=new(CamHeightKind.Value,20),Top=new(CamHeightKind.Value,21.5),ChordTolerance=.02};
        // The sketch lies on the block: milled around it above the part only.
        var approximate=await e.Generate(free);Assert.Contains(approximate.Messages,m=>m.StartsWith("Approximation",StringComparison.Ordinal));
        // Every point of the path is at least the radius from the ellipse and at most the radius plus twice the tolerance.
        foreach(var m in approximate.Path.Moves.Where(m=>m.Kind==CamMoveKind.Cut))
            foreach(double t in new[]{0,.37,.5,.81})
            {
                var p=m.Plan.At(t);double near=Enumerable.Range(0,4000).Min(i=>Math.Sqrt(Math.Pow(30+20*Math.Cos(i*Math.Tau/4000)-p.X,2)+Math.Pow(20+10*Math.Sin(i*Math.Tau/4000)-p.Y,2)));
                Assert.InRange(near,3-1e-9,3.04+1e-3);
            }
        // A changed sketch makes the chain stale; updating the reference takes the new revision.
        var book=e.Book(free);await e.Session.ExecuteAsync(new SetCamCommand(book));
        await e.Session.ExecuteAsync(new UpsertSketchCommand(e.Doc.Sketches.Values.Single() with{Ellipses=[ellipse with{Geometry=new(new(30,20),new(18,0),new(0,10),0,Math.Tau)}]},new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
        await Refused(e.Generate(book,free.Id),"sketch of the contour has changed");
        var refreshed=await CamService.RefreshAsync(e.Doc,book,book.Setups[0].Id,Kernel,e.Session.Assets);Assert.Equal(1,refreshed.Updated);Assert.Empty(refreshed.Unresolved);
        Assert.True((await e.Generate(refreshed.Book,free.Id)).Check.IsClear);
    }

    [Fact]
    public async Task AnEllipticPocketIsMachinedWithinItsTolerance()
    {
        await using var p=await Block();var sketch=CadSketch.Create(p.Body.PartId,"Ellipse",RigidTransform3d.Identity);var id=SketchEntityId.New();
        sketch=sketch with{Ellipses=[new(id,new(new(0,0),new(22,0),new(0,14),0,Math.Tau))]};
        await p.Cut(SketchProfileBuilder.Mixed(sketch,[id]),8,30,20,12);
        var floor=await p.Face(f=>f.FacesUp&&Math.Abs(f.Z-12)<1e-9);var clock=System.Diagnostics.Stopwatch.StartNew();
        var r=await p.Generate(p.Op(CamOperationKind.Pocket,floor) with{ChordTolerance=.02,StepDown=8});
        output.WriteLine($"{clock.ElapsedMilliseconds} ms, {r.Check.WallFaces} near pieces, {r.Path.Moves.Length} moves, {string.Join("; ",r.Messages)}");
        Assert.Contains(r.Messages,m=>m.StartsWith("Approximation",StringComparison.Ordinal));
        // The tool stays clear of the exact wall by the tolerance, and by less than twice that where a chord cuts the curve.
        Assert.InRange(r.Check.SmallestExcessMm,.02-1e-6,.04);
    }

    [Fact]
    public async Task HolesAreDrilledAndCheckedWithTheTip()
    {
        await using var p=await Block();
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),6,true,0),"A"));
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(50,30),6,true,0),"B"));
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(30,20),6,false,9),"Blind"));
        var f=await p.Features();var through=f.Holes.Where(h=>h.Through).Select(h=>new CamFaceReference(h.Face)).ToArray();var blind=new CamFaceReference(f.Holes.Single(h=>!h.Through).Face);
        var op=p.Op(CamOperationKind.Drill,through) with{Bottom=new(CamHeightKind.Geometry,-.5),StepDown=0};
        var r=await p.Generate(op);double tip=3/Math.Tan(59*Math.PI/180);
        Assert.Equal(-.5-tip,r.Path.Moves.Min(m=>m.To.Z),9);Assert.Equal(2*(22+.5+tip),r.Path.CutLength,8);
        // Pecks of 8 counted from the retract height Z22, as G83 counts them from R: Z14, Z6, Z-2 and the tip, for each of the two holes.
        Assert.Equal(8,(await p.Generate(op with{StepDown=8})).Path.Moves.Count(m=>m.Kind==CamMoveKind.Plunge));
        Assert.Contains((await p.Generate(op with{Bottom=new(CamHeightKind.Geometry,1)})).Messages,m=>m.Contains("not drilled through"));
        // The flat bottom of a blind hole is cut by the tip unless the tip stops there.
        var dead=p.Op(CamOperationKind.Drill,blind) with{StepDown=0};
        await Refused(p.Generate(dead),"drill at X30 Y20");Assert.Equal(11,(await p.Generate(dead with{TipAtBottom=true})).Path.Moves.Min(m=>m.To.Z),6);
        p.Drill=p.Drill with{Diameter=6.2};await Refused(p.Generate(op),"larger than the hole");
        p.Drill=p.Drill with{Diameter=5};Assert.Contains((await p.Generate(op)).Messages,m=>m.Contains("predrilled"));
        p.Drill=p.Drill with{FluteLength=15};await Refused(p.Generate(op),"drilling depth");
        // A planar face is not a hole.
        await Refused(p.Generate(op with{Faces=[await p.Face(x=>!x.FacesUp)]}),"not a complete vertical cylindrical hole");
    }

    [Fact]
    public async Task ReferencesBecomeStaleAndOnlyProvenOnesFollow()
    {
        await using var p=await Block();var features=await p.Features();
        var top=await CamService.ReferenceAsync(p.Doc,p.Body.Id,features.Faces.Single(f=>f.FacesUp).Face,Kernel,p.Session.Assets);
        Assert.Equal(BoxBoundary.ZMax,top.Origin?.Boundary);
        var op=p.Op(CamOperationKind.Contour,top) with{Bottom=new(CamHeightKind.StockBottom),StepDown=20};
        await p.Session.ExecuteAsync(new SetCamCommand(p.Book(op)));var book=p.Doc.Cam;var setup=book.Setups[0];
        Assert.Equal(CamOperationState.NotGenerated,CamService.State(p.Doc,book,setup,op));
        var made=await p.Generate(book,op.Id);await p.Session.ExecuteAsync(new SetCamCommand(CamService.Record(book,setup.Id,[made])));
        CamOperationState Now()=>CamService.State(p.Doc,p.Doc.Cam,p.Doc.Cam.Setups[0],p.Doc.Cam.Setups[0].Operations[0]);
        Assert.Equal(CamOperationState.Current,Now());
        // A changed tool makes it stale, a renamed one does not.
        await p.Session.ExecuteAsync(new SetCamCommand(p.Doc.Cam with{Tools=[p.Mill with{Name="Other"},p.Drill]}));Assert.Equal(CamOperationState.Current,Now());
        await p.Session.ExecuteAsync(new SetCamCommand(p.Doc.Cam with{Tools=[p.Mill with{Diameter=8},p.Drill]}));Assert.Equal(CamOperationState.Stale,Now());
        await p.Session.UndoAsync();Assert.Equal(CamOperationState.Current,Now());
        // Drilling changes the body: the reference is refused, then follows the recorded history.
        await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(10,10),6,true,0),"A"));
        Assert.Equal(CamOperationState.Stale,Now());await Refused(p.Generate(p.Doc.Cam,op.Id),"replaced by a later feature");
        Assert.Single(CamService.Problems(p.Doc,p.Doc.Cam.Setups[0],p.Doc.Cam.Setups[0].Operations[0]));
        var next=await CamService.RefreshAsync(p.Doc,p.Doc.Cam,setup.Id,Kernel,p.Session.Assets);Assert.Equal(2,next.Updated);Assert.Empty(next.Unresolved);Assert.Equal(p.Body.Id,next.Book.Setups[0].Body);
        var again=await p.Generate(next.Book,op.Id);Assert.Equal(made.Path.CutLength,again.Path.CutLength,8);
        // After a recompute the body is the same, its revision is not: the top follows its box face, the picked wall has no proof and is listed, not guessed.
        var hole=(await p.Features()).Holes.Single();var drill=p.Op(CamOperationKind.Drill,new CamFaceReference(hole.Face)) with{StepDown=0,Bottom=new(CamHeightKind.Geometry,-1)};
        var both=next.Book with{Setups=[next.Book.Setups[0] with{Operations=next.Book.Setups[0].Operations.Add(drill)}]};
        Assert.True((await p.Generate(both,drill.Id)).Check.IsClear);
        var feature=p.Doc.Features.Values.Single(f=>f.Recipe is HoleRecipe);await p.Session.ExecuteAsync(new Cadoryx.Commands.History.RecomputeCommand(feature.Id,((HoleRecipe)feature.Recipe) with{Diameter=7}));
        await Refused(p.Generate(both,op.Id),"earlier version");await Refused(p.Generate(both,drill.Id),"earlier version");
        var partly=await CamService.RefreshAsync(p.Doc,both,setup.Id,Kernel,p.Session.Assets);Assert.Equal(1,partly.Updated);Assert.StartsWith("Drill: HISTORY.",Assert.Single(partly.Unresolved));
        Assert.True((await p.Generate(partly.Book,op.Id)).Check.IsClear);await Refused(p.Generate(partly.Book,drill.Id),"earlier version");
        Assert.Equal(drill,partly.Book.Setups[0].Operations[1]);
        // Without the feature the body is gone.
        var lost=partly.Book;await p.Session.UndoAsync();await p.Session.UndoAsync();
        var kept=await CamService.RefreshAsync(p.Doc,lost,setup.Id,Kernel,p.Session.Assets);Assert.Equal(0,kept.Updated);Assert.Single(kept.Unresolved);Assert.Equal(lost,kept.Book);
        // A deleted body is reported.
        Assert.Contains("no longer exists",Assert.Single(CamService.Problems(p.Doc,setup with{Body=BodyId.New()},op)));
    }

    [Fact]
    public async Task ProgramsCoverAllOperationsAndReadBack()
    {
        await using var p=await Pocketed();await p.Session.ExecuteAsync(new AddHoleCommand(p.Body.Id,new(p.Body.Geometry,RigidTransform3d.Translate(0,0,20),new(6,6),6,true,0),"Hole"));
        var f=await p.Features();var floor=new CamFaceReference(f.Faces.Single(x=>x.FacesUp&&Math.Abs(x.Z-12)<1e-9).Face);var top=new CamFaceReference(f.Faces.Single(x=>x.FacesUp&&Math.Abs(x.Z-20)<1e-9).Face);
        var pocket=p.Op(CamOperationKind.Pocket,floor) with{Entry=CamEntry.Ramp};var contour=p.Op(CamOperationKind.Contour,top) with{Bottom=new(CamHeightKind.StockBottom),StepDown=7};
        var holes=p.Op(CamOperationKind.Drill,new CamFaceReference(f.Holes.Single().Face)) with{Bottom=new(CamHeightKind.Geometry,-1),StepDown=5};
        var book=p.Book(pocket,contour,holes);var program=await CamService.ProgramAsync(p.Doc,book,book.Setups[0].Id,Kernel,Kernel,p.Session.Assets);
        var read=CamGCodeReader.Read(program.GCode);Assert.Equal([1,2],read.ToolChanges);Assert.Equal(3,program.Results.Length);
        Assert.All(read.Motions.Where(m=>m.Code==0&&(m.To.X!=m.From.X||m.To.Y!=m.From.Y)),m=>Assert.True(m.To.Z>=22-1e-9));
        Assert.Equal(program.GCode,(await CamService.ProgramAsync(p.Doc,book,book.Setups[0].Id,Kernel,Kernel,p.Session.Assets)).GCode);
        // One refused operation refuses the program.
        var bad=p.Book(pocket,contour with{Side=CamSide.Inside});await Refused(CamService.ProgramAsync(p.Doc,bad,bad.Setups[0].Id,Kernel,Kernel,p.Session.Assets),"Contour: ");
        var off=p.Book(pocket with{IsEnabled=false});await Refused(CamService.ProgramAsync(p.Doc,off,off.Setups[0].Id,Kernel,Kernel,p.Session.Assets),"no enabled");
    }

    [Fact]
    public async Task SetupsPersistUndoAndNeedTheirDeclaration()
    {
        await using var p=await Pocketed();using var files=new TestFiles();var path=files.PathFor("cam.cadoryx");
        await p.Session.SaveAsync(new CadDocumentStorage(),path);
        Assert.DoesNotContain(CamSectionStorage.Capability,CadoryxArchive.Manifest(path).RequiredCapabilities);Assert.NotEqual("0.7.22",CadoryxArchive.Manifest(path).ApplicationVersion);
        using(var old=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()))Assert.True(old.Snapshot.Cam.IsEmpty);
        var top=await CamService.ReferenceAsync(p.Doc,p.Body.Id,(await p.Features()).Faces.Single(f=>f.FacesUp&&f.Z>19).Face,Kernel,p.Session.Assets);
        var op=p.Op(CamOperationKind.Contour,top) with{Bottom=new(CamHeightKind.Face,-.25,top),Chain=null};
        var drawn=p.Op(CamOperationKind.Contour) with{Chain=new(SketchId.New(),Guid.NewGuid(),CamChainKind.Polygon,[SketchEntityId.New(),SketchEntityId.New(),SketchEntityId.New()]),Generated=new(new string('a',64),12.5,3,7)};
        await p.Session.ExecuteAsync(new SetCamCommand(p.Book(op,drawn)));var book=p.Doc.Cam;
        await p.Session.UndoAsync();Assert.True(p.Doc.Cam.IsEmpty);await p.Session.RedoAsync();Assert.Equal(book,p.Doc.Cam);
        await p.Session.SaveAsync(new CadDocumentStorage(),path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Contains(CamSectionStorage.Capability,manifest.RequiredCapabilities);Assert.Equal("0.7.22",manifest.ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()))Assert.Equal(book,loaded.Snapshot.Cam);
        // Data without its declaration, the declaration without data, and a section that is not required are refused.
        async Task Broken(Func<CadManifest,CadManifest> edit)
        {
            var copy=files.PathFor(Guid.NewGuid().ToString("N")+".cadoryx");File.Copy(path,copy);CadoryxArchive.RewriteManifest(copy,edit);
            await Assert.ThrowsAnyAsync<Exception>(()=>new CadDocumentStorage().LoadAsync(copy,new MemoryAssetStore()));
        }
        await Broken(m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(CamSectionStorage.Capability)});
        await Broken(m=>m with{Sections=m.Sections.RemoveAll(s=>s.Kind==CamSectionStorage.Kind)});
        await Broken(m=>m with{Sections=[..m.Sections.Select(s=>s.Kind==CamSectionStorage.Kind?s with{Required=false}:s)]});
        var bytes=CamSectionStorage.Encode(p.Doc);
        Assert.Equal(book,CamSectionStorage.Read(bytes,"json",1,p.Doc.Id));Assert.Equal(book,CamSectionStorage.Read(bytes,"json",2,p.Doc.Id));
        Assert.Throws<NotSupportedException>(()=>CamSectionStorage.Read(bytes,"json",3,p.Doc.Id));
        // A file without a chosen control is written as before: version 1, without the new members.
        Assert.Equal(1,manifest.Sections.Single(s=>s.Kind==CamSectionStorage.Kind).SchemaVersion);
        Assert.DoesNotContain("postProcessor",System.Text.Encoding.UTF8.GetString(bytes));Assert.DoesNotContain("programNumber",System.Text.Encoding.UTF8.GetString(bytes));
        // The control and the program number are kept with the setup (2026-12-14), in version 2, which a reader of version 1 refuses.
        var chosen=book with{Setups=[book.Setups[0] with{PostProcessor=CamPostProcessor.Haas,ProgramNumber=42}]};
        await p.Session.ExecuteAsync(new SetCamCommand(chosen));await p.Session.SaveAsync(new CadDocumentStorage(),path);
        Assert.Equal(CamSectionStorage.ProgramOptionsVersion,CadoryxArchive.Manifest(path).Sections.Single(s=>s.Kind==CamSectionStorage.Kind).SchemaVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()))
        {
            Assert.Equal(chosen,loaded.Snapshot.Cam);Assert.Equal((CamPostProcessor.Haas,(int?)42),(loaded.Snapshot.Cam.Setups[0].PostProcessor,loaded.Snapshot.Cam.Setups[0].ProgramNumber));
        }
        var chosenBytes=CamSectionStorage.Encode(p.Doc);
        Assert.Contains("\"postProcessor\": \"Haas\"",System.Text.Encoding.UTF8.GetString(chosenBytes));
        Assert.ThrowsAny<Exception>(()=>CamSectionStorage.Read(chosenBytes,"json",1,p.Doc.Id));
        await p.Session.UndoAsync();Assert.Equal(book,p.Doc.Cam);
        Assert.ThrowsAny<Exception>(()=>CamSectionStorage.Read(bytes,"json",1,DocumentId.New()));Assert.Throws<CadValidationException>(()=>CamSectionStorage.Read("{}"u8.ToArray(),"json",1,p.Doc.Id));
        // Invalid data never enters the document.
        await Assert.ThrowsAsync<CadValidationException>(()=>p.Session.ExecuteAsync(new SetCamCommand(book with{Tools=[]})));
    }
}
