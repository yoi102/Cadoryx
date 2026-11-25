using System.Collections.Immutable;
using System.Diagnostics;
using Cadoryx.Commands;
using Cadoryx.Commands.Assemblies;
using Cadoryx.Commands.Drawings;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Rendering;
using Xunit;
using Xunit.Abstractions;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Storage;

[CollectionDefinition("Performance",DisableParallelization=true)]
public sealed class PerformanceCollection;

/// <summary>
/// Fixed samples measured without a window. The limits are far above what a quiet machine needs: they catch work that grows faster than the sample, not
/// small differences. The measured times are written to the test output.
/// </summary>
[Collection("Performance")][Trait("Category","Performance")]
public sealed class PerformanceSampleTests(ITestOutputHelper output)
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static CadDocumentSession Session(string name)=>new(DocumentSnapshot.Create(name),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
    private double Measure(string what,Action work){var clock=Stopwatch.StartNew();work();return Done(what,clock);}
    private async Task<double> Measure(string what,Func<Task> work){var clock=Stopwatch.StartNew();await work();return Done(what,clock);}
    private double Done(string what,Stopwatch clock){double s=clock.Elapsed.TotalSeconds;output.WriteLine(FormattableString.Invariant($"{what}: {s:0.000} s"));return s;}
    private static void Below(double seconds,double limit,string what)=>Assert.True(seconds<limit,FormattableString.Invariant($"{what} took {seconds:0.0} s, more than {limit:0} s."));

    [Fact]
    public async Task ManyBodiesAreAddedSavedOpenedAndUndone()
    {
        const int count=300;await using var session=Session("Bodies");
        async Task Add(int from,int to){for(int i=from;i<to;i++)await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10+i%7,10,10,RigidTransform3d.Translate(20*(i%20),20*(i/20),0)),"B"+i));}
        double first=await Measure("first 100 bodies",()=>Add(0,100)),second=await Measure("next 100",()=>Add(100,200)),third=await Measure("last 100",()=>Add(200,count));
        Below(first+second+third,120,"Adding 300 bodies");
        // Copying a growing document may cost a little more each time, but not in proportion to everything before it.
        Assert.True(third<Math.Max(1,first)*5,FormattableString.Invariant($"The last 100 bodies took {third:0.00} s after {first:0.00} s for the first 100."));
        using var files=new TestFiles();string path=files.PathFor("bodies.cadoryx");
        Below(await Measure("save",()=>session.SaveAsync(new CadDocumentStorage(),path)),60,"Saving 300 bodies");
        output.WriteLine($"file: {new FileInfo(path).Length/1024} KiB");
        Below(await Measure("open",async ()=>{using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());Assert.Equal(count,loaded.Snapshot.Bodies.Count);}),60,"Opening 300 bodies");
        Below(await Measure("50 undo and redo steps",async ()=>{for(int i=0;i<50;i++)await session.UndoAsync();for(int i=0;i<50;i++)await session.RedoAsync();}),30,"Undo and redo");
        Assert.Equal(count,session.Snapshot.Bodies.Count);
    }

    [Fact]
    public async Task AThousandInstancesOfOnePartShareItsGeometry()
    {
        await using var session=Session("Instances");await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Box"));
        var document=session.Snapshot;var root=new OccurrencePath(document.Id,[]);var part=document.Definitions.Values.OfType<PartDefinition>().Single(p=>p.Bodies.Length>0);
        double insert=Measure("1000 inserts",()=>{for(int i=0;i<1000;i++)document=Apply(AssemblyOccurrenceCommands.Insert(root,part.Id,ComponentSlotId.New(),"I"+i,RigidTransform3d.Translate(20*(i%40)+20,20*(i/40),0)),document);});
        Below(insert,60,"Inserting 1000 instances");
        CadScene? scene=null;Below(Measure("scene",()=>scene=CadScene.FromDocument(document)),10,"Building the scene");
        Assert.True(scene!.Items.Length>=1000);Assert.Single(scene.Items.Select(i=>i.Geometry.AssetId).Distinct());
        Below(Measure("validation",document.Validate),20,"Validating the document");

        DocumentSnapshot Apply(ICadDocumentCommand command,DocumentSnapshot on)=>command.PrepareAsync(new(on,0,session.Assets,Kernel),default).GetAwaiter().GetResult().Snapshot;
    }

    [Fact]
    public async Task ALongFeatureChainIsRebuiltFromItsFirstFeature()
    {
        const int holes=40;await using var session=Session("Chain");await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(220,120,10,RigidTransform3d.Identity),"Plate"));
        double build=await Measure("40 holes",async ()=>
        {
            for(int i=0;i<holes;i++)
            {
                var body=session.Snapshot.Bodies.Values.Single();
                await session.ExecuteAsync(new AddHoleCommand(body.Id,new(body.Geometry,RigidTransform3d.Translate(0,0,10),new(10+20*(i%10),10+20*(i/10)),6,true,0),"H"+i));
            }
        });
        Below(build,240,"Building 40 holes");
        var plate=session.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe);
        Below(await Measure("rebuild",()=>session.ExecuteAsync(new RecomputeCommand(plate.Id,new BoxRecipe(230,120,10,RigidTransform3d.Identity)))),240,"Rebuilding 40 holes");
        Assert.Equal((230*120-holes*9*Math.PI)*10,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,2);
        var sheet=DrawingSheetTemplate.Create("A");await session.ExecuteAsync(TechnicalDrawingCommands.AddSheet(sheet));
        Below(await Measure("drawing view",()=>session.ExecuteAsync(TechnicalDrawingCommands.AddView(sheet.Id,Guid.NewGuid(),"Top",DrawingViewKind.Top,new(130,100),.5))),120,"Projecting the plate");
    }

    /// <summary>A large assembly of the user, named in CADORYX_LARGE_STEP and only read; skipped when it is not named. Its name and contents are not written anywhere.</summary>
    [LargeModelFact]
    public async Task ALargeImportedAssemblyIsReadSavedOpenedAndExported()
    {
        var source=Environment.GetEnvironmentVariable("CADORYX_LARGE_STEP")!;output.WriteLine($"file: {new FileInfo(source).Length/1024/1024} MiB");
        using var files=new TestFiles();var assets=new MemoryAssetStore();LoadedDocument? loaded=null;
        try
        {
            await Measure("import",async ()=>loaded=await Kernel.ImportAsync(source,assets));var snapshot=loaded!.Snapshot;snapshot.Validate();
            int faces=0;foreach(var geometry in snapshot.Bodies.Values.Select(b=>b.Geometry).Distinct()){using var shape=OcctGeometryBridge.ReadShape(geometry,assets);faces+=shape.GetTopologySummary().UniqueCounts.FaceCount;}
            output.WriteLine($"parts {snapshot.Definitions.Values.OfType<PartDefinition>().Count()}, bodies {snapshot.Bodies.Count}, occurrences {snapshot.EnumerateOccurrences().Count()}, faces {faces}, kinds {string.Join(" ",snapshot.Bodies.Values.GroupBy(b=>b.Geometry.Kind).Select(g=>g.Key+"="+g.Count()))}");
            CadScene? scene=null;Measure("scene",()=>scene=CadScene.FromDocument(snapshot));Assert.NotEmpty(scene!.Items);
            await using var session=new CadDocumentSession(snapshot,assets,Kernel,new InlineSessionDispatcher());string path=files.PathFor("large.cadoryx");
            await Measure("save",()=>session.SaveAsync(new CadDocumentStorage(),path));output.WriteLine($"saved: {new FileInfo(path).Length/1024/1024} MiB");
            await Measure("open",async ()=>{using var again=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());Assert.Equal(snapshot.Bodies.Count,again.Snapshot.Bodies.Count);});
            var step=files.PathFor("large.step");await Measure("export",async ()=>await Kernel.ExportAsync(session.Snapshot,assets,step,new CadExportOptions()));
            var target=session.Snapshot.Definitions.Values.OfType<PartDefinition>().First().Id;await Measure("add a body, undo",async ()=>{await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,10,10,RigidTransform3d.Identity),"Box",target));await session.UndoAsync();});
            output.WriteLine($"memory: {Process.GetCurrentProcess().PeakWorkingSet64/1024/1024} MiB at most");
        }
        finally{loaded?.Dispose();}
    }
}

public sealed class LargeModelFactAttribute:FactAttribute
{
    public LargeModelFactAttribute(){if(Environment.GetEnvironmentVariable("CADORYX_LARGE_STEP") is not {Length:>0} path||!File.Exists(path))Skip="CADORYX_LARGE_STEP names no file.";}
}
