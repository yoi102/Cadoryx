using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.ViewModels;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Point2d=Cadoryx.Db.Features.Point2d;
using CadBody=Cadoryx.Db.CadBody;

namespace Cadoryx.Tests.Features;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the four sheet-metal features were made on four branches, each tested on
/// its own bodies. Here they are used one on another, as a user would: an open box converted to sheet metal, an edge flange on the top
/// edge of one of its walls, a dimple pressed into its bottom. Each takes the bend radius and K-factor of the sheet it is made on, the
/// flat pattern develops all of it, the chain recomputes when the conversion's bend radius changes, and the file keeps the three with
/// their capabilities. Volumes and areas are worked out by hand: T 2, K 0.44; a 90° bend of inner radius R adds (π/4)·((R+T)² − R²) per mm
/// of edge and develops to BA = (π/2)(R + K·T).
/// </summary>
public sealed class SheetMetalFeatureChainTests
{
    private const double T=2,K=.44;
    private static double BendVolume(double r)=>Math.PI/4*((r+T)*(r+T)-r*r);
    private static double Allowance(double r)=>Math.PI/2*(r+K*T);
    private static readonly Vector3d Down=new(0,0,-1);

    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;}
        internal Fixture(){Session=new(DocumentSnapshot.Create("Sheet-metal chain"),Assets,Kernel,new InlineSessionDispatcher());}
        internal DocumentSnapshot Doc=>Session.Snapshot;
        internal CadBody Body=>Assert.Single(Doc.Bodies.Values);
        internal FeatureDefinition Feature<TRecipe>() where TRecipe:GeometryRecipe=>Doc.Features.Values.Single(f=>f.Recipe is TRecipe);
        /// <summary>The fixed face facing <paramref name="normal"/> and the bend edges at height <paramref name="z"/>, as the conversion tool picks them.</summary>
        internal async Task<SheetMetalConversionRecipe> Conversion(Vector3d normal,double z,double r)
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var faces=new List<SheetMetalConversionFace>();var bends=new List<SheetMetalConversionBend>();GeometryAssetRef? source=null;
            for(int i=0;i<map.Topology.Count;i++)
            {
                if(map.Topology[i].Kind is not (global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE or global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE))continue;
                try
                {
                    var pick=await Kernel.ReadConversionPickAsync(Doc,Body.Id,i,map.Fingerprint,Assets);source=pick.Source;
                    if(pick.Face is {} face)faces.Add(face);
                    if(pick.Edge is {} edge&&Math.Abs(edge.Start.Z-z)<1e-9&&Math.Abs(edge.End.Z-z)<1e-9)bends.Add(edge);
                }
                catch(CadValidationException){}
            }
            return new(source!,faces.Single(f=>f.Normal.Dot(normal)>1-1e-9),[..bends],T,r,K);
        }
        /// <summary>The edge of the body from <paramref name="a"/> to <paramref name="b"/> (either way round), as the edge flange tool picks it.</summary>
        internal async Task<SheetMetalFlangeEdge> Edge(Vector3d a,Vector3d b)
        {
            var body=Body;var feature=Doc.Features[body.Producer!.Value];
            var (fingerprint,edges)=await Kernel.SheetMetalEdgesAsync(body.Geometry,Assets);
            var edge=Assert.Single(edges,e=>(e.Start-a).Length<1e-6&&(e.End-b).Length<1e-6||(e.Start-b).Length<1e-6&&(e.End-a).Length<1e-6);
            Assert.Equal(T,edge.Thickness,9);
            return new(new ExactTopologySelection(Doc.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,fingerprint,edge.FullTopologyIndex,
                HistoryShapeKind.Edge,OcctGeometryKernel.HistoryAdapterVersion),edge.Start,edge.End,edge.Normal);
        }
        internal Task<SheetMetalFlatPattern> Blank()=>Kernel.DevelopFlatPatternAsync(Doc,Body.Id,Assets);
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }

    /// <summary>The area inside the blank: each loop by the shoelace over its ends plus each arc's segment, holes taken away.</summary>
    private static double Area(SheetMetalFlatPattern blank)=>blank.Loops.Sum(loop=>
    {
        double area;
        if(loop.Curves is [{Kind:FlatPatternCurveKind.Circle} circle])area=Math.PI*circle.Radius*circle.Radius;
        else
        {
            area=0;
            foreach(var c in loop.Curves)
            {
                Assert.NotEqual(FlatPatternCurveKind.Spline,c.Kind);
                area+=(c.Start.X*c.End.Y-c.End.X*c.Start.Y)/2;
                if(c.Kind==FlatPatternCurveKind.Arc)area+=c.Radius*c.Radius*(c.Sweep-Math.Sin(c.Sweep))/2;
            }
            area=Math.Abs(area);
        }
        return loop.Outer?area:-area;
    });

    [Fact]
    public async Task AConvertedBoxTakesAnEdgeFlangeAndAFormDevelopsWithThemRecomputesAndIsSaved()
    {
        await using var f=new Fixture();
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(100,60,40,RigidTransform3d.Identity),"Box"));
        // The open box: bottom fixed, the four bottom edges bent with R 1, the thickness inside the solid.
        await f.Session.ExecuteAsync(new AddSheetMetalConversionCommand(f.Body.Id,await f.Conversion(Down,0,1),"Sheet metal"));
        var converted=f.Body;double convertedVolume=converted.Geometry.VolumeMm3;
        Assert.Equal((1.0,K),SheetMetalSource.Defaults(f.Doc,converted.Id));
        var convertedBlank=await f.Blank();Assert.Equal(4,convertedBlank.Bends.Length);

        // An edge flange on the outer top edge of the front wall (y = 0, 100 long): it rises from the wall's outer face, out of the box,
        // 10 straight after a bend that starts at the edge, with the sheet's bend radius and K-factor as the tool gives them.
        var defaults=SheetMetalSource.Defaults(f.Doc,converted.Id)!.Value;
        var edge=await f.Edge(new(0,0,40),new(100,0,40));Assert.Equal(-1,edge.Normal.Y,12);
        var flange=new SheetMetalEdgeFlangeRecipe(converted.Geometry,[edge],10,90,defaults.BendRadius,defaults.KFactor)
            {LengthMeasure=EdgeFlangeLengthMeasure.Straight,Position=EdgeFlangePosition.BendOutside,ReliefWidth=SheetMetalEdgeFlangeRecipe.DefaultRelief(T),ReliefDepth=SheetMetalEdgeFlangeRecipe.DefaultRelief(T)};
        await f.Session.ExecuteAsync(new AddSheetMetalEdgeFlangeCommand(converted.Id,flange,"Lip"));
        var flanged=f.Body;Assert.False(f.Feature<SheetMetalEdgeFlangeRecipe>().IsStale);
        Assert.Equal(100*(10*T+BendVolume(1)),flanged.Geometry.VolumeMm3-convertedVolume,4);
        Assert.Equal((1.0,K),SheetMetalSource.Defaults(f.Doc,flanged.Id));
        var flangedBlank=await f.Blank();
        Assert.Equal(5,flangedBlank.Bends.Length);
        Assert.Equal(100*(10+Allowance(1)),Area(flangedBlank)-Area(convertedBlank),4);

        // A dimple pressed down, out of the box, at the middle of the bottom's inner face (z = T).
        await f.Session.ExecuteAsync(new AddSheetMetalFormCommand(flanged.Id,SheetMetalFormTests.Form(flanged.Geometry,SheetMetalFormTool.Dimple,SheetMetalBendDirection.Down,new Point2d(50,30)),"Dimple"));
        var formed=f.Body;Assert.False(f.Feature<SheetMetalFormRecipe>().IsStale);double dimple=formed.Geometry.VolumeMm3-flanged.Geometry.VolumeMm3;
        Assert.NotEqual(0,dimple,6);
        // The blank keeps its outline, the five bends and the dimple's outline and centre, wherever the walk lays it down from.
        var formedBlank=await f.Blank();
        Assert.Equal(Area(flangedBlank),Area(formedBlank),4);
        Assert.Equal(flangedBlank.Bends.Select(b=>Math.Round(b.Length,6)).Order(),formedBlank.Bends.Select(b=>Math.Round(b.Length,6)).Order());
        var form=Assert.Single(formedBlank.Forms);Assert.Equal(SheetMetalFormTool.Dimple,form.Tool);Assert.NotEmpty(form.Outline);

        // The conversion's bend radius goes to 2: the walls move, the lip's edge and the dimple's face stay, and both follow.
        var conversion=f.Feature<SheetMetalConversionRecipe>();
        await f.Session.ExecuteAsync(new RecomputeCommand(conversion.Id,(SheetMetalConversionRecipe)conversion.Recipe with{BendRadius=2}));
        Assert.False(f.Feature<SheetMetalConversionRecipe>().IsStale);Assert.False(f.Feature<SheetMetalEdgeFlangeRecipe>().IsStale);Assert.False(f.Feature<SheetMetalFormRecipe>().IsStale);
        var rebuilt=await f.Blank();
        Assert.Equal(5,rebuilt.Bends.Length);Assert.Single(rebuilt.Forms);
        Assert.Equal(4,rebuilt.Bends.Count(b=>Math.Abs(b.InnerRadius-2)<1e-6));Assert.Single(rebuilt.Bends,b=>Math.Abs(b.InnerRadius-1)<1e-6);

        // The file declares the three features and reads them back.
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        string path=files.PathFor("chain.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(SheetMetalConversionCapability.Name,manifest.RequiredCapabilities);
        Assert.Contains(SheetMetalEdgeFlangeCapability.Name,manifest.RequiredCapabilities);
        Assert.Contains(SheetMetalFormCapability.Name,manifest.RequiredCapabilities);
        Assert.DoesNotContain(SheetMetalSketchedBendCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,manifest.ApplicationVersion);
        using var loaded=await storage.LoadAsync(path,f.Assets);loaded.Snapshot.Validate();
        Assert.Equal(new[]{nameof(BoxRecipe),nameof(SheetMetalConversionRecipe),nameof(SheetMetalEdgeFlangeRecipe),nameof(SheetMetalFormRecipe)},
            loaded.Snapshot.Features.Values.Select(x=>x.Recipe.GetType().Name).Order(StringComparer.Ordinal));
        var read=await f.Kernel.DevelopFlatPatternAsync(loaded.Snapshot,Assert.Single(loaded.Snapshot.Bodies.Values).Id,f.Assets);
        Assert.Equal(Area(rebuilt),Area(read),6);Assert.Equal(5,read.Bends.Length);Assert.Single(read.Forms);
    }
}
