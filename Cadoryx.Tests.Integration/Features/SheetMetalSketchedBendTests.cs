using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;
using Point2d=Cadoryx.Db.Features.Point2d;
using CadBody=Cadoryx.Db.CadBody;

namespace Cadoryx.Tests.Features;

/// <summary>
/// Sketched bends (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a 100 × 60 plate, 2 mm thick, inner radius 1, K-factor 0.4, with
/// two 15 × 15 cut-outs, bent along sketch lines on its top face. Sizes are worked out by hand: at 90° the bend region is
/// BA = θ(R + K·T) = π/2 · (1 + 0.4 · 2) = 0.9π ≈ 2.827433 wide, BA/2 ≈ 1.413717. The material is kept: the developed blank of the result is
/// the plate's blank, with the bend line where the sketch line and the bend position put it.
/// </summary>
public sealed class SheetMetalSketchedBendTests
{
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    private const double Allowance=.9*Math.PI;
    /// <summary>The plate: a cut-out on the side that stays (x 10..25) and one on the side that turns (x 70..85).</summary>
    private static SheetMetalRecipe Plate()=>new(Rectangle,2,1,.4,[],RigidTransform3d.Identity)
    {
        Cutouts=[[new(10,35),new(25,35),new(25,50),new(10,50)],[new(70,10),new(85,10),new(85,25),new(70,25)]]
    };
    /// <summary>The top face of the plate (z = 2), seen from above.</summary>
    private static readonly RigidTransform3d Top=RigidTransform3d.Translate(0,0,2);
    private const double PlateVolume=100*60*2-2*15*15*2;

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}internal DefinitionId Part {get;}
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        internal Fixture(){var (initial,part)=TestDocuments.SinglePart();Part=part;Session=new(initial,Assets,Kernel,new InlineSessionDispatcher());}
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
        internal async Task<CadBody> AddPlate(SheetMetalRecipe? recipe=null,string name="Plate")
        {
            await Session.ExecuteAsync(new AddBodyCommand(recipe??Plate(),name,Part));
            return Session.Snapshot.Bodies.Values.Single(b=>b.Name==name);
        }
        internal async Task<SketchId> Sketch(RigidTransform3d plane,params (Point2d A,Point2d B)[] lines)
        {
            var draft=new SketchDraft(CadSketch.Create(Part,"Bend lines",plane));
            foreach(var (a,b) in lines)draft.AddLine(a,b);
            await Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
            return draft.Value.Id;
        }
        internal async Task EditSketch(SketchId id,Action<SketchDraft> edit)
        {
            var draft=new SketchDraft(Session.Snapshot.Sketches[id]);edit(draft);
            await Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new ManagedSketchConstraintSolver()));
        }
        internal static SheetMetalSketchedBendRecipe Recipe(GeometryAssetRef source,SketchId sketch,Point2d fixedPoint,double angle=90,
            SheetMetalBendDirection direction=SheetMetalBendDirection.Up,SheetMetalBendPosition position=SheetMetalBendPosition.BendCenterline,double radius=1,double k=.4)=>
            new(source,sketch,RigidTransform3d.Identity,[],fixedPoint,angle,direction,position,radius,k);
        internal Task Bend(CadBody body,SketchId sketch,Point2d fixedPoint,double angle=90,SheetMetalBendDirection direction=SheetMetalBendDirection.Up,
            SheetMetalBendPosition position=SheetMetalBendPosition.BendCenterline)=>
            Session.ExecuteAsync(new AddSheetMetalSketchedBendCommand(body.Id,Recipe(Session.Snapshot.Features[body.Producer!.Value].Result,sketch,fixedPoint,angle,direction,position),"Sketched bend"));
        internal CadBody Body(string name="Plate")=>Session.Snapshot.Bodies.Values.Single(b=>b.Name==name&&b.IsVisible);
        internal FeatureDefinition Feature=>Session.Snapshot.Features.Values.Single(f=>f.Recipe is SheetMetalSketchedBendRecipe);
        internal Task<SheetMetalFlatPattern> Blank(CadBody body)=>Kernel.DevelopFlatPatternAsync(Session.Snapshot,body.Id,Assets);
    }

    private static double Gap(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
    private static async Task Refused(string key,Func<Task> action)
    {
        var error=await Assert.ThrowsAnyAsync<Exception>(action);
        Assert.True(Key(error)==key,$"Expected {key}, got {Key(error)}: {error.Message}");
    }

    /// <summary>Two straight segments joined into one when they meet end to end on one line.</summary>
    private static (Point2d A,Point2d B)? Join((Point2d A,Point2d B) x,(Point2d A,Point2d B) y)
    {
        foreach(var (p,q) in new[]{(x.A,x.B),(x.B,x.A)})foreach(var (r,t) in new[]{(y.A,y.B),(y.B,y.A)})
        {
            if(Gap(p,r)>1e-5)continue;
            double cross=(q.X-p.X)*(t.Y-p.Y)-(q.Y-p.Y)*(t.X-p.X),dot=(q.X-p.X)*(t.X-p.X)+(q.Y-p.Y)*(t.Y-p.Y);
            if(Math.Abs(cross)<=1e-7*Gap(p,q)*Gap(p,t)&&dot<0)return(q,t);
        }
        return null;
    }
    /// <summary>The sides of a loop of straight segments, collinear neighbours joined (a developed body splits a side at the bend's edges).</summary>
    private static List<(Point2d A,Point2d B)> Sides(IEnumerable<(Point2d A,Point2d B)> segments)
    {
        var s=segments.ToList();
        for(bool joined=true;joined;)
        {
            joined=false;
            for(int i=0;i<s.Count&&!joined;i++)for(int j=i+1;j<s.Count&&!joined;j++)
                if(Join(s[i],s[j]) is {} both){s[i]=both;s.RemoveAt(j);joined=true;}
        }
        return s;
    }
    /// <summary>Whether every pole lies on the segment from <paramref name="a"/> to <paramref name="b"/> (cut-out sides of a sheet-metal plate are
    /// stored as straight B-splines).</summary>
    private static bool Straight(Point2d a,Point2d b,IEnumerable<Point2d> poles)
    {
        double dx=b.X-a.X,dy=b.Y-a.Y,length=double.Hypot(dx,dy);
        bool On(Point2d p){double across=((p.X-a.X)*dy-(p.Y-a.Y)*dx)/length,along=((p.X-a.X)*dx+(p.Y-a.Y)*dy)/length;return Math.Abs(across)<=1e-5&&along>=-1e-5&&along<=length+1e-5;}
        return length>1e-9&&poles.All(On);
    }
    private static List<(Point2d A,Point2d B)> Sides(FlatPatternLoop loop)
    {
        Assert.All(loop.Curves,c=>Assert.True(c.Kind==FlatPatternCurveKind.Line||c.Kind==FlatPatternCurveKind.Spline&&Straight(c.Start,c.End,c.Poles),c.ToString()));
        return Sides(loop.Curves.Select(c=>(c.Start,c.End)));
    }
    private static bool SameSides(List<(Point2d A,Point2d B)> x,List<(Point2d A,Point2d B)> y)=>x.Count==y.Count&&
        x.All(s=>y.Any(t=>Gap(s.A,t.A)<=1e-5&&Gap(s.B,t.B)<=1e-5||Gap(s.A,t.B)<=1e-5&&Gap(s.B,t.A)<=1e-5));
    /// <summary>Whether two blanks have the same loops up to a placement: one of the eight turns and flips of <paramref name="a"/>, moved
    /// corner to corner onto <paramref name="b"/>, puts every side of every loop on a side of the matching loop.</summary>
    private static bool SameBlank(SheetMetalFlatPattern a,SheetMetalFlatPattern b)
    {
        var target=b.Loops.Select(l=>(l.Outer,Sides:Sides(l))).ToList();var (low,_)=b.Extent();
        for(int turns=0;turns<4;turns++)foreach(var flip in new[]{false,true})
        {
            var shown=a.Oriented(new(turns,flip));var (from,_)=shown.Extent();
            var loops=shown.Loops.Select(l=>(l.Outer,Sides:Sides(l).Select(s=>(new Point2d(s.A.X-from.X+low.X,s.A.Y-from.Y+low.Y),new Point2d(s.B.X-from.X+low.X,s.B.Y-from.Y+low.Y))).ToList())).ToList();
            if(loops.Count==target.Count&&loops.All(l=>target.Count(t=>t.Outer==l.Outer&&SameSides(t.Sides,l.Sides))==1))return true;
        }
        return false;
    }
    /// <summary>How far the middle of a line is from each side of an outline parallel to it, nearest first.</summary>
    private static double[] FromParallelSides(List<(Point2d A,Point2d B)> outline,Point2d start,Point2d end)
    {
        var middle=new Point2d((start.X+end.X)/2,(start.Y+end.Y)/2);double dx=end.X-start.X,dy=end.Y-start.Y,length=double.Hypot(dx,dy);
        return [..outline.Where(s=>Math.Abs((s.B.X-s.A.X)*dy-(s.B.Y-s.A.Y)*dx)<=1e-7*length*Gap(s.A,s.B))
            .Select(s=>Math.Abs((middle.X-s.A.X)*dy-(middle.Y-s.A.Y)*dx)/length).Order()];
    }

    /// <summary>
    /// One line across the plate at x = 40, the side holding (10, 10) staying, bent up 90°. The bend region starts, from the line toward the
    /// side that turns, at −BA/2 on the bend centre line, at −(R + T)·tan 45° = −3 for material inside, at −R·tan 45° = −1 for material outside,
    /// and at 0 for bend outside; the flat bend line lies BA/2 further on, so x = 40, 38.413717, 40.413717 and 41.413717 from the left edge.
    /// Folded, the wall that turns stands at x = 40 + start + [R, R + T] and rises to z = T + R + (100 − 40 − start − BA): for material inside
    /// its outer face is the sketch line (x = 40), for material outside its inner face (39 + 1 = 40).
    /// </summary>
    [Theory]
    [InlineData(SheetMetalBendPosition.BendCenterline,41.586283,61.586283,40.0,60.0)]
    [InlineData(SheetMetalBendPosition.MaterialInside,40.0,63.172567,38.413717,61.586283)]
    [InlineData(SheetMetalBendPosition.MaterialOutside,42.0,61.172567,40.413717,59.586283)]
    [InlineData(SheetMetalBendPosition.BendOutside,43.0,60.172567,41.413717,58.586283)]
    public async Task EachBendPositionKeepsTheBlankAndPutsTheBendLineWhereTheLineAndPositionSay(SheetMetalBendPosition position,double maxX,double maxZ,double near,double far)
    {
        await using var f=new Fixture();var plate=await f.AddPlate();
        var source=await f.Blank(plate);
        var sketch=await f.Sketch(Top,(new(40,0),new(40,60)));
        await f.Bend(plate,sketch,new(10,10),position:position);
        var bent=f.Body();var feature=f.Feature;
        Assert.NotEqual(plate.Id,bent.Id);Assert.Equal(feature.Id,bent.Producer);Assert.Equal(plate.Producer!.Value,Assert.Single(feature.Inputs));Assert.False(feature.IsStale);
        var recipe=Assert.IsType<SheetMetalSketchedBendRecipe>(feature.Recipe);
        Assert.Equal(Top,recipe.Plane);var line=Assert.Single(recipe.Lines);Assert.Equal((new Point2d(40,0),new Point2d(40,60)),(line.Start,line.End));
        // Folded: the base stays, the wall stands where the position puts it; the region BA wide (60 · BA · T) became the bend, θ·T·(R + T/2)·60.
        var box=bent.Geometry.Bounds;
        Assert.Equal(0,box.Min.X,4);Assert.Equal(maxX,box.Max.X,4);Assert.Equal(0,box.Min.Z,4);Assert.Equal(maxZ,box.Max.Z,4);Assert.Equal(60,box.Max.Y-box.Min.Y,4);
        Assert.Equal(PlateVolume-60*Allowance*2+60*Math.PI/2*2*2,bent.Geometry.VolumeMm3,3);
        // Developed: the plate's blank (outline and both cut-outs) up to placement, with one bend line, its distances from the short sides worked out above.
        var blank=await f.Blank(bent);
        Assert.Equal(2,blank.ThicknessMm,9);Assert.Equal(.4,blank.KFactor);
        Assert.True(SameBlank(source,blank),"The developed blank differs from the plate's.");
        var bend=Assert.Single(blank.Bends);
        Assert.Equal((90.0,1.0,.4),(Math.Round(bend.AngleDegrees,9),Math.Round(bend.InnerRadius,9),bend.KFactor));Assert.Equal(Allowance,bend.Allowance,6);Assert.Equal(60,bend.Length,6);
        var distances=FromParallelSides(Sides(blank.Loops.Single(l=>l.Outer)),bend.Start,bend.End);
        Assert.Equal(2,distances.Length);Assert.Equal(near,distances[0],5);Assert.Equal(far,distances[1],5);
        Assert.Equal(near,40+recipe.FlatBendLineOffset(2),5);
    }

    /// <summary>
    /// Flipped, the wall turns down (away from the side the sketch face looks at); drawn on the bottom face, up is toward the bottom face's
    /// side, so the two make the same body. Down: the axis is R below the plate, the wall stands at x ∈ [39.586283, 41.586283] and goes down to
    /// z = −R − (100 − 40 − BA/2) = −59.586283. A line drawn past the plate's edges is cut back to them.
    /// </summary>
    [Fact]
    public async Task AFlippedBendTurnsDownAndABottomSketchBendsTowardItsOwnFace()
    {
        await using var f=new Fixture();var plate=await f.AddPlate();
        var top=await f.Sketch(Top,(new(40,-5),new(40,70)));
        await f.Bend(plate,top,new(10,10),direction:SheetMetalBendDirection.Down);
        var down=f.Body().Geometry;
        Assert.Equal(41.586283,down.Bounds.Max.X,4);Assert.Equal(-59.586283,down.Bounds.Min.Z,4);Assert.Equal(2,down.Bounds.Max.Z,4);
        Assert.Equal(0,down.Bounds.Min.Y,4);Assert.Equal(60,down.Bounds.Max.Y,4);
        var line=Assert.Single(Assert.IsType<SheetMetalSketchedBendRecipe>(f.Feature.Recipe).Lines);Assert.Equal(75,line.Length,9);
        Assert.Equal(PlateVolume+12*Math.PI,down.VolumeMm3,3);
        await f.Session.UndoAsync();

        // The bottom face (z = 0) seen from below: sketch y is −world y.
        var bottom=await f.Sketch(new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new(1,0,0),Math.PI)),(new(40,0),new(40,-60)));
        await f.Bend(f.Body(),bottom,new(10,-10));
        var below=f.Body().Geometry;
        Assert.Equal(41.586283,below.Bounds.Max.X,4);Assert.Equal(-59.586283,below.Bounds.Min.Z,4);Assert.Equal(2,below.Bounds.Max.Z,4);
        Assert.Equal(down.VolumeMm3,below.VolumeMm3,4);
    }

    /// <summary>
    /// Two lines, drawn far one first: bent from the fixed side out, nearest first, the second moving with the wall the first turns. Fixed at
    /// x = 10 the plate becomes a C: base, a wall up at x = 28.586283 + [1, 3], and the last wall folded back over the base at
    /// z = 3 + (40 − BA) + [1, 3], reaching back to x = 0. Fixed at x = 50 both ends turn up: a U from x = 27 + BA/2 to 73 − BA/2, 33 − BA/2 high.
    /// </summary>
    [Fact]
    public async Task SeveralLinesAreBentOneAfterAnotherAwayFromTheFixedSide()
    {
        await using var f=new Fixture();var plate=await f.AddPlate(Plate() with{Cutouts=[]});
        var source=await f.Blank(plate);
        var sketch=await f.Sketch(Top,(new(70,0),new(70,60)),(new(30,0),new(30,60)));
        await f.Bend(plate,sketch,new(10,10));
        var c=f.Body().Geometry.Bounds;
        Assert.Equal(0,c.Min.X,4);Assert.Equal(33-Allowance/2,c.Max.X,4);Assert.Equal(46-Allowance,c.Max.Z,4);Assert.Equal(0,c.Min.Z,4);
        var blank=await f.Blank(f.Body());
        Assert.True(SameBlank(source,blank),"The developed blank differs from the plate's.");
        Assert.Equal(2,blank.Bends.Length);var outline=Sides(blank.Loops.Single(l=>l.Outer));
        Assert.All(blank.Bends,b=>{var d=FromParallelSides(outline,b.Start,b.End);Assert.Equal(30,d[0],5);Assert.Equal(70,d[1],5);});
        Assert.Equal(40,FromParallelSides([(blank.Bends[0].Start,blank.Bends[0].End)],blank.Bends[1].Start,blank.Bends[1].End).Single(),5);
        await f.Session.UndoAsync();

        await f.Bend(f.Body(),sketch,new(50,10));
        var u=f.Body().Geometry.Bounds;
        Assert.Equal(27+Allowance/2,u.Min.X,4);Assert.Equal(73-Allowance/2,u.Max.X,4);Assert.Equal(33-Allowance/2,u.Max.Z,4);
        Assert.True(SameBlank(source,await f.Blank(f.Body())),"The developed blank differs from the plate's.");
    }

    /// <summary>The flat DXF of a bent plate (material outside) read back: the 100 × 60 outline 1:1, both cut-outs, and one bend line 40.413717 and
    /// 59.586283 from the short sides, with its note.</summary>
    [Fact]
    public async Task TheFlatDxfOfABentPlateReadsBack()
    {
        await using var f=new Fixture();var plate=await f.AddPlate();
        await f.Bend(plate,await f.Sketch(Top,(new(40,0),new(40,60))),new(10,10),position:SheetMetalBendPosition.MaterialOutside);
        var blank=await f.Blank(f.Body());
        using var files=new TestFiles();string path=files.PathFor("sketched-bend.dxf");
        SheetMetalFlatDxf.Write(blank,DrawingCaptionLanguage.English,path);
        ACadSharp.CadDocument document;using(var stream=File.OpenRead(path))document=DxfReader.Read(stream);var entities=document.Entities.ToArray();
        // The plate's cut-out sides are straight B-splines; they are drawn as splines on a straight line.
        static Point2d P(CSMath.XYZ p)=>new(p.X,p.Y);
        var splines=entities.OfType<ACadSharp.Entities.Spline>().ToArray();
        Assert.All(entities,e=>Assert.True(e is Line or TextEntity or ACadSharp.Entities.Spline,e.GetType().Name));
        Assert.All(splines,s=>Assert.True(Straight(P(s.ControlPoints[0]),P(s.ControlPoints[^1]),s.ControlPoints.Select(P)),"A spline of the outline is not straight."));
        var drawn=Sides(entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer).Select(l=>(new Point2d(l.StartPoint.X,l.StartPoint.Y),new Point2d(l.EndPoint.X,l.EndPoint.Y)))
            .Concat(splines.Where(s=>s.Layer.Name==SheetMetalFlatDxf.OutlineLayer).Select(s=>(P(s.ControlPoints[0]),P(s.ControlPoints[^1])))));
        Assert.Equal(12,drawn.Count);
        var xs=drawn.SelectMany(s=>new[]{s.A.X,s.B.X}).ToArray();var ys=drawn.SelectMany(s=>new[]{s.A.Y,s.B.Y}).ToArray();
        Assert.Equal(new[]{60.0,100},new[]{Math.Round(xs.Max()-xs.Min(),6),Math.Round(ys.Max()-ys.Min(),6)}.Order());
        var bendLines=entities.OfType<Line>().Where(l=>l.Layer.Name is SheetMetalFlatDxf.BendUpLayer or SheetMetalFlatDxf.BendDownLayer).ToArray();
        var bend=Assert.Single(bendLines);
        // The outline: the four sides farthest out (the cut-outs' sides lie inside).
        var outline=drawn.Where(s=>new[]{s.A,s.B}.All(p=>Math.Abs(p.X-xs.Min())<1e-6||Math.Abs(p.X-xs.Max())<1e-6||Math.Abs(p.Y-ys.Min())<1e-6||Math.Abs(p.Y-ys.Max())<1e-6)).ToList();
        var d=FromParallelSides(outline,new(bend.StartPoint.X,bend.StartPoint.Y),new(bend.EndPoint.X,bend.EndPoint.Y));
        Assert.Equal(2,d.Length);Assert.Equal(40.413717,d[0],5);Assert.Equal(59.586283,d[1],5);
        Assert.Single(entities.OfType<TextEntity>(),t=>t.Layer.Name==SheetMetalFlatDxf.NotesLayer);
    }

    /// <summary>What cannot be bent exactly is refused with its reason.</summary>
    [Fact]
    public async Task WhatCannotBeBentIsRefusedWithItsReason()
    {
        await using var f=new Fixture();var plate=await f.AddPlate();
        var across=await f.Sketch(Top,(new(40,0),new(40,60)));
        // The line stops inside the wall.
        await Refused("Kernel.SketchedBendLineNotAcross",async()=>await f.Bend(plate,await f.Sketch(Top,(new(40,10),new(40,50))),new(10,10)));
        // Out of range angles, a fixed point on the line, crossing lines, a sketch without drawn lines.
        await Refused("Db.SketchedBendAngleRange",()=>f.Bend(plate,across,new(10,10),angle:180));
        await Refused("Db.SketchedBendAngleRange",()=>f.Bend(plate,across,new(10,10),angle:0));
        await Refused("Db.SketchedBendFixedPointOnLine",()=>f.Bend(plate,across,new(40,30)));
        await Refused("Db.SketchedBendLinesCross",async()=>await f.Bend(plate,await f.Sketch(Top,(new(40,0),new(40,60)),(new(0,30),new(100,30))),new(10,10)));
        var empty=await f.Sketch(Top);
        await Refused("Db.SketchedBendNeedsLines",()=>f.Bend(plate,empty,new(10,10)));
        // Not on a face of the body, or on a plane across it; the fixed point in a cut-out.
        await Refused("Kernel.SketchedBendSketchNotOnFace",async()=>await f.Bend(plate,await f.Sketch(RigidTransform3d.Translate(0,0,5),(new(40,0),new(40,60))),new(10,10)));
        var across90=new RigidTransform3d(new(0,30,0),Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2));
        await Refused("Kernel.SketchedBendSketchNotOnFace",async()=>await f.Bend(plate,await f.Sketch(across90,(new(40,0),new(40,2))),new(10,1)));
        await Refused("Kernel.SketchedBendFixedPointOff",()=>f.Bend(plate,across,new(15,40)));
        // A cut-out in the bend region.
        await Refused("Kernel.SketchedBendRegionNotFlat",async()=>await f.Bend(plate,await f.Sketch(Top,(new(20,0),new(20,60))),new(5,5)));
        // A body that is not sheet metal.
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Translate(200,0,0)),"Box",f.Part));
        await Refused("Commands.SketchedBendNotSheetMetal",()=>f.Bend(f.Body("Box"),across,new(10,10)));
        Assert.DoesNotContain(f.Session.Snapshot.Features.Values,x=>x.Recipe is SheetMetalSketchedBendRecipe);

        // An L bracket (a wall bent up on the edge x = 100): a line across the base to that wall leaves both sides joined through it, and a
        // line drawn on over the bend runs through an existing bend.
        var bracket=await f.AddPlate(new SheetMetalRecipe(Rectangle,2,1,.4,[new SheetMetalFlange(1,20)],RigidTransform3d.Translate(0,200,0)),"Bracket");
        var onBracket=new RigidTransform3d(new(0,200,2),Quaterniond.Identity);
        await Refused("Kernel.SketchedBendSidesJoined",async()=>await f.Bend(bracket,await f.Sketch(onBracket,(new(0,30),new(100,30))),new(10,10)));
        await Refused("Kernel.SketchedBendLineCrossesBend",async()=>await f.Bend(bracket,await f.Sketch(onBracket,(new(0,30),new(110,30))),new(10,10)));
        // Bent up 170° along x = 70, the bracket's 20 mm wall at x = 100 swings back over the base and points down into it.
        await Refused("Kernel.SketchedBendCollides",async()=>await f.Bend(bracket,await f.Sketch(onBracket,(new(70,0),new(70,60))),new(10,10),angle:170));
    }

    /// <summary>
    /// The bend follows its sketch: the line moved to x = 50 moves the bend (the wall then stands at 48.586283 + [1, 3]); with its lines deleted
    /// the feature waits, not rebuilt, and the model tree says why; drawn again, it is rebuilt. Its values can be edited, driven by
    /// parameters, and it can be suppressed and restored.
    /// </summary>
    [Fact]
    public async Task TheBendFollowsItsSketchAndWaitsWhenItsLinesAreGone()
    {
        await using var f=new Fixture();var plate=await f.AddPlate();var source=await f.Blank(plate);
        var sketch=await f.Sketch(Top,(new(40,0),new(40,60)));
        await f.Bend(plate,sketch,new(10,10));
        var line=f.Session.Snapshot.Sketches[sketch].Lines.Single();
        await f.EditSketch(sketch,d=>{d.MovePoint(line.Start,new(50,0));d.MovePoint(line.End,new(50,60));});
        Assert.False(f.Feature.IsStale);Assert.Equal(51.586283,f.Body().Geometry.Bounds.Max.X,4);
        var blank=await f.Blank(f.Body());
        var d=FromParallelSides(Sides(blank.Loops.Single(l=>l.Outer)),blank.Bends[0].Start,blank.Bends[0].End);Assert.Equal(50,d[0],5);Assert.Equal(50,d[1],5);

        await f.EditSketch(sketch,d=>d.RemoveEntities([line.Id]));
        var stale=f.Feature;Assert.True(stale.IsStale);
        var (kind,text)=ModelTreeFeatureProblem.Of(f.Session.Snapshot,stale);
        Assert.Equal(FeatureProblemKind.Error,kind);
        Assert.Equal(Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("FeatureProblemSketchedBendLines",Cadoryx.Lang.Strings.Strings.Culture),text);
        await f.EditSketch(sketch,d=>d.AddLine(new(30,0),new(30,60)));
        Assert.False(f.Feature.IsStale);Assert.Equal(31.586283,f.Body().Geometry.Bounds.Max.X,4);

        // Edited: 45° down, material inside.
        var recipe=(SheetMetalSketchedBendRecipe)f.Feature.Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Feature.Id,recipe with{AngleDegrees=45,Direction=SheetMetalBendDirection.Down,Position=SheetMetalBendPosition.MaterialInside}));
        var edited=(SheetMetalSketchedBendRecipe)f.Feature.Recipe;
        Assert.Equal((45.0,SheetMetalBendDirection.Down,SheetMetalBendPosition.MaterialInside),(edited.AngleDegrees,edited.Direction,edited.Position));
        Assert.Equal(2,f.Body().Geometry.Bounds.Max.Z,4);Assert.True(f.Body().Geometry.Bounds.Min.Z<-40);
        Assert.True(SameBlank(source,await f.Blank(f.Body())),"The developed blank differs from the plate's.");

        // A parameter drives the angle (radians inside, degrees in the recipe) and the K-factor.
        var angle=new CadParameter(Guid.NewGuid(),"bend",ParameterDimension.Angle,"60 deg");var k=new CadParameter(Guid.NewGuid(),"k",ParameterDimension.Scalar,"0.45");
        await f.Session.ExecuteAsync(new SetParametersCommand(new([angle,k],[new ParameterBinding(Guid.NewGuid(),angle.Id,ParameterTarget.Feature(f.Feature.Id,"Angle")),
            new ParameterBinding(Guid.NewGuid(),k.Id,ParameterTarget.Feature(f.Feature.Id,"KFactor"))])));
        var driven=(SheetMetalSketchedBendRecipe)f.Feature.Recipe;Assert.Equal(60,driven.AngleDegrees,9);Assert.Equal(.45,driven.KFactor,12);
        Assert.Equal(new[]{"Angle","BendRadius","KFactor"},ParameterTargets.All(f.Session.Snapshot).Where(t=>t.Owner==f.Feature.Id.Value).Select(t=>t.Property).ToArray());

        // Suppressed, the plate is flat again; restored, bent.
        await f.Session.ExecuteAsync(new SetFeatureSuppressionCommand(f.Feature.Id,true));
        Assert.Equal(2,f.Session.Snapshot.Bodies.Values.Single(b=>b.IsVisible&&b.PartId==f.Part).Geometry.Bounds.Max.Z,4);
        await f.Session.ExecuteAsync(new SetFeatureSuppressionCommand(f.Feature.Id,false));
        Assert.True(f.Body().Geometry.Bounds.Min.Z<-40);
    }

    /// <summary>
    /// Saved, a document with a sketched bend declares cadoryx.sheet-metal-sketched-bends.1 and is written as 0.7.28; it reads back with the
    /// same recipe and body. Without the bend neither is written; without the declaration the file is refused.
    /// </summary>
    [Fact]
    public async Task TheFileKeepsTheBendWithItsCapability()
    {
        await using var f=new Fixture();var plate=await f.AddPlate();using var files=new TestFiles();var storage=new CadDocumentStorage();
        string plain=files.PathFor("plate.cadoryx");await f.Session.SaveAsync(storage,plain);
        Assert.DoesNotContain(SheetMetalSketchedBendCapability.Name,CadoryxArchive.Manifest(plain).RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadoryxArchive.Manifest(plain).ApplicationVersion);
        await f.Bend(plate,await f.Sketch(Top,(new(40,0),new(40,60)),(new(65,0),new(65,60))),new(10,10),60,SheetMetalBendDirection.Down,SheetMetalBendPosition.MaterialOutside);
        string path=files.PathFor("bent.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalSketchedBendCapability.Name,manifest.RequiredCapabilities);Assert.Equal("0.7.28",manifest.ApplicationVersion);
        var saved=(SheetMetalSketchedBendRecipe)f.Feature.Recipe;
        using(var loaded=await storage.LoadAsync(path,f.Assets))
        {
            loaded.Snapshot.Validate();
            var feature=loaded.Snapshot.Features[f.Feature.Id];var read=Assert.IsType<SheetMetalSketchedBendRecipe>(feature.Recipe);
            Assert.Equal((saved.Sketch,saved.Plane,saved.FixedPoint,saved.AngleDegrees,saved.Direction,saved.Position,saved.BendRadius,saved.KFactor),
                (read.Sketch,read.Plane,read.FixedPoint,read.AngleDegrees,read.Direction,read.Position,read.BendRadius,read.KFactor));
            Assert.Equal(saved.Lines.ToArray(),read.Lines.ToArray());Assert.Equal(saved.Source,read.Source);
            Assert.Equal(f.Body().Geometry.VolumeMm3,loaded.Snapshot.Bodies[f.Body().Id].Geometry.VolumeMm3,6);
        }
        // Without the declaration the file is refused, not read without its bend.
        string undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=[..m.RequiredCapabilities.Where(c=>c!=SheetMetalSketchedBendCapability.Name)]});
        await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(undeclared,f.Assets));
    }
}
