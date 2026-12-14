using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Features;

/// <summary>Patterns of features (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09) on a 60 x 60 x 5 mm plate.</summary>
public sealed class FeaturePatternTests
{
    private const double Plate=60*60*5,Square=2*2*2,Hole=Math.PI*1*1*5;

    [Fact] public async Task TwoDirectionsOfTwoSeedsAreOneFeatureWithCopiesLeftOutKeptByIdentity()
    {
        using var files=new TestFiles();await using var f=new Fixture();await f.Initialize();
        var square=await f.AddSquareCut();var hole=await f.AddHole(20,20);
        var layout=f.Linear(3,10);var second=new PatternSecondDirection(new(0,1,0),2,10,[Guid.NewGuid(),Guid.NewGuid()]);
        var recipe=f.Pattern(FeaturePatternKind.Linear,[square.Id,hole.Id])with{Layout=layout,Second=second};
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,recipe,"Grid"));
        var pattern=f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe);f.Session.Snapshot.Validate();
        Assert.Equal(Plate-6*(Square+Hole),f.Body.Geometry.VolumeMm3,4);
        Assert.Equal([hole.Id,square.Id],pattern.Inputs.ToArray());
        Assert.Null(pattern.TopologyHistory);
        var placed=(FeaturePatternRecipe)pattern.Recipe;var copies=placed.Instances(Vector3d.Zero);Assert.Equal(5,copies.Count);
        Assert.Equal(5,copies.Select(c=>c.Id).Distinct().Count());
        // Leave the far copy of the second row out, then make the first direction longer: the copy stays out, the new ones come.
        var far=copies.Single(c=>c.Motion.Translation==new Vector3d(20,10,0)).Id;
        await f.Session.ExecuteAsync(new RecomputeCommand(pattern.Id,placed with{Skipped=[far]}));
        Assert.Equal(Plate-5*(Square+Hole),f.Body.Geometry.VolumeMm3,4);
        placed=(FeaturePatternRecipe)f.Session.Snapshot.Features[pattern.Id].Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(pattern.Id,placed with{Layout=placed.Layout!.Resize(4)}));
        f.Session.Snapshot.Validate();Assert.Equal(Plate-7*(Square+Hole),f.Body.Geometry.VolumeMm3,4);
        // The seed changes: the copies follow.
        var seedRecipe=(ExtrudeRecipe)f.Session.Snapshot.Features[square.Id].Recipe;
        await f.Session.ExecuteAsync(new RecomputeCommand(square.Id,seedRecipe with{Distance=3}));
        f.Session.Snapshot.Validate();Assert.False(f.Session.Snapshot.Features[pattern.Id].IsStale);
        Assert.Equal(Plate-7*(Square*1.5+Hole),f.Body.Geometry.VolumeMm3,4);
        // Saved, the file says it carries feature patterns and is written by 0.7.26; read back, it recomputes the same.
        var storage=new CadDocumentStorage();var path=files.PathFor("patterns.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(ExtendedModelingCapability.FeaturePatterns,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.PartBasicsVersion,manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        using var loaded=await storage.LoadAsync(path,f.Assets);loaded.Snapshot.Validate();
        var saved=(FeaturePatternRecipe)f.Session.Snapshot.Features[pattern.Id].Recipe;var restored=(FeaturePatternRecipe)loaded.Snapshot.Features[pattern.Id].Recipe;
        Assert.True(saved.SameAs(restored));
        using var again=await f.Kernel.EvaluateAsync(restored,f.Assets);Assert.Equal(f.Body.Geometry.VolumeMm3,again.Geometry.VolumeMm3,4);
    }

    [Fact] public async Task SymmetricAndSeedOnlySecondDirections()
    {
        await using var f=new Fixture();await f.Initialize();var hole=await f.AddHole(10,30);
        var recipe=f.Pattern(FeaturePatternKind.Linear,[hole.Id])with{Layout=f.Linear(3,10),
            Second=new(new(0,1,0),3,8,[Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid()],Symmetric:true,SeedOnly:true)};
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,recipe,"Cross"));
        // Three along X, and the seed alone two each way along Y: 3 + 4.
        Assert.Equal(Plate-7*Hole,f.Body.Geometry.VolumeMm3,4);
    }

    [Fact] public async Task ExtrusionThroughAllIsMadeAgainAtEachCopyAroundAnAxisAndBooleanToolsAreMirrored()
    {
        await using var f=new Fixture();await f.Initialize();
        var through=await f.AddSquareCut(ExtrusionTermination.Through,x:40,y:29);
        var circular=new RepetitionRecipe(f.Body.Geometry,RepetitionKind.Circular,RigidTransform3d.Translate(30,30,0),4,0,
            Enumerable.Range(0,4).Select(_=>Guid.NewGuid()).ToImmutableArray(),RepetitionOutput.Fused,true,true);
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Circular,[through.Id])with{Layout=circular},"Around"));
        Assert.Equal(Plate-4*2*2*5,f.Body.Geometry.VolumeMm3,4);
        await f.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(4,4,10,RigidTransform3d.Translate(5,45,-2)),"Tool"));
        var tool=f.Session.Snapshot.Bodies.Values.Single(b=>b.Name=="Tool");
        await f.Session.ExecuteAsync(new BooleanCommand(BooleanOperation.Cut,[f.Body.Id,tool.Id]));
        var boolean=f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is BooleanRecipe);
        var mirror=new RepetitionRecipe(f.Body.Geometry,RepetitionKind.Mirror,new(new(30,0,0),Quaterniond.FromEulerDegrees(0,90,0)),2,0,
            [Guid.NewGuid(),Guid.NewGuid()],RepetitionOutput.Fused,true);
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Mirror,[boolean.Id])with{Layout=mirror},"Mirrored"));
        f.Session.Snapshot.Validate();Assert.Equal(Plate-16*5-2*4*4*5,f.Body.Geometry.VolumeMm3,4);
        using var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets);Assert.True(shape.GetValidationReport(true,true).IsValid);
    }

    [Fact] public async Task AMirroredHoleSeedReflectsEveryOneOfItsPositions()
    {
        await using var f=new Fixture();await f.Initialize();
        var hole=await f.AddHole(10,10,[new(10,20)]);Assert.Equal(Plate-2*Hole,f.Body.Geometry.VolumeMm3,4);
        var mirror=new RepetitionRecipe(f.Body.Geometry,RepetitionKind.Mirror,new(new(30,0,0),Quaterniond.FromEulerDegrees(0,90,0)),2,0,
            [Guid.NewGuid(),Guid.NewGuid()],RepetitionOutput.Fused,true);
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Mirror,[hole.Id])with{Layout=mirror},"Mirrored"));
        f.Session.Snapshot.Validate();Assert.Equal(Plate-4*Hole,f.Body.Geometry.VolumeMm3,4);
        using var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets);
        foreach(var (x,y) in new[]{(50.0,10.0),(50.0,20.0)})
        {
            using var probe=NativePrimitiveFixtures.CreateCylinder(1.5,5);using var move=OcctGeometryBridge.ToNative(RigidTransform3d.Translate(x,y,0));
            using var at=probe.Transformed(move);using var common=shape.Common(at);
            Assert.Equal(Math.PI*(1.5*1.5-1)*5,common.InspectVolumeProperties().Mass,4);
        }
    }

    [Fact] public async Task SketchPointsAndCentresTakeCopiesAndFollowTheSketch()
    {
        await using var f=new Fixture();await f.Initialize();var hole=await f.AddHole(20,20);
        var points=ImmutableArray.Create(new SketchPoint(SketchEntityId.New(),new(40,40)),new SketchPoint(SketchEntityId.New(),new(50,40)),
            new SketchPoint(SketchEntityId.New(),new(10,50)));
        var sketch=CadSketch.Create(f.Body.PartId,"Positions",RigidTransform3d.Translate(0,0,5))with{Points=points,
            Circles=[new SketchCircle(SketchEntityId.New(),points[2].Id,3)]};
        await f.Session.ExecuteAsync(new UpsertSketchCommand(sketch,new ManagedSketchConstraintSolver()));
        sketch=f.Session.Snapshot.Sketches[sketch.Id];
        var recipe=f.Pattern(FeaturePatternKind.Sketch,[hole.Id])with{Sketch=PatternSketchSource.From(sketch,PatternSketchSites.Both)};
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,recipe,"At points"));
        Assert.Equal(Plate-4*Hole,f.Body.Geometry.VolumeMm3,4);
        var pattern=f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe);
        // A point added to the sketch takes a copy at the next recompute.
        var added=sketch with{Points=sketch.Points.Add(new(SketchEntityId.New(),new(50,10)))};
        await f.Session.ExecuteAsync(new UpsertSketchCommand(added,new ManagedSketchConstraintSolver()));
        f.Session.Snapshot.Validate();Assert.False(f.Session.Snapshot.Features[pattern.Id].IsStale);
        Assert.Equal(Plate-5*Hole,f.Body.Geometry.VolumeMm3,4);
        Assert.Equal(4,((FeaturePatternRecipe)f.Session.Snapshot.Features[pattern.Id].Recipe).Sketch!.Sites.Length);
    }

    [Fact] public async Task TableRowsPlaceAndTurnCopiesInTheirFrame()
    {
        await using var f=new Fixture();await f.Initialize();var square=await f.AddSquareCut();
        var table=new PatternTable(RigidTransform3d.Identity,[new(Guid.NewGuid(),40,10),new(Guid.NewGuid(),50,50,Math.PI/4),new(Guid.NewGuid(),6,6)]);
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Table,[square.Id])with{Table=table},"Table"));
        // The third row is the seed's own centroid: no copy there.
        Assert.Equal(Plate-3*Square,f.Body.Geometry.VolumeMm3,4);
        using var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets);
        // The turned copy's corner points along the diagonal: a point 1.3 mm from its centre on X is cut, on the diagonal it is not.
        Assert.False(Inside(shape,new(51.3,50,4.5)));Assert.True(Inside(shape,new(50+0.95,50+0.95,4.5)));
    }

    [Theory][InlineData(1,25)][InlineData(8,9)]
    public async Task FillCutsStandardShapesWhoseFootprintStaysInsideTheMargin(double margin,int copies)
    {
        await using var f=new Fixture();await f.Initialize();
        var fill=new PatternFill(PatternFillGrid.Square,10,margin,0,PatternFillShape.Circle,4,0,Guid.NewGuid(),RigidTransform3d.Translate(30,30,5),new(30,30,5));
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Fill,[])with{Fill=fill},"Perforation"));
        Assert.Equal(Plate-copies*Math.PI*4*5,f.Body.Geometry.VolumeMm3,3);
    }

    [Fact] public async Task FillRepeatsSeedsOverTheFaceTheyAreOn()
    {
        await using var f=new Fixture();await f.Initialize();var hole=await f.AddHole(20,20);
        var fill=new PatternFill(PatternFillGrid.Square,10,0,0,PatternFillShape.Seeds,0,0,Guid.NewGuid(),RigidTransform3d.Translate(30,30,5),new(30,30,5));
        await f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,f.Pattern(FeaturePatternKind.Fill,[hole.Id])with{Fill=fill},"Fill"));
        Assert.Equal(Plate-25*Hole,f.Body.Geometry.VolumeMm3,4);
        var staggered=fill with{Grid=PatternFillGrid.Staggered};var pattern=f.Session.Snapshot.Features.Values.Single(p=>p.Recipe is FeaturePatternRecipe);
        await f.Session.ExecuteAsync(new RecomputeCommand(pattern.Id,(FeaturePatternRecipe)pattern.Recipe with{Fill=staggered}));
        f.Session.Snapshot.Validate();Assert.True(f.Body.Geometry.VolumeMm3<Plate-10*Hole);
    }

    [Fact] public async Task LocalFeaturesAndBodiesOfTheirOwnAreRefused()
    {
        await using var f=new Fixture();await f.Initialize();
        var fillet=Assert.Throws<CadValidationException>(()=>FeaturePatternRecipe.RequireRepeatable(new HistoryFilletRecipe(f.Body.Geometry,0,1)));
        Assert.Equal("Db.FeaturePatternLocalFeature",((CadMessage)fillet.Data[CadMessage.DataKey]!).Key);
        var box=Assert.Throws<CadValidationException>(()=>FeaturePatternRecipe.RequireRepeatable(new BoxRecipe(1,1,1,RigidTransform3d.Identity)));
        Assert.Equal("Db.FeaturePatternUnsupportedSeed",((CadMessage)box.Data[CadMessage.DataKey]!).Key);
        var plate=f.Session.Snapshot.Features.Values.Single();
        await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new AddFeaturePatternCommand(f.Body.Id,
            f.Pattern(FeaturePatternKind.Linear,[plate.Id])with{Layout=f.Linear(2,10)},"Refused")));
    }

    private static bool Inside(global::OCCT.TopoDS_Shape shape,Vector3d point)
    {
        using var p=new global::OCCT.gp_Pnt(point.X,point.Y,point.Z);
        using var classifier=new global::OCCT.BRepClass3d_SolidClassifier(shape);classifier.Perform(p,1e-7);
        return classifier.State()==global::OCCT.TopAbs_State.TopAbs_IN;
    }

    private sealed class Fixture:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();public OcctGeometryKernel Kernel {get;}=new();public CadDocumentSession Session {get;}
        public CadBody Body=>Session.Snapshot.Bodies.Values.Single(b=>b.Name!="Tool");
        public Fixture()=>Session=new(DocumentSnapshot.Create("Feature patterns"),Assets,Kernel,new InlineSessionDispatcher());
        public Task Initialize()=>Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(60,60,5,RigidTransform3d.Identity),"Plate"));
        public async Task<FeatureDefinition> AddSquareCut(ExtrusionTermination termination=ExtrusionTermination.Distance,double x=5,double y=5)
        {
            var body=Body;
            var options=new ExtrusionOptions(ExtrusionSide.Negative,0,ExtrusionOperation.Cut,body.Geometry,termination);
            await Session.ExecuteAsync(new AddExtrusionCommand(new(new SketchProfile([new(0,0),new(2,0),new(2,2),new(0,2)]),termination==ExtrusionTermination.Through?0:2,RigidTransform3d.Translate(x,y,5),options),
                "Square",targetBody:body.Id));
            return Session.Snapshot.Features[Body.Producer!.Value];
        }
        public async Task<FeatureDefinition> AddHole(double x,double y,ImmutableArray<Point2d> more=default)
        {
            var body=Body;
            await Session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,5),new(x,y),2,true,0){AdditionalPositions=more.IsDefault?[]:more},"Hole"));
            return Session.Snapshot.Features[Body.Producer!.Value];
        }
        public RepetitionRecipe Linear(int count,double step)=>new(Body.Geometry,RepetitionKind.Linear,RigidTransform3d.Identity,count,step,
            Enumerable.Range(0,count).Select(_=>Guid.NewGuid()).ToImmutableArray(),RepetitionOutput.Fused,true);
        /// <summary>A pattern to be refreshed by the command: the seeds' recipes and results are taken from the document.</summary>
        public FeaturePatternRecipe Pattern(FeaturePatternKind kind,ImmutableArray<FeatureId> seeds)=>
            new(Body.Geometry,kind,seeds,seeds.Select(s=>Session.Snapshot.Features[s].Recipe).ToImmutableArray(),seeds.Select(s=>Session.Snapshot.Features[s].Result).ToImmutableArray());
        private readonly FixtureLeakCheck leaks=FixtureLeakCheck.Begin();
        public async ValueTask DisposeAsync(){leaks.BeginDispose();await Session.DisposeAsync();leaks.AssertZero(("Assets.Count",Assets.Count));}
    }
}
