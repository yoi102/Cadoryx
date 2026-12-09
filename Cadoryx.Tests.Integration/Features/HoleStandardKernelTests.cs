using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>Slots, tapered pilots, new thread sizes and threads on a picked cylinder, cut by the kernel (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2).</summary>
public sealed class HoleStandardKernelTests
{
    private const double Tolerance=.002;
    private static double SlotArea(double length,double width)=>(length-width)*width+Math.PI*width*width/4;
    /// <summary>The groove a 60° internal thread opens round a pilot: flanks at 60° and a P/8 flat at the major diameter.</summary>
    private static double InternalGroove(double major,double pilot,double pitch,double length)
    {
        double r=major/2,p=pilot/2;
        return Math.Tau*length/pitch*((pitch/16+r/Math.Sqrt(3))*(r*r-p*p)-2/(3*Math.Sqrt(3))*(r*r*r-p*p*p));
    }
    /// <summary>
    /// The groove a 60° external thread cuts in a shaft of its major diameter: at radius ρ above the basic minor radius a it is
    /// P/4 + 2(ρ - a)/√3 wide along the axis, so each turn removes 2π ∫ ρ w(ρ) dρ from a to the major radius.
    /// </summary>
    private static double ExternalGroove(double major,double pitch,double length)
    {
        double m=major/2,a=m-5*Math.Sqrt(3)*pitch/16;
        double integral=(pitch/4-2*a/Math.Sqrt(3))*(m*m-a*a)/2+2/(3*Math.Sqrt(3))*(m*m*m-a*a*a);
        return Math.Tau*length/pitch*integral;
    }

    [Theory][InlineData(true,0)][InlineData(false,0)][InlineData(true,1)][InlineData(false,2)]
    public async Task SlotsAreCutExactlyPlainCounterboredOrCountersunk(bool through,int head)
    {
        await using var f=await Fixture.Create(new BoxRecipe(60,40,10,RigidTransform3d.Identity));
        double width=6.6,length=20,depth=through?10:5;
        var recipe=new HoleRecipe(f.Body.Geometry,RigidTransform3d.Translate(0,0,10),new(30,20),width,through,through?0:5){SlotLength=length,SlotAngle=Math.PI/6};
        double removed=SlotArea(length,width)*depth;
        if(head==1)
        {
            recipe=recipe with{Head=HoleHead.Counterbore,HeadDiameter=11,HeadDepth=3};
            removed+=(SlotArea(length+11-width,11)-SlotArea(length,width))*3;
        }
        else if(head==2)
        {
            recipe=recipe with{Head=HoleHead.Countersink,HeadDiameter=13.4,HeadAngle=Math.PI/2};
            double big=6.7,small=3.3,h=recipe.RecessDepth,straight=length-width;
            double recess=Math.PI*h/3*(big*big+big*small+small*small)+straight*h*(big+small);
            removed+=recess-SlotArea(length,width)*h;
        }
        await f.Session.ExecuteAsync(new AddHoleCommand(f.Body.Id,recipe,"Slot"));
        var hole=f.Feature<HoleRecipe>();
        Assert.InRange(Math.Abs(hole.Result.VolumeMm3-(24000-removed)),0,Tolerance);
        f.AssertValidSolid(hole.Result);
        using(var again=await f.Kernel.EvaluateAsync(recipe,f.Assets))Assert.Contains(again.Diagnostics,d=>d.Code=="HISTORY.UNSUPPORTED");
    }

