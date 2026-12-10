using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;
using CadBody=Cadoryx.Db.CadBody;

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): solids converted to sheet metal, their volumes and developed blanks worked out
/// by hand (BA = θ(R + K·T); a wall is set back R·tan(θ/2) from the inner surface of its bend, (R + T)·tan(θ/2) from the outer), the
/// refusals, following a changed solid, the file and the flat DXF.
/// </summary>
public sealed class SheetMetalConversionTests
{
    private static string Key(Exception error)=>Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key;
    private static double Allowance(double r,double k,double t)=>Math.PI/2*(r+k*t);
    private static readonly Vector3d Down=new(0,0,-1);
    private static void Near(double expected,double actual,double tolerance=1e-6)=>
        Assert.True(Math.Abs(expected-actual)<=tolerance*Math.Max(1,Math.Abs(expected)),$"expected {expected}, got {actual}");

    /// <summary>
    /// The open box 100 × 60 × 40 with its bottom fixed and the four bottom edges bent (T 2, R 3, K 0.4, rips 0.5, reliefs 1 × 1): the
    /// bottom is set back s = R + T = 5 on every side (90 × 50), the front and back walls are the larger, so they run to the corners
    /// (100 wide) and the side walls stop T + gap short of them (55 wide), all 35 high. The walls run 5 past the front and back bends
    /// and 2.5 past the side bends, so each of the eight ends gets a 1 × 1 relief. The blank is a cross 160 + 2·BA by 120 + 2·BA.
    /// </summary>
    [Theory]
    [InlineData(SheetMetalReliefKind.Rectangular)]
    [InlineData(SheetMetalReliefKind.Obround)]
    [InlineData(SheetMetalReliefKind.Tear)]
    public async Task AnOpenBoxBecomesTheCrossShapedBlank(SheetMetalReliefKind relief)
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        var picks=await f.Picks();
        var recipe=picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4) with{RipGap=.5,Relief=relief,ReliefRatio=.5};
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Sheet metal"));
        var feature=f.Feature<SheetMetalConversionRecipe>();var body=f.Body;
        Assert.Equal(feature.Id,body.Producer);Assert.Equal(feature.Result,body.Geometry);Assert.Single(f.Session.Snapshot.Bodies);
        f.AssertValidSolid(body.Geometry);
        double ba=Allowance(3,.4,2);
        // Each relief takes 1 × 1, or a 1 × 0.5 slot with a half disc of radius 0.5 at its end.
        double reliefArea=relief switch{SheetMetalReliefKind.Rectangular=>1,SheetMetalReliefKind.Obround=>.5+Math.PI/8,_=>0};
        double planar=90*50+2*100*35+2*55*35-8*reliefArea;
        Near(2*planar+Math.PI/2*(2*90+2*50)*(25-9)/2,body.Geometry.VolumeMm3);
        Near(0,body.Geometry.Bounds.Min.X);Near(100,body.Geometry.Bounds.Max.X);Near(60,body.Geometry.Bounds.Max.Y);Near(40,body.Geometry.Bounds.Max.Z);Near(0,body.Geometry.Bounds.Min.Z);
        var blank=await f.Kernel.DevelopFlatPatternAsync(f.Session.Snapshot,body.Id,f.Assets);
        Assert.Equal(2,blank.ThicknessMm,9);Assert.Equal(.4,blank.KFactor,12);
        Assert.Equal(4,blank.Bends.Length);
        Assert.All(blank.Bends,b=>{Assert.Equal(90,b.AngleDegrees,6);Assert.Equal(3,b.InnerRadius,6);Assert.Equal(ba,b.Allowance,6);});
        Assert.Equal([50,50,90,90],blank.Bends.Select(b=>Math.Round(b.Length,6)).Order().ToArray());
        var (width,height)=Extents(blank);
        Assert.Equal(new[]{120+2*ba,160+2*ba}.Select(x=>Math.Round(x,6)),new[]{width,height}.Select(x=>Math.Round(x,6)).Order());
        Near(planar+280*ba,Area(blank));
        // The parameters show and drive the feature.
        Assert.Contains(ParameterTarget.Feature(feature.Id,"Thickness"),ParameterTargets.All(f.Session.Snapshot));
        Assert.Contains(ParameterTarget.Feature(feature.Id,"KFactor"),ParameterTargets.All(f.Session.Snapshot));
    }

    /// <summary>
    /// An L bracket extruded 50 from the profile (0,0) (60,0) (60,6) (6,6) (6,40) (0,40), its bottom fixed and the outer corner bent
    /// (T 2, R 1, K 0.44): with the thickness inside, the walls are set back R + T = 3 (57 and 37 long); reversed, R = 1 (59 and 39).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnLBracketBendsAtItsOuterCorner(bool reversed)
    {
        await using var f=await Fixture.Create(LBracket());
        var picks=await f.Picks();
        var recipe=picks.Recipe(new(0,-1,0),[picks.Edge(new(0,0,0),new(0,0,50))],2,1,.44) with{ReverseThickness=reversed};
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Bracket"));
        var body=f.Body;f.AssertValidSolid(body.Geometry);
        double ba=Allowance(1,.44,2),setback=reversed?1:3;
        double walls=(60-setback)+(40-setback);
        Near(2*walls*50+Math.PI/2*50*(9-1)/2,body.Geometry.VolumeMm3);
        Near(reversed?-2:0,body.Geometry.Bounds.Min.X);Near(reversed?-2:0,body.Geometry.Bounds.Min.Y);
        Near(60,body.Geometry.Bounds.Max.X);Near(40,body.Geometry.Bounds.Max.Y);
        var blank=await f.Kernel.DevelopFlatPatternAsync(f.Session.Snapshot,body.Id,f.Assets);
        var bend=Assert.Single(blank.Bends);Assert.Equal(1,bend.InnerRadius,6);Assert.Equal(ba,bend.Allowance,6);Assert.Equal(50,bend.Length,6);
        var (width,height)=Extents(blank);
        Assert.Equal(new[]{50,walls+ba}.Select(x=>Math.Round(x,6)).Order(),new[]{width,height}.Select(x=>Math.Round(x,6)).Order());
        Near(walls*50+ba*50,Area(blank));
    }

    /// <summary>
    /// The open box with the thickness outside (T 2, R 3, K 0.4, rips 0.5): the bottom is set back R = 3 (94 × 54) and lies 2 below the
    /// box; the front and back walls reach T past the corners (104 wide), the side walls stop the gap short of them (59 wide), all 37 high.
    /// </summary>
    [Fact]
    public async Task AReversedBoxKeepsTheInsideSize()
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        var picks=await f.Picks();
        var recipe=picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4) with{RipGap=.5,ReverseThickness=true};
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Sheet metal"));
        var body=f.Body;f.AssertValidSolid(body.Geometry);
        double ba=Allowance(3,.4,2),planar=94*54+2*104*37+2*59*37-8;
        Near(2*planar+Math.PI/2*(2*94+2*54)*(25-9)/2,body.Geometry.VolumeMm3);
        Near(-2,body.Geometry.Bounds.Min.X);Near(102,body.Geometry.Bounds.Max.X);Near(-2,body.Geometry.Bounds.Min.Y);Near(62,body.Geometry.Bounds.Max.Y);
        Near(-2,body.Geometry.Bounds.Min.Z);Near(40,body.Geometry.Bounds.Max.Z);
        var blank=await f.Kernel.DevelopFlatPatternAsync(f.Session.Snapshot,body.Id,f.Assets);
        Assert.Equal([54,54,94,94],blank.Bends.Select(b=>Math.Round(b.Length,6)).Order().ToArray());
        var (width,height)=Extents(blank);
        Assert.Equal(new[]{128+2*ba,168+2*ba}.Select(x=>Math.Round(x,6)),new[]{width,height}.Select(x=>Math.Round(x,6)).Order());
        Near(planar+296*ba,Area(blank));
    }

    /// <summary>The flat DXF of the converted box, read back: the cross outline 1:1 and the four bend lines on the bend layers.</summary>
    [Fact]
    public async Task TheFlatDxfOfAConvertedBoxReadsBack()
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        var picks=await f.Picks();
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4) with{RipGap=.5},"Sheet metal"));
        var blank=await f.Kernel.DevelopFlatPatternAsync(f.Session.Snapshot,f.Body.Id,f.Assets);
        using var files=new TestFiles();string path=files.PathFor("box.dxf");
        SheetMetalFlatDxf.Write(blank,DrawingCaptionLanguage.English,path);
        ACadSharp.CadDocument document;using(var stream=File.OpenRead(path))document=DxfReader.Read(stream);var entities=document.Entities.ToArray();
        var ends=entities.OfType<Line>().Where(l=>l.Layer.Name==SheetMetalFlatDxf.OutlineLayer).SelectMany(l=>new[]{l.StartPoint,l.EndPoint}).ToArray();
        double ba=Allowance(3,.4,2);
        Assert.Equal(new[]{120+2*ba,160+2*ba}.Select(x=>Math.Round(x,6)),
            new[]{ends.Max(p=>p.X)-ends.Min(p=>p.X),ends.Max(p=>p.Y)-ends.Min(p=>p.Y)}.Select(x=>Math.Round(x,6)).Order());
        var bends=entities.OfType<Line>().Where(l=>l.Layer.Name is SheetMetalFlatDxf.BendUpLayer or SheetMetalFlatDxf.BendDownLayer).ToArray();
        Assert.Equal([50,50,90,90],bends.Select(l=>Math.Round(Math.Sqrt(Math.Pow(l.EndPoint.X-l.StartPoint.X,2)+Math.Pow(l.EndPoint.Y-l.StartPoint.Y,2)),6)).Order().ToArray());
        Assert.All(entities,e=>Assert.True(e is Line or Circle or TextEntity,e.GetType().Name));
    }

    [Fact]
    public async Task PicksThatCannotBeConvertedAreRefusedWithTheReason()
    {
        await using(var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity)))
        {
            var picks=await f.Picks();
            async Task<string> Refused(SheetMetalConversionRecipe recipe)=>
                Key(await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Sheet metal"))));
            // A top edge is not reached from the bottom; a side edge with the bottom edges closes a loop of walls.
            Assert.Equal("Kernel.ConvertWallNotReached",await Refused(picks.Recipe(Down,[picks.Edge(new(0,0,40),new(100,0,40))],2,3,.4)));
            Assert.Equal("Kernel.ConvertBendsFormLoop",await Refused(picks.Recipe(Down,[..picks.EdgesOn(z:0),picks.Edge(new(0,0,0),new(0,0,40))],2,3,.4)));
            // Walls too short for the set-back.
            Assert.Equal("Kernel.ConvertWallTooSmall",await Refused(picks.Recipe(Down,picks.EdgesOn(z:0),2,40,.4)));
            Assert.Single(f.Session.Snapshot.Features);
            // A vertex is neither a face nor an edge; a stale map is refused.
            using var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets);using var map=TopologySnapshot.Create(shape);
            int vertex=Enumerable.Range(0,map.Topology.Count).First(i=>map.Topology[i].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
            Assert.Equal("Kernel.ConvertPickFaceOrEdge",Key(await Assert.ThrowsAnyAsync<Exception>(()=>
                f.Kernel.ReadConversionPickAsync(f.Session.Snapshot,f.Body.Id,vertex,map.Fingerprint,f.Assets))));
            Assert.Equal("Kernel.AssemblyBRepMapChanged",Key(await Assert.ThrowsAnyAsync<Exception>(()=>
                f.Kernel.ReadConversionPickAsync(f.Session.Snapshot,f.Body.Id,vertex,"stale",f.Assets))));
        }
        await using(var f=await Fixture.Create(LBracket()))
        {
            var picks=await f.Picks();
            // The inner corner of the bracket is concave.
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,
                picks.Recipe(new(0,1,0),[picks.Edge(new(6,6,0),new(6,6,50))],2,1,.44),"Bracket")));
            Assert.Equal("Kernel.ConvertBendEdgeConcave",Key(error));
        }
        await using(var f=await Fixture.Create(new CylinderRecipe(10,30,RigidTransform3d.Identity)))
        {
            using var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets);using var map=TopologySnapshot.Create(shape);
            var keys=new List<string>();
            for(int i=0;i<map.Topology.Count;i++)
                if(map.Topology[i].Kind is global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE)
                    try{await f.Kernel.ReadConversionPickAsync(f.Session.Snapshot,f.Body.Id,i,map.Fingerprint,f.Assets);keys.Add("");}
                    catch(Exception e){keys.Add(e.Data[CadMessage.DataKey] is CadMessage m?m.Key:e.GetType().Name+": "+e.Message);}
            // The two ends are planar; the side is not, and no edge is straight between two planar faces.
            Assert.True(keys.Count(k=>k=="")==2,string.Join(" | ",keys));Assert.Contains("Kernel.ConvertFixedFaceNotPlanar",keys);Assert.Contains("Kernel.ConvertBendEdgeNotStraight",keys);
        }
    }

    /// <summary>
    /// A channel with a 2 wide slot, walked round its outside from the top left to the slot's two sides: with the thickness outside, the
    /// plates of the slot's sides would overlap, which the volume check finds.
    /// </summary>
    [Fact]
    public async Task WallsThatWouldOverlapAreRefused()
    {
        ImmutableArray<Point2d> profile=[new(0,0),new(30,0),new(30,20),new(16,20),new(16,5),new(14,5),new(14,20),new(0,20)];
        await using var f=await Fixture.Create(new ExtrudeRecipe(new SketchProfile(profile),40,RigidTransform3d.Identity));
        var picks=await f.Picks();
        SheetMetalConversionBend At(double x,double y)=>picks.Edge(new(x,y,0),new(x,y,40));
        var recipe=picks.Recipe(new(0,1,0),[At(14,20),At(0,20),At(0,0),At(30,0),At(30,20),At(16,20)],3,1,.5) with{ReverseThickness=true};
        // Two faces face up; the one on the left of the slot is the fixed face.
        recipe=recipe with{FixedFace=picks.Face(new(0,1,0),new(7,20,20))};
        Assert.Equal("Kernel.ConvertWallsCollide",Key(await Assert.ThrowsAnyAsync<Exception>(()=>
            f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Channel")))));
        // Plates of half a millimetre leave the slot open.
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe with{Thickness=.5},"Channel"));
        f.AssertValidSolid(f.Body.Geometry);
    }

    /// <summary>
    /// Following the model: the box made longer keeps its conversion (found again by where its face and edges were); turned so that no edge
    /// faces the way the bend edges faced, it leaves the conversion out of date.
    /// </summary>
    [Fact]
    public async Task TheConversionFollowsItsSolidOrGoesOutOfDate()
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        var picks=await f.Picks();var box=f.Feature<BoxRecipe>();
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4) with{RipGap=.5},"Sheet metal"));
        await f.Session.ExecuteAsync(new RecomputeCommand(box.Id,new BoxRecipe(120,60,40,RigidTransform3d.Identity)));
        var feature=f.Feature<SheetMetalConversionRecipe>();Assert.False(feature.IsStale);
        var followed=(SheetMetalConversionRecipe)feature.Recipe;
        Assert.Equal(f.Session.Snapshot.Features[box.Id].Result,followed.Source);
        Assert.Contains(followed.Bends,b=>Math.Abs(b.Start.X-120)<1e-9&&Math.Abs(b.End.X-120)<1e-9);
        double planar=110*50+2*120*35+2*55*35-8;
        Near(2*planar+Math.PI/2*(2*110+2*50)*(25-9)/2,f.Body.Geometry.VolumeMm3);
        // Thickness edited from the tree: the same picks with new values.
        await f.Session.ExecuteAsync(new RecomputeCommand(feature.Id,followed with{Thickness=1}));
        Assert.Equal(1,((SheetMetalConversionRecipe)f.Feature<SheetMetalConversionRecipe>().Recipe).Thickness);
        // Turned by 30° about z: the bottom is still there, but no edge lies between faces facing as the bend edges' faces did.
        var turned=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new(0,0,1),Math.PI/6));
        var lost=await Assert.ThrowsAnyAsync<Exception>(async()=>
        {
            await using var g=await Fixture.Create(new BoxRecipe(120,60,40,turned));
            var turnedBox=g.Feature<BoxRecipe>();
            await g.Kernel.FollowConversionAsync((SheetMetalConversionRecipe)f.Feature<SheetMetalConversionRecipe>().Recipe,g.Session.Snapshot,turnedBox.Id,g.Assets);
        });
        Assert.Equal("Kernel.ConvertBendEdgeLost",Key(lost));
        await f.Session.ExecuteAsync(new RecomputeCommand(box.Id,new BoxRecipe(120,60,40,turned)));
        Assert.True(f.Feature<SheetMetalConversionRecipe>().IsStale);
    }

    [Fact]
    public async Task FilesKeepTheConversionAndDeclareItOnlyWhenUsed()
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        string plain=files.PathFor("plain.cadoryx");await f.Session.SaveAsync(storage,plain);
        Assert.DoesNotContain(SheetMetalConversionCapability.Name,CadoryxArchive.Manifest(plain).RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadoryxArchive.Manifest(plain).ApplicationVersion);
        var picks=await f.Picks();
        var recipe=picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4) with{RipGap=.5,Relief=SheetMetalReliefKind.Obround,ReliefRatio=.8,Corner=SheetMetalRipCorner.Underlap};
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,recipe,"Sheet metal"));
        string path=files.PathFor("converted.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalConversionCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,manifest.ApplicationVersion);
        Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        var saved=(SheetMetalConversionRecipe)f.Feature<SheetMetalConversionRecipe>().Recipe;
        using(var loaded=await storage.LoadAsync(path,f.Assets))
        {
            loaded.Snapshot.Validate();
            var read=(SheetMetalConversionRecipe)loaded.Snapshot.Features.Values.Single(x=>x.Recipe is SheetMetalConversionRecipe).Recipe;
            Assert.Equal(saved.Source,read.Source);Assert.Equal(saved.FixedFace,read.FixedFace);Assert.Equal(saved.Bends.ToArray(),read.Bends.ToArray());
            Assert.Equal((saved.Thickness,saved.BendRadius,saved.KFactor,saved.RipGap,saved.ReliefRatio,saved.Relief,saved.Corner,saved.ReverseThickness),
                (read.Thickness,read.BendRadius,read.KFactor,read.RipGap,read.ReliefRatio,read.Relief,read.Corner,read.ReverseThickness));
        }
        // Without the declaration the file is refused, not read without its conversion.
        string undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=[..m.RequiredCapabilities.Where(c=>c!=SheetMetalConversionCapability.Name)]});
        await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(undeclared,f.Assets));
    }

    [Fact]
    public async Task SheetMetalIsNotConvertedAgain()
    {
        await using var f=await Fixture.Create(new BoxRecipe(100,60,40,RigidTransform3d.Identity));
        var picks=await f.Picks();
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,picks.Recipe(Down,picks.EdgesOn(z:0),2,3,.4),"Sheet metal"));
        var again=await f.Picks();
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,
            again.Recipe(Down,[],2,3,.4) with{FixedFace=again.Faces.First(x=>x.Normal.Dot(Down)>1-1e-9)},"Again")));
        Assert.Equal("Commands.ConvertSourceIsSheetMetal",Key(error));
    }

    private static ExtrudeRecipe LBracket()=>new(new SketchProfile([new(0,0),new(60,0),new(60,6),new(6,6),new(6,40),new(0,40)]),50,RigidTransform3d.Identity);

    /// <summary>The blank's outline extents along its own axes.</summary>
    private static (double Width,double Height) Extents(SheetMetalFlatPattern blank)
    {
        var points=blank.Loops.Single(l=>l.Outer).Curves.SelectMany(c=>new[]{c.Start,c.End}).ToArray();
        return (points.Max(p=>p.X)-points.Min(p=>p.X),points.Max(p=>p.Y)-points.Min(p=>p.Y));
    }
    /// <summary>The blank's area: its outline's less its holes', lines and arcs exact (∮ x dy − y dx / 2).</summary>
    private static double Area(SheetMetalFlatPattern blank)
    {
        static double Loop(FlatPatternLoop loop)=>Math.Abs(loop.Curves.Sum(c=>c.Kind switch
        {
            FlatPatternCurveKind.Line=>(c.Start.X*c.End.Y-c.Start.Y*c.End.X)/2,
            FlatPatternCurveKind.Arc or FlatPatternCurveKind.Circle=>(c.Center.X*(c.End.Y-c.Start.Y)-c.Center.Y*(c.End.X-c.Start.X)+c.Radius*c.Radius*c.Sweep)/2,
            _=>throw new InvalidOperationException("A spline in the blank.")
        }));
        return blank.Loops.Sum(l=>l.Outer?Loop(l):-Loop(l));
    }

    /// <summary>Every planar face and straight edge of a body, read as the conversion tool reads picks.</summary>
    private sealed class Picks(List<SheetMetalConversionFace> faces,List<SheetMetalConversionBend> edges,GeometryAssetRef source,List<string> refused)
    {
        internal IReadOnlyList<SheetMetalConversionFace> Faces=>faces;
        internal SheetMetalConversionFace Face(Vector3d normal,Vector3d? near=null)=>
            faces.Where(x=>x.Normal.Dot(normal)>1-1e-9).MinBy(x=>near is {} p?(x.Point-p).Length:0)!;
        internal SheetMetalConversionBend Edge(Vector3d a,Vector3d b)=>edges.SingleOrDefault(x=>
            (x.Start-a).Length<1e-6&&(x.End-b).Length<1e-6||(x.Start-b).Length<1e-6&&(x.End-a).Length<1e-6)??
            throw new InvalidOperationException("No edge from "+a+" to "+b+" among "+string.Join("; ",edges.Select(x=>x.Start+" "+x.End))+" refused "+string.Join(" | ",refused.Distinct()));
        internal ImmutableArray<SheetMetalConversionBend> EdgesOn(double z)=>[..edges.Where(x=>Math.Abs(x.Start.Z-z)<1e-9&&Math.Abs(x.End.Z-z)<1e-9)];
        internal SheetMetalConversionRecipe Recipe(Vector3d fixedNormal,IEnumerable<SheetMetalConversionBend> bends,double t,double r,double k)=>
            new(source,Face(fixedNormal),[..bends],t,r,k);
    }

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;private set;}=null!;
        internal CadBody Body=>Session.Snapshot.Bodies.Values.Single();
        internal FeatureDefinition Feature<T>() where T:GeometryRecipe=>Session.Snapshot.Features.Values.Single(x=>x.Recipe is T);
        internal static async Task<Fixture> Create(GeometryRecipe body)
        {
            var f=new Fixture();f.Session=new(DocumentSnapshot.Create("Conversion"),f.Assets,f.Kernel,new InlineSessionDispatcher());
            try{await f.Session.ExecuteAsync(new AddBodyCommand(body,"Body"));return f;}
            catch{await f.Session.DisposeAsync();throw;}
        }
        internal async Task<Picks> Picks()
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var faces=new List<SheetMetalConversionFace>();var edges=new List<SheetMetalConversionBend>();GeometryAssetRef? source=null;var refused=new List<string>();
            for(int i=0;i<map.Topology.Count;i++)
            {
                if(map.Topology[i].Kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))continue;
                try
                {
                    var pick=await Kernel.ReadConversionPickAsync(Session.Snapshot,Body.Id,i,map.Fingerprint,Assets);source=pick.Source;
                    if(pick.Face is {} face)faces.Add(face);
                    if(pick.Edge is {} edge)edges.Add(edge);
                }
                catch(CadValidationException e){refused.Add(e.Message);}
            }
            if(source is null)throw new InvalidOperationException(string.Join(" | ",refused.Distinct()));
            return new(faces,edges,source!,refused);
        }
        internal void AssertValidSolid(GeometryAssetRef geometry)
        {
            using var shape=OcctGeometryBridge.ReadShape(geometry,Assets);
            Assert.True(shape.IsValid);Assert.True(shape.GetSelfInterferenceReport().IsClear);
            Assert.Equal(1,shape.GetTopologySummary().UniqueCounts.SolidCount);
        }
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
}
