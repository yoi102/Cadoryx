using System.Collections.Immutable;
using ACadSharp.Entities;
using ACadSharp.IO;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Dwg;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): edge flanges on straight edges of sheet-metal bodies. Volumes and blanks are
/// worked out by hand: a 90° bend of inner radius R = 1 on a 2 mm sheet adds (π/4)·((R+T)² − R²) = 2π mm³ per mm of edge, and develops to
/// BA = (π/2)(R + K·T) with K = 0.44.
/// </summary>
public sealed class SheetMetalEdgeFlangeTests
{
    private const double T=2,R=1,K=.44;
    private static readonly double BA=Math.PI/2*(R+K*T),Bend=Math.PI/4*((R+T)*(R+T)-R*R);
    private static readonly ImmutableArray<Point2d> Rectangle=[new(0,0),new(100,0),new(100,60),new(0,60)];
    /// <summary>A flat 100 × 60 plate, 2 mm thick, of a sheet with inner bend radius 1 and K-factor 0.44.</summary>
    private static SheetMetalRecipe Plate(params SheetMetalFlange[] flanges)=>new(Rectangle,T,R,K,[..flanges],RigidTransform3d.Identity);
    private static SheetMetalFlange Wall(int edge,double length)=>new(edge,length,90,SheetMetalBendDirection.Up);

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}
        internal Fixture(){Session=new(DocumentSnapshot.Create("Edge flanges"),Assets,Kernel,new InlineSessionDispatcher());}
        internal DocumentSnapshot Doc=>Session.Snapshot;
        internal async Task<BodyId> Add(GeometryRecipe recipe,string name="Sheet")
        {
            var before=Doc.Bodies.Keys.ToHashSet();await Session.ExecuteAsync(new AddBodyCommand(recipe,name));
            return Doc.Bodies.Keys.Single(id=>!before.Contains(id));
        }
        /// <summary>The edge of <paramref name="body"/> from <paramref name="a"/> to <paramref name="b"/>, picked as the tool picks it.</summary>
        internal async Task<SheetMetalFlangeEdge> Edge(BodyId body,Vector3d a,Vector3d b)
        {
            var value=Doc.Bodies[body];var feature=Doc.Features[value.Producer!.Value];
            var (fingerprint,edges)=await Kernel.SheetMetalEdgesAsync(value.Geometry,Assets);
            var found=edges.Where(e=>(e.Start-a).Length<1e-6&&(e.End-b).Length<1e-6).ToArray();
            Assert.True(found.Length==1,string.Join("; ",edges.Select(e=>$"{e.FullTopologyIndex}: {e.Start} -> {e.End} n {e.Normal} T {e.Thickness}")));var edge=found[0];
            Assert.Equal(T,edge.Thickness,9);
            var read=await Kernel.ReadSheetMetalEdgeAsync(value.Geometry,edge.FullTopologyIndex,fingerprint,Assets);Assert.Equal(edge,read);
            return new(new ExactTopologySelection(Doc.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,fingerprint,edge.FullTopologyIndex,
                HistoryShapeKind.Edge,OcctGeometryKernel.HistoryAdapterVersion),edge.Start,edge.End,edge.Normal);
        }
        internal async Task<BodyId> Flange(BodyId body,Func<GeometryAssetRef,SheetMetalEdgeFlangeRecipe> recipe)
        {
            var source=Doc.Bodies[body].Producer!.Value;
            await Session.ExecuteAsync(new AddSheetMetalEdgeFlangeCommand(body,recipe(Doc.Bodies[body].Geometry),"Edge flange"));
            return Doc.Bodies.Values.Single(b=>b.Producer is {} p&&Doc.Features[p].Recipe is SheetMetalEdgeFlangeRecipe&&Doc.Features[p].Inputs[0]==source).Id;
        }
        internal async Task<Cadoryx.Db.CadBody> FlangeBody(BodyId body,Func<GeometryAssetRef,SheetMetalEdgeFlangeRecipe> recipe){var id=await Flange(body,recipe);return Doc.Bodies[id];}
        internal FeatureDefinition EdgeFlange=>Doc.Features.Values.Single(f=>f.Recipe is SheetMetalEdgeFlangeRecipe);
        internal Task<SheetMetalFlatPattern> Blank(BodyId body)=>Kernel.DevelopFlatPatternAsync(Doc,body,Assets);
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }

    private static SheetMetalEdgeFlangeRecipe Recipe(GeometryAssetRef source,double length,params SheetMetalFlangeEdge[] edges)=>
        new(source,[..edges],length,90,R,K){LengthMeasure=EdgeFlangeLengthMeasure.Straight,Position=EdgeFlangePosition.BendOutside,
            ReliefWidth=SheetMetalEdgeFlangeRecipe.DefaultRelief(T),ReliefDepth=SheetMetalEdgeFlangeRecipe.DefaultRelief(T)};
    private static void Near(Vector3d expected,Vector3d actual)=>Assert.True((expected-actual).Length<1e-9,$"{expected} != {actual}");
    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
    /// <summary>The area inside a loop of lines and arcs (shoelace over its ends plus each arc's segment); no spline is left in a blank.</summary>
    private static double Area(FlatPatternLoop loop)
    {
        if(loop.Curves is [{Kind:FlatPatternCurveKind.Circle} circle])return Math.PI*circle.Radius*circle.Radius;
        double area=0;
        foreach(var c in loop.Curves)
        {
            Assert.True(c.Kind!=FlatPatternCurveKind.Spline,$"spline {c.Start} -> {c.End}: degree {c.Degree}, poles {string.Join(" ",c.Poles)}");
            area+=(c.Start.X*c.End.Y-c.End.X*c.Start.Y)/2;
            if(c.Kind==FlatPatternCurveKind.Arc)area+=c.Radius*c.Radius*(c.Sweep-Math.Sin(c.Sweep))/2;
        }
        return Math.Abs(area);
    }
    private static double BlankArea(SheetMetalFlatPattern blank)=>blank.Loops.Sum(l=>l.Outer?Area(l):-Area(l));
    private static (double Width,double Height) Size(SheetMetalFlatPattern blank)
    {
        var (low,high)=blank.Extent();var a=high.X-low.X;var b=high.Y-low.Y;return(Math.Max(a,b),Math.Min(a,b));
    }
    /// <summary>The blank's extent is <paramref name="a"/> by <paramref name="b"/>, either way round (its coordinates are kept to 1e-6 mm).</summary>
    private static void AssertSize(SheetMetalFlatPattern blank,double a,double b)
    {
        var (width,height)=Size(blank);Assert.Equal(Math.Max(a,b),width,5);Assert.Equal(Math.Min(a,b),height,5);
    }

    [Fact]
    public async Task AFlangeOnABaseOutlineEdgeIsTheBaseFlangesOwnFlange()
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var edge=await f.Edge(plate,new(0,0,T),new(100,0,T));
        Near(new(0,0,1),edge.Normal);Near(new(0,1,0),edge.Inward);
        var flanged=await f.Flange(plate,g=>Recipe(g,20,edge));
        var body=f.Doc.Bodies[flanged];var feature=f.EdgeFlange;
        Assert.False(feature.IsStale);Assert.Equal(feature.Id,body.Producer);Assert.Equal((R,K),SheetMetalSource.Defaults(f.Doc,flanged));
        Assert.Equal(100*60*T+100*(20*T+Bend),body.Geometry.VolumeMm3,4);
        // The base flange's own flange on that edge is the same solid.
        var own=await f.Add(Plate(Wall(0,20)),"Own");var ownBody=f.Doc.Bodies[own];
        Assert.Equal(ownBody.Geometry.VolumeMm3,body.Geometry.VolumeMm3,4);
        Assert.Equal(ownBody.Geometry.Bounds.Min.Y,body.Geometry.Bounds.Min.Y,6);Assert.Equal(ownBody.Geometry.Bounds.Max.Z,body.Geometry.Bounds.Max.Z,6);
        Assert.Equal(-(R+T),body.Geometry.Bounds.Min.Y,6);Assert.Equal(T+R+20,body.Geometry.Bounds.Max.Z,6);
        // ... and develops to the same blank: 100 by 60 + BA + 20, with one bend line of allowance BA.
        var blank=await f.Blank(flanged);var expected=await f.Blank(own);
        AssertSize(blank,Size(expected).Width,Size(expected).Height);
        AssertSize(blank,100,60+BA+20);
        Assert.Equal(100*(60+BA+20),BlankArea(blank),4);Assert.Equal(BlankArea(expected),BlankArea(blank),4);
        var bend=Assert.Single(blank.Bends);Assert.Equal(BA,bend.Allowance,6);Assert.Equal(100,bend.Length,6);Assert.Equal(90,bend.AngleDegrees,9);Assert.Equal(R,bend.InnerRadius,9);Assert.Equal(K,bend.KFactor);
    }

    /// <summary>A flange on the tip of a flange: on its outer face it turns away (Z), on its inner face back over the plate (U).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FlangesOnAFlangesTipMakeZAndUShapes(bool outer)
    {
        await using var f=new Fixture();var tray=await f.Add(Plate(Wall(0,20)));
        // The wall stands at y ∈ [−3, −1] up to z = 23.
        var edge=outer?await f.Edge(tray,new(100,-3,23),new(0,-3,23)):await f.Edge(tray,new(0,-1,23),new(100,-1,23));
        Near(new(0,outer?-1:1,0),edge.Normal);
        var body=await f.FlangeBody(tray,g=>Recipe(g,15,edge));
        Assert.Equal(100*60*T+100*(20*T+Bend)+100*(15*T+Bend),body.Geometry.VolumeMm3,4);
        // The new flange lies at z ∈ [24, 26] and reaches 3 + 15 past the wall's face.
        Assert.Equal(23+R+T,body.Geometry.Bounds.Max.Z,6);
        if(outer)Assert.Equal(-1-(T+R+15),body.Geometry.Bounds.Min.Y,6);else Assert.Equal(-3,body.Geometry.Bounds.Min.Y,6);
        var blank=await f.Blank(body.Id);
        AssertSize(blank,100.0,60+BA+20+BA+15);
        Assert.Equal(100*(60+20+15+2*BA),BlankArea(blank),4);
        Assert.Equal(2,blank.Bends.Length);Assert.All(blank.Bends,b=>Assert.Equal(BA,b.Allowance,6));
        Assert.Equal(outer?2:1,blank.Bends.Select(b=>b.Direction).Distinct().Count());
    }

    [Fact]
    public async Task AFlangeInACutoutWithOffsetsFoldsOutOfTheHole()
    {
        await using var f=new Fixture();
        var plate=await f.Add(Plate() with{Cutouts=[[new(30,20),new(70,20),new(70,40),new(30,40)]]});
        // The hole's lower side, the sheet below it: the edge runs toward −x so the sheet is on its left.
        var edge=await f.Edge(plate,new(70,20,T),new(30,20,T));
        // Over the whole side the bend would grow into the hole's ends.
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Flange(plate,g=>Recipe(g,10,edge)));
        Assert.Equal("Kernel.EdgeFlangeCollides",Key(error));
        var body=await f.FlangeBody(plate,g=>Recipe(g,10,edge) with{StartOffset=5,EndOffset=5});
        Assert.Equal(100*60*T-40*20*T+30*(10*T+Bend),body.Geometry.VolumeMm3,4);
        var blank=await f.Blank(body.Id);
        AssertSize(blank,100.0,60.0);
        Assert.Equal(2,blank.Loops.Length);
        Assert.Equal(100*60-40*20+30*(10+BA),BlankArea(blank),4);
        var bend=Assert.Single(blank.Bends);Assert.Equal(30,bend.Length,6);Assert.Equal(BA,bend.Allowance,6);
    }

    /// <summary>Material inside: the sheet is cut back by the outer setback (R + T)·tan 45° = 3 under a flange kept 10 and 20 mm from the edge's
    /// ends, and reliefs half the thickness wide reach half the thickness past the bend beside it.</summary>
    [Theory]
    [InlineData(EdgeFlangeRelief.Rectangular)]
    [InlineData(EdgeFlangeRelief.Obround)]
    public async Task OffsetsCutReliefsBesideTheBends(EdgeFlangeRelief relief)
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var edge=await f.Edge(plate,new(0,0,T),new(100,0,T));
        SheetMetalEdgeFlangeRecipe Make(GeometryAssetRef g)=>Recipe(g,20,edge) with{Position=EdgeFlangePosition.MaterialInside,
            LengthMeasure=EdgeFlangeLengthMeasure.OuterVirtualSharp,StartOffset=10,EndOffset=20,Relief=relief};
        Assert.Equal(3,Make(f.Doc.Bodies[plate].Geometry).BendStart(T),12);Assert.Equal(17,Make(f.Doc.Bodies[plate].Geometry).Wall(T),12);
        if(relief==EdgeFlangeRelief.Obround)
        {
            // 8 mm wide, the round end needs 4 mm of depth past the 3 mm the bend cuts into the sheet.
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Flange(plate,g=>Make(g) with{ReliefWidth=8,ReliefDepth=0}));
            Assert.Equal("Kernel.EdgeFlangeObroundReliefTooShort",Key(error));
        }
        var body=await f.FlangeBody(plate,Make);
        double reliefArea=relief==EdgeFlangeRelief.Rectangular?1*(3+1):1*(3+1-.5)+Math.PI*.5*.5/2;
        Assert.Equal(100*60*T-70*3*T-2*reliefArea*T+70*(17*T+Bend),body.Geometry.VolumeMm3,4);
        var blank=await f.Blank(body.Id);
        AssertSize(blank,100.0,60-3+BA+17);
        Assert.Equal(100*60-70*3-2*reliefArea+70*(17+BA),BlankArea(blank),4);
        Assert.Equal(relief==EdgeFlangeRelief.Obround?2:0,blank.Loops.Single(l=>l.Outer).Curves.Count(c=>c.Kind==FlatPatternCurveKind.Arc));
        var bend=Assert.Single(blank.Bends);Assert.Equal(70,bend.Length,6);
    }

    /// <summary>Two flanges of the feature meeting at a corner of the plate run their walls on to the corner's bisector less half the gap:
    /// at a wall offset s from the edge a wall runs on by s − g/√2, so each gains 20 · ∫₁³ (s − g/√2) ds = 20 · (4 − 2g/√2).</summary>
    [Theory]
    [InlineData(SheetMetalEdgeFlangeRecipe.DefaultMitreGap)]
    [InlineData(.5)]
    public async Task FlangesMeetingAtACornerAreMitredWithAGap(double gap)
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var first=await f.Edge(plate,new(0,0,T),new(100,0,T));var second=await f.Edge(plate,new(100,0,T),new(100,60,T));
        var body=await f.FlangeBody(plate,g=>Recipe(g,20,first,second) with{MitreGap=gap});
        Assert.Equal(100*60*T+160*(20*T+Bend)+2*20*(4-2*gap/Math.Sqrt(2)),body.Geometry.VolumeMm3,4);
        // The mitre faces cross the walls' thickness at 45°, as SOLIDWORKS cuts them; the shared Unfold develops sheets whose side faces are
        // normal to the sheet only, and refuses this body rather than give a wrong blank.
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Blank(body.Id));
        Assert.Equal("Kernel.UnfoldNotUniformSheet",Key(error));
    }

    [Fact]
    public async Task FlangesOnOppositeEdgesDevelopTogether()
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var first=await f.Edge(plate,new(0,0,T),new(100,0,T));var second=await f.Edge(plate,new(100,60,T),new(0,60,T));
        var body=await f.FlangeBody(plate,g=>Recipe(g,20,first,second));
        Assert.Equal(100*60*T+200*(20*T+Bend),body.Geometry.VolumeMm3,4);
        var blank=await f.Blank(body.Id);
        AssertSize(blank,100,60+2*(BA+20));Assert.Equal(100*(60+2*(BA+20)),BlankArea(blank),4);
        Assert.Equal(2,blank.Bends.Length);Assert.All(blank.Bends,b=>Assert.Equal(BA,b.Allowance,6));
    }

    [Fact]
    public async Task TheFlatDxfOfAnEdgeFlangeReadsBack()
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var edge=await f.Edge(plate,new(0,0,T),new(100,0,T));
        var blank=await f.Blank(await f.Flange(plate,g=>Recipe(g,20,edge)));
        using var files=new TestFiles();string path=files.PathFor("edge-flange.dxf");
        SheetMetalFlatDxf.Write(blank,DrawingCaptionLanguage.English,path);
        ACadSharp.CadDocument document;using(var stream=File.OpenRead(path))document=DxfReader.Read(stream);var entities=document.Entities.ToArray();
        var ends=entities.Where(e=>e.Layer.Name==SheetMetalFlatDxf.OutlineLayer).OfType<Line>().SelectMany(l=>new[]{l.StartPoint,l.EndPoint}).ToArray();
        double w=ends.Max(p=>p.X)-ends.Min(p=>p.X),h=ends.Max(p=>p.Y)-ends.Min(p=>p.Y);
        Assert.Equal(100,Math.Max(w,h),5);Assert.Equal(60+BA+20,Math.Min(w,h),5);
        var bend=Assert.Single(entities.OfType<Line>(),l=>l.Layer.Name is SheetMetalFlatDxf.BendUpLayer or SheetMetalFlatDxf.BendDownLayer);
        Assert.Equal(100,Math.Sqrt(Math.Pow(bend.EndPoint.X-bend.StartPoint.X,2)+Math.Pow(bend.EndPoint.Y-bend.StartPoint.Y,2)),6);
        Assert.All(entities,e=>Assert.True(e is Line or Circle or TextEntity,e.GetType().Name));
    }

    /// <summary>The plate's round cut-out comes back from the kernel as B-splines on the circle; the blank of the flanged body, developed by
    /// unfolding the body itself, shows the circle.</summary>
    [Fact]
    public async Task ARoundHoleInTheBlankIsATrueCircle()
    {
        await using var f=new Fixture();var plate=await f.Add(Plate() with{RoundCutouts=[new(new(20,30),5)]});
        int splines;
        using(var shape=OcctGeometryBridge.ReadShape(f.Doc.Bodies[plate].Geometry,f.Assets))using(var map=TopologySnapshot.Create(shape))
            splines=map.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_EDGE).Count(t=>
            {
                using var edge=map.CopySubshape(t.Selection);return edge.GetEdgeCurveSnapshot().CurveType==OCCT.GeomAbs_CurveType.GeomAbs_BSplineCurve;
            });
        var edge=await f.Edge(plate,new(0,0,T),new(100,0,T));
        var blank=await f.Blank(await f.Flange(plate,g=>Recipe(g,20,edge)));
        var hole=Assert.Single(blank.Loops,l=>!l.Outer).Curves.Single();
        Assert.Equal(FlatPatternCurveKind.Circle,hole.Kind);Assert.Equal(5,hole.Radius,6);
        // 30 from the edge the flange stands on and 20 from the plate's left side: 30 + BA + 20 from the outline's far side.
        var outline=blank.Loops.Single(l=>l.Outer).Curves;
        Assert.Contains(outline,c=>c.Kind==FlatPatternCurveKind.Line&&Math.Abs(DistanceToLine(hole.Center,c)-(30+BA+20))<1e-6);
        Assert.Contains(outline,c=>c.Kind==FlatPatternCurveKind.Line&&Math.Abs(DistanceToLine(hole.Center,c)-20)<1e-6);
        Assert.True(splines>0,"The round cut-out comes back from the kernel as B-splines; the circle in the blank is recognised from them.");
    }
    private static double DistanceToLine(Point2d p,FlatPatternCurve line)
    {
        double dx=line.End.X-line.Start.X,dy=line.End.Y-line.Start.Y;return Math.Abs((p.X-line.Start.X)*dy-(p.Y-line.Start.Y)*dx)/Math.Sqrt(dx*dx+dy*dy);
    }

    [Fact]
    public async Task ItIsSavedWithItsCapabilityAndReadBack()
    {
        await using var f=new Fixture();using var files=new TestFiles();var storage=new CadDocumentStorage();
        var plate=await f.Add(Plate());
        string plain=files.PathFor("plain.cadoryx");await f.Session.SaveAsync(storage,plain);
        Assert.DoesNotContain(SheetMetalEdgeFlangeCapability.Name,CadoryxArchive.Manifest(plain).RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadoryxArchive.Manifest(plain).ApplicationVersion);
        var first=await f.Edge(plate,new(0,0,T),new(100,0,T));var second=await f.Edge(plate,new(100,0,T),new(100,60,T));
        await f.Flange(plate,g=>Recipe(g,20,first,second) with{AngleDegrees=75,Flip=true,Position=EdgeFlangePosition.MaterialOutside,
            LengthMeasure=EdgeFlangeLengthMeasure.InnerVirtualSharp,MitreGap=.3,ReliefWidth=1.5,ReliefDepth=.75,Relief=EdgeFlangeRelief.Obround});
        string path=files.PathFor("flange.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalEdgeFlangeCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,manifest.ApplicationVersion);Assert.Equal("0.7.28",manifest.ApplicationVersion);
        using var loaded=await storage.LoadAsync(path,f.Assets);loaded.Snapshot.Validate();
        var saved=(SheetMetalEdgeFlangeRecipe)f.EdgeFlange.Recipe;var read=(SheetMetalEdgeFlangeRecipe)loaded.Snapshot.Features[f.EdgeFlange.Id].Recipe;
        Assert.Equal(saved.Edges.ToArray(),read.Edges.ToArray());Assert.Equal(saved with{Edges=read.Edges},read);
        Assert.Equal(f.Doc.Bodies.Values.Single().Geometry.VolumeMm3,loaded.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,6);
        // Without the declaration the file is refused, not read without its edge flange.
        string undeclared=files.PathFor("undeclared.cadoryx");File.Copy(path,undeclared);
        CadoryxArchive.RewriteManifest(undeclared,m=>m with{RequiredCapabilities=[..m.RequiredCapabilities.Where(c=>c!=SheetMetalEdgeFlangeCapability.Name)]});
        await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(undeclared,f.Assets));
    }

    [Fact]
    public async Task ItFollowsItsBodyAndGoesStaleWhenItsEdgeIsGone()
    {
        await using var f=new Fixture();var tray=await f.Add(Plate(Wall(0,20)));var baseFeature=f.Doc.Bodies[tray].Producer!.Value;
        var edge=await f.Edge(tray,new(100,-3,23),new(0,-3,23));
        await f.Flange(tray,g=>Recipe(g,15,edge));
        // A taller wall: the tip edge moves up and the flange goes with it.
        await f.Session.ExecuteAsync(new RecomputeCommand(baseFeature,Plate(Wall(0,25))));
        var flange=f.EdgeFlange;Assert.False(flange.IsStale);
        var moved=((SheetMetalEdgeFlangeRecipe)flange.Recipe).Edges.Single();
        Near(new(100,-3,28),moved.Start);Near(new(0,-3,28),moved.End);
        Assert.Equal(f.Doc.Features[baseFeature].Result.Revision,moved.Edge.Revision);
        var body=f.Doc.Bodies.Values.Single();Assert.Equal(28+R+T,body.Geometry.Bounds.Max.Z,6);
        Assert.Equal(100*60*T+100*(25*T+Bend)+100*(15*T+Bend),body.Geometry.VolumeMm3,4);
        // A thicker sheet: the flange is rebuilt with the thickness measured from the body.
        await f.Session.ExecuteAsync(new RecomputeCommand(baseFeature,Plate(Wall(0,25)) with{Thickness=3}));
        Assert.False(f.EdgeFlange.IsStale);
        Assert.Equal(100*60*3+100*(25*3+Math.PI/4*(4*4-1))+100*(15*3+Math.PI/4*(4*4-1)),f.Doc.Bodies.Values.Single().Geometry.VolumeMm3,4);
        // Without the wall there is no tip edge: the flange goes stale.
        await f.Session.ExecuteAsync(new RecomputeCommand(baseFeature,Plate()));
        Assert.True(f.EdgeFlange.IsStale);
        // The model tree marks it failed and says why.
        var (problem,reason)=Cadoryx.ViewModels.Toolboxes.ModelTreeFeatureProblem.Of(f.Doc,f.EdgeFlange);
        Assert.Equal(Cadoryx.ViewModels.Toolboxes.FeatureProblemKind.Error,problem);Assert.Equal(Cadoryx.Lang.Strings.Strings.FeatureProblemEdgeFlangeEdges,reason);
    }

    /// <summary>Values changed afterwards (the tool applies an edit so) rebuild the same feature on the same edges; undo gives the old ones back.</summary>
    [Fact]
    public async Task ItsValuesAreChangedInPlace()
    {
        await using var f=new Fixture();var plate=await f.Add(Plate());
        var edge=await f.Edge(plate,new(0,0,T),new(100,0,T));
        var flanged=await f.Flange(plate,g=>Recipe(g,20,edge));
        var feature=f.EdgeFlange;var recipe=(SheetMetalEdgeFlangeRecipe)feature.Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(feature.Id,recipe with{Length=30}));
        var edited=f.EdgeFlange;Assert.Equal(feature.Id,edited.Id);Assert.False(edited.IsStale);
        Assert.Equal(recipe.Edges,((SheetMetalEdgeFlangeRecipe)edited.Recipe).Edges);
        Assert.Equal(100*60*T+100*(30*T+Bend),f.Doc.Bodies[flanged].Geometry.VolumeMm3,4);
        await f.Session.UndoAsync();
        Assert.Equal(20,((SheetMetalEdgeFlangeRecipe)f.EdgeFlange.Recipe).Length);
        Assert.Equal(100*60*T+100*(20*T+Bend),f.Doc.Bodies[flanged].Geometry.VolumeMm3,4);
    }

    [Fact]
    public async Task CollisionsAndEdgesItCannotStandOnAreRefused()
    {
        await using var f=new Fixture();
        // A U flange over the plate runs into a taller wall on the far side.
        var tray=await f.Add(Plate(Wall(0,20),Wall(2,30)));
        var edge=await f.Edge(tray,new(0,-1,23),new(100,-1,23));
        var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Flange(tray,g=>Recipe(g,70,edge)));
        Assert.Contains(Key(error),new[]{"Kernel.EdgeFlangeCollides","Kernel.EdgeFlangeOverlaps"});
        // Only straight edges between a face of the sheet and a side face: not a bend's edge, nor an edge of a stale pick.
        var geometry=f.Doc.Bodies[tray].Geometry;var (fingerprint,edges)=await f.Kernel.SheetMetalEdgesAsync(geometry,f.Assets);
        int bendEdge;
        using(var shape=OcctGeometryBridge.ReadShape(geometry,f.Assets))using(var map=TopologySnapshot.Create(shape))
            bendEdge=map.Topology.Where(t=>t.Kind==OCCT.TopAbs_ShapeEnum.TopAbs_EDGE).Select(t=>t.Selection.Index).First(i=>
            {
                using var e=map.CopySubshape(map.Select(i));return e.GetEdgeCurveSnapshot().CurveType==OCCT.GeomAbs_CurveType.GeomAbs_Circle;
            });
        Assert.DoesNotContain(edges,e=>e.FullTopologyIndex==bendEdge);
        error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Kernel.ReadSheetMetalEdgeAsync(geometry,bendEdge,fingerprint,f.Assets));
        Assert.Equal("Kernel.EdgeFlangeNotSheetEdge",Key(error));
        error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Kernel.ReadSheetMetalEdgeAsync(geometry,edges[0].FullTopologyIndex,new string('0',64),f.Assets));
        Assert.Equal("Kernel.EdgeFlangePickedEdgeChanged",Key(error));
        // A flange shorter than its bend's setback is refused.
        var plate=await f.Add(Plate(),"Plate");var side=await f.Edge(plate,new(0,0,T),new(100,0,T));
        error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Flange(plate,g=>Recipe(g,2,side) with{LengthMeasure=EdgeFlangeLengthMeasure.OuterVirtualSharp}));
        Assert.Equal("Kernel.EdgeFlangeShorterThanBend",Key(error));
    }
}