    [Fact] public async Task ASlotFollowsItsLengthAndAngleWhenEdited()
    {
        await using var f=await Fixture.Create(new BoxRecipe(60,40,10,RigidTransform3d.Identity));
        var recipe=new HoleRecipe(f.Body.Geometry,RigidTransform3d.Translate(0,0,10),new(30,20),6.6){SlotLength=20};
        await f.Session.ExecuteAsync(new AddHoleCommand(f.Body.Id,recipe,"Slot"));var hole=f.Feature<HoleRecipe>();
        await f.Session.ExecuteAsync(new RecomputeCommand(hole.Id,(HoleRecipe)hole.Recipe with{SlotLength=30,SlotAngle=Math.PI/2}));
        hole=f.Feature<HoleRecipe>();Assert.InRange(Math.Abs(hole.Result.VolumeMm3-(24000-SlotArea(30,6.6)*10)),0,Tolerance);
        // Turned square to the 40 mm side, a 50 mm slot leaves the part.
        await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new RecomputeCommand(hole.Id,(HoleRecipe)hole.Recipe with{SlotLength=50})));
        Assert.Contains(ParameterTarget.Feature(hole.Id,"SlotLength"),ParameterTargets.All(f.Session.Snapshot));
    }

    [Theory][InlineData("Rc 1/4")][InlineData("1/4-18 NPT")][InlineData("Rc 1/2")]
    public async Task TaperedPilotsOpenOneSixteenthAlongTheirDepth(string size)
    {
        await using var f=await Fixture.Create(new BoxRecipe(40,40,30,RigidTransform3d.Identity));
        var thread=ThreadCatalogs.Find(ThreadCatalogs.Pipe,size);double pilot=thread.PilotMm!.Value,depth=20;
        var recipe=new HoleRecipe(f.Body.Geometry,RigidTransform3d.Translate(0,0,30),new(20,20),pilot,false,depth,
            Thread:MetricThreadHoles.Create(thread,through:false,depthMm:15));
        await f.Session.ExecuteAsync(new AddHoleCommand(f.Body.Id,recipe,"Pipe"));
        var hole=f.Feature<HoleRecipe>();double top=pilot/2,bottom=top-depth/32;
        Assert.InRange(Math.Abs(hole.Result.VolumeMm3-(48000-Math.PI*depth/3*(top*top+top*bottom+bottom*bottom))),0,Tolerance);
        f.AssertValidSolid(hole.Result);
        Assert.Equal(size,((HoleRecipe)hole.Recipe).Thread!.Designation);
    }

    [Theory][InlineData("1/4-20 UNC")][InlineData("#10-32 UNF")][InlineData("M8x1")][InlineData("M20")]
    public async Task ModeledHolesOfTheNewSizesCutTheirGroove(string size)
    {
        var thread=ThreadCatalogs.All.Single(s=>s.Size==size&&s.Series is not (ThreadSeries.G or ThreadSeries.Rp));
        double height=Math.Round(6*thread.PitchMm,6),pilot=thread.PilotMm!.Value;
        await using var f=await Fixture.Create(new BoxRecipe(40,40,height,RigidTransform3d.Identity));
        var recipe=new HoleRecipe(f.Body.Geometry,RigidTransform3d.Translate(0,0,height),new(20,20),pilot,
            Thread:MetricThreadHoles.Create(thread,representation:ThreadHoleRepresentation.Modeled));
        await f.Session.ExecuteAsync(new AddHoleCommand(f.Body.Id,recipe,"Tapped"));
        var hole=f.Feature<HoleRecipe>();
        double expected=40*40*height-Math.PI*pilot*pilot/4*height-InternalGroove(thread.MajorMm,pilot,thread.PitchMm,height);
        Assert.InRange(Math.Abs(hole.Result.VolumeMm3-expected),0,Tolerance);
        f.AssertValidSolid(hole.Result);
    }

    [Fact] public async Task TheFaceReaderFindsAShaftAndStartsAtTheNearerEnd()
    {
        await using var f=await Fixture.Create(new CylinderRecipe(5,30,RigidTransform3d.Identity));
        var top=await f.ReadFace(new(5,0,29));
        Assert.True(top.External);Assert.Equal(10,top.DiameterMm,9);Assert.Equal(30,top.LengthMm,9);
        Assert.Equal(30,top.Start.Z,9);Assert.Equal(-1,top.Direction.Z,9);
        var bottom=await f.ReadFace(new(5,0,1));Assert.Equal(0,bottom.Start.Z,9);Assert.Equal(1,bottom.Direction.Z,9);
        Assert.Equal(["M10","M10x1","M10x1.25"],ThreadCatalogs.Fitting(top.DiameterMm,true).Select(s=>s.Size).Order());
    }

    [Theory][InlineData("M10x1.25",ThreadHand.Right)][InlineData("M10",ThreadHand.Left)]
    public async Task AModeledExternalThreadIsCutFromTheShaft(string size,ThreadHand hand)
    {
        await using var f=await Fixture.Create(new CylinderRecipe(5,30,RigidTransform3d.Identity));
        var face=await f.ReadFace(new(5,0,29));var thread=ThreadCatalogs.Find(ThreadCatalogs.Metric,size);
        var recipe=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,face.DiameterMm,true,
            MetricThreadHoles.Create(thread,hand,false,15,ThreadHoleRepresentation.Modeled,external:true));
        await f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,recipe,"Thread"));
        var feature=f.Feature<ThreadFeatureRecipe>();
        Assert.InRange(Math.Abs(feature.Result.VolumeMm3-(Math.PI*25*30-ExternalGroove(10,thread.PitchMm,15))),0,Tolerance);
        f.AssertValidSolid(feature.Result);
        Assert.Equal(feature.Result,f.Session.Snapshot.Bodies.Values.Single().Geometry);
        // The thread's length is a parameter target, and a longer thread is cut again.
        Assert.Contains(ParameterTarget.Feature(feature.Id,"Length"),ParameterTargets.All(f.Session.Snapshot));
        await f.Session.ExecuteAsync(new RecomputeCommand(feature.Id,recipe with{Thread=recipe.Thread with{DepthMm=20}}));
        feature=f.Feature<ThreadFeatureRecipe>();
        Assert.InRange(Math.Abs(feature.Result.VolumeMm3-(Math.PI*25*30-ExternalGroove(10,thread.PitchMm,20))),0,Tolerance);
    }

    [Fact] public async Task AModeledInternalThreadIsCutInAPlainHole()
    {
        await using var f=await Fixture.Create(new BoxRecipe(40,40,10,RigidTransform3d.Identity));
        var thread=ThreadCatalogs.Find(ThreadCatalogs.Metric,"M10x1.25");
        await f.Session.ExecuteAsync(new AddHoleCommand(f.Body.Id,new(f.Body.Geometry,RigidTransform3d.Translate(0,0,10),new(20,20),8.75),"Pilot"));
        var face=await f.ReadFace(new(24.375,20,9));Assert.False(face.External);Assert.Equal(8.75,face.DiameterMm,9);
        Assert.Contains(thread,ThreadCatalogs.Fitting(face.DiameterMm,false));
        var recipe=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,face.DiameterMm,false,
            MetricThreadHoles.Create(thread,ThreadHand.Right,false,10,ThreadHoleRepresentation.Modeled));
        await f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,recipe,"Thread"));
        var feature=f.Feature<ThreadFeatureRecipe>();
        double expected=16000-Math.PI*8.75*8.75/4*10-InternalGroove(10,8.75,1.25,10);
        Assert.InRange(Math.Abs(feature.Result.VolumeMm3-expected),0,Tolerance);
        f.AssertValidSolid(feature.Result);
    }

    [Fact] public async Task ASymbolicThreadKeepsTheBodyAndFollowsItsSource()
    {
        var g=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 3/8");double r=g.MajorMm/2;
        await using var f=await Fixture.Create(new CylinderRecipe(r,40,RigidTransform3d.Identity));
        var face=await f.ReadFace(new(r,0,39));
        Assert.Equal(g.MajorMm,face.DiameterMm,6);Assert.Contains(g,ThreadCatalogs.Fitting(face.DiameterMm,true));
        var recipe=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,g.MajorMm,true,MetricThreadHoles.Create(g,ThreadHand.Right,false,12,external:true));
        var source=f.Body.Geometry;
        await f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,recipe,"Pipe thread"));
        var feature=f.Feature<ThreadFeatureRecipe>();
        Assert.Equal(source.VolumeMm3,feature.Result.VolumeMm3,6);
        using(var again=await f.Kernel.EvaluateAsync(recipe,f.Assets))Assert.Contains(again.Diagnostics,d=>d.Code=="THREAD.SYMBOLIC");
        Assert.Equal("G 3/8",((ThreadFeatureRecipe)feature.Recipe).Thread.Designation);
        // A longer shaft keeps the thread from its top: the source is recomputed and the thread finds its face again.
        var shaft=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is CylinderRecipe);
        await f.Session.ExecuteAsync(new RecomputeCommand(shaft.Id,new CylinderRecipe(r,50,RigidTransform3d.Translate(0,0,-10))));
        feature=f.Feature<ThreadFeatureRecipe>();Assert.False(feature.IsStale);
        Assert.Equal(Math.PI*r*r*50,feature.Result.VolumeMm3,3);
        // A shaft too short for the thread refuses it.
        await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new RecomputeCommand(shaft.Id,new CylinderRecipe(r,5,RigidTransform3d.Translate(0,0,35)))));
    }

    [Fact] public async Task WrongFacesAndRunOffThreadsAreRefused()
    {
        await using var f=await Fixture.Create(new CylinderRecipe(5,10,RigidTransform3d.Identity));
        using(var shape=OcctGeometryBridge.ReadShape(f.Body.Geometry,f.Assets))using(var map=TopologySnapshot.Create(shape))
        {
            int planar=Enumerable.Range(0,map.Topology.Count).First(i=>map.Topology[i].Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE&&
                !f.IsThreadFace(i,map.Fingerprint));
            var error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Kernel.ReadThreadFaceAsync(f.Body.Geometry,planar,map.Fingerprint,new(0,0,10),f.Assets));
            Assert.Equal("Kernel.ThreadFaceNotCompleteCylinder",Key(error));
            error=await Assert.ThrowsAnyAsync<Exception>(()=>f.Kernel.ReadThreadFaceAsync(f.Body.Geometry,planar,"stale",new(0,0,10),f.Assets));
            Assert.Equal("Kernel.ThreadPickedFaceChanged",Key(error));
        }
        var face=await f.ReadFace(new(5,0,9));var thread=ThreadCatalogs.Find(ThreadCatalogs.Metric,"M10");
        var tooLong=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,10,true,MetricThreadHoles.Create(thread,ThreadHand.Right,false,12,external:true));
        var gone=await Assert.ThrowsAnyAsync<Exception>(()=>f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,tooLong,"Thread")));
        Assert.Equal("Kernel.ThreadFaceGone",Key(gone));
        var wrongSide=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,8.5,false,MetricThreadHoles.Create(thread,ThreadHand.Right,false,5));
        Assert.Equal("Kernel.ThreadFaceGone",Key(await Assert.ThrowsAnyAsync<Exception>(()=>
            f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,wrongSide,"Thread")))));
        Assert.Single(f.Session.Snapshot.Features);
    }

    [Fact] public async Task FilesKeepSlotsSeatsAndThreadsAndDeclareThemOnlyWhenUsed()
    {
        await using var f=await Fixture.Create(new CylinderRecipe(5,30,RigidTransform3d.Identity));
        using var files=new TestFiles();var storage=new CadDocumentStorage(threadVerifier:f.Kernel);
        string plain=files.PathFor("plain.cadoryx");await f.Session.SaveAsync(storage,plain);
        var before=CadoryxArchive.Manifest(plain);
        Assert.DoesNotContain(ExtendedModelingCapability.HoleStandards,before.RequiredCapabilities);
        Assert.NotEqual(ExtendedModelingCapability.PartBasicsVersion,before.ApplicationVersion);
        var face=await f.ReadFace(new(5,0,29));
        var recipe=new ThreadFeatureRecipe(f.Body.Geometry,face.Frame,10,true,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M10x1.25"),ThreadHand.Left,false,10,ThreadHoleRepresentation.Modeled,external:true));
        await f.Session.ExecuteAsync(new AddThreadFeatureCommand(f.Body.Id,recipe,"Thread"));
        string path=files.PathFor("thread.cadoryx");await f.Session.SaveAsync(storage,path);
        var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(ExtendedModelingCapability.HoleStandards,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.PartBasicsVersion,manifest.ApplicationVersion);
        var feature=f.Feature<ThreadFeatureRecipe>();
        using(var loaded=await storage.LoadAsync(path,f.Assets))
        {
            Assert.Equal(feature.Recipe,loaded.Snapshot.Features[feature.Id].Recipe);Assert.Equal(feature.Result,loaded.Snapshot.Features[feature.Id].Result);
        }
        // A file that hides the capability is refused.
        string hidden=files.PathFor("hidden.cadoryx");File.Copy(path,hidden);
        CadoryxArchive.RewriteManifest(hidden,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(ExtendedModelingCapability.HoleStandards)});
        int held=f.Assets.Count;await Assert.ThrowsAnyAsync<Exception>(()=>storage.LoadAsync(hidden,f.Assets));Assert.Equal(held,f.Assets.Count);
    }

    private static string? Key(Exception error)=>(error.Data[CadMessage.DataKey] as CadMessage)?.Key;
    private sealed class Fixture:IAsyncDisposable
    {
        internal MemoryAssetStore Assets {get;}=new();internal OcctGeometryKernel Kernel {get;}=new();
        internal CadDocumentSession Session {get;private set;}=null!;
        internal CadBody Body=>Session.Snapshot.Bodies.Values.Single();
        internal FeatureDefinition Feature<T>() where T:GeometryRecipe=>Session.Snapshot.Features.Values.Single(x=>x.Recipe is T);
        internal static async Task<Fixture> Create(GeometryRecipe body)
        {
            var f=new Fixture();f.Session=new(DocumentSnapshot.Create("Part basics"),f.Assets,f.Kernel,new InlineSessionDispatcher());
            try{await f.Session.ExecuteAsync(new AddBodyCommand(body,"Body"));return f;}
            catch{await f.Session.DisposeAsync();throw;}
        }
        internal bool IsThreadFace(int index,string fingerprint)
        {
            try{Kernel.ReadThreadFaceAsync(Body.Geometry,index,fingerprint,new(0,0,0),Assets).GetAwaiter().GetResult();return true;}
            catch(Exception){return false;}
        }
        /// <summary>The cylindrical face nearest the click, read as the thread tool reads a pick.</summary>
        internal async Task<ThreadFace> ReadFace(Vector3d click)
        {
            using var shape=OcctGeometryBridge.ReadShape(Body.Geometry,Assets);using var map=TopologySnapshot.Create(shape);
            var found=new List<ThreadFace>();
            for(int i=0;i<map.Topology.Count;i++)
            {
                if(map.Topology[i].Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)continue;
                try{found.Add(await Kernel.ReadThreadFaceAsync(Body.Geometry,i,map.Fingerprint,click,Assets));}
                catch(Exception e) when(Key(e)=="Kernel.ThreadFaceNotCompleteCylinder"){}
            }
            return found.MinBy(face=>Math.Abs((click-face.Start).Cross(face.Direction).Length-face.DiameterMm/2))!;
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
