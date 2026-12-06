using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Kernel.Occt;
using Cadoryx.Kernel.Occt.Workers;
using Xunit;

namespace Cadoryx.Tests.Native;

/// <summary>
/// The native drawing and thread workers answer when reflection-based JSON is off in the worker process, as it is in the Avalonia
/// application (its runtime configuration sets JsonSerializer.IsReflectionEnabledByDefault and RuntimeFeature.IsDynamicCodeSupported to
/// false, and it is its own worker). The worker here is Cadoryx.Cli.dll started through dotnet exec with such a configuration; the host
/// side is this test process, with the generated metadata when CADORYX_JSON_SOURCE_GENERATION_ONLY=1 and the reflection-based one
/// otherwise, which must read each other's files. Before the kernel's worker JSON had generated metadata such a worker failed before
/// writing its answer ("Native drawing payload is missing").
/// </summary>
[Collection("IsolatedNativeDeadlines")]
public sealed class ReflectionFreeWorkerTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>A launcher the executors start as their worker executable: Cadoryx.Cli.dll with reflection-based JSON and dynamic code off.</summary>
    private sealed class ReflectionFreeWorker:IDisposable
    {
        private readonly TestFiles files=new();
        internal string Executable {get;}
        internal ReflectionFreeWorker()
        {
            string baseDirectory=AppContext.BaseDirectory;
            var config=JsonNode.Parse(File.ReadAllText(Path.Combine(baseDirectory,"Cadoryx.Cli.runtimeconfig.json")))!.AsObject();
            var properties=config["runtimeOptions"]!.AsObject()["configProperties"] as JsonObject??new JsonObject();
            properties["System.Text.Json.JsonSerializer.IsReflectionEnabledByDefault"]=false;
            properties["System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported"]=false;
            config["runtimeOptions"]!.AsObject()["configProperties"]=properties;
            string configPath=files.PathFor("reflection-free.runtimeconfig.json");File.WriteAllText(configPath,config.ToJsonString());
            // The executors give their worker only the system PATH, so the launcher names dotnet by its full path.
            string dotnet=Path.GetFullPath(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(),"..","..","..","dotnet.exe"));
            Assert.True(File.Exists(dotnet),dotnet);
            Executable=files.PathFor("reflection-free-worker.cmd");
            File.WriteAllText(Executable,string.Create(CultureInfo.InvariantCulture,
                $"@\"{dotnet}\" exec --runtimeconfig \"{configPath}\" --depsfile \"{Path.Combine(baseDirectory,"Cadoryx.Cli.deps.json")}\" \"{Path.Combine(baseDirectory,"Cadoryx.Cli.dll")}\" %*\r\n@exit /b %ERRORLEVEL%\r\n"));
        }
        public void Dispose()=>files.Dispose();
    }

    [Theory][InlineData(DrawingViewKind.Front)][InlineData(DrawingViewKind.Section)]
    public async Task TheDrawingWorkerProjectsWithoutReflectionBasedJson(DrawingViewKind kind)
    {
        using var worker=new ReflectionFreeWorker();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        var dispatcher=new InlineSessionDispatcher();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Reflection-free drawing worker"),assets,kernel,dispatcher);
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(12,10,8,RigidTransform3d.Identity),"Block"));
        var body=session.Snapshot.Bodies.Values.Single();
        GeometryInstance[] inputs=[new(session.Snapshot.EnumerateOccurrences().Single().Path,body.Id,body.Geometry,RigidTransform3d.Identity)];
        Vector3d? normal=kind==DrawingViewKind.Section?Vector3d.UnitZ:null;SectionHatchPattern[] patterns=[new(37,.75)];
        var expected=await kernel.ProjectAsync(inputs,kind,normal,4,assets,sectionHatchPatterns:patterns);
        var actual=await new IsolatedDrawingExecutor(worker.Executable).ProjectAsync(inputs,kind,normal,4,assets,sectionHatchPatterns:patterns);
        Assert.Equal(expected.Minimum,actual.Minimum);Assert.Equal(expected.Maximum,actual.Maximum);
        Assert.Equal(expected.Strokes.Length,actual.Strokes.Length);
        Assert.True(expected.Strokes.Zip(actual.Strokes).All(p=>p.First.Kind==p.Second.Kind&&p.First.Points.SequenceEqual(p.Second.Points)));
        output.WriteLine($"{kind}: {actual.Strokes.Length} strokes from a worker without reflection-based JSON (host source generation only: {CadJsonMetadata.SourceGenerationOnly}).");
    }

    [Fact]
    public async Task TheDrawingWorkerCarriesItsRefusalWithoutReflectionBasedJson()
    {
        using var worker=new ReflectionFreeWorker();var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Reflection-free drawing refusal"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(12,10,8,RigidTransform3d.Identity),"Block"));
        var body=session.Snapshot.Bodies.Values.Single();
        GeometryInstance[] inputs=[new(session.Snapshot.EnumerateOccurrences().Single().Path,body.Id,body.Geometry,RigidTransform3d.Identity)];
        // A section without a plane is refused inside the worker; the refusal travels back in response.json with its message.
        var inProcess=await Assert.ThrowsAnyAsync<Exception>(()=>kernel.ProjectAsync(inputs,DrawingViewKind.Section,null,4,assets));
        var isolated=await Assert.ThrowsAnyAsync<Exception>(()=>new IsolatedDrawingExecutor(worker.Executable).ProjectAsync(inputs,DrawingViewKind.Section,null,4,assets));
        Assert.Equal(inProcess.Message,isolated.Message);
        output.WriteLine($"Refusal carried back: {isolated.GetType().Name}: {isolated.Message}");
    }

    [Fact]
    public async Task TheThreadWorkerModelsAThreadWithoutReflectionBasedJson()
    {
        using var worker=new ReflectionFreeWorker();var assets=new MemoryAssetStore();
        var kernel=new OcctGeometryKernel(new IsolatedMetricThreadExecutor(worker.Executable));
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Reflection-free thread worker"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,40,12,RigidTransform3d.Identity),"Block"));
        var body=session.Snapshot.Bodies.Values.Single();
        var recipe=new HoleRecipe(body.Geometry,RigidTransform3d.Translate(0,0,12),new(12,20),5,false,10,
            Thread:MetricThreadHoles.Create(6,ThreadHand.Right,false,4.25,ThreadHoleRepresentation.Modeled));
        await session.ExecuteAsync(new AddHoleCommand(body.Id,recipe,"Thread"));
        var hole=session.Snapshot.Features.Values.Single(v=>v.Recipe is HoleRecipe);
        Assert.NotNull(hole.TopologyHistory);hole.TopologyHistory.ValidateFor(hole);
        double groove=Math.Tau*4.25*((1d/16+3/Math.Sqrt(3))*(9-6.25)-2/(3*Math.Sqrt(3))*(27-15.625));
        Assert.InRange(Math.Abs(hole.Result.VolumeMm3-(1600*12-62.5*Math.PI-groove)),0,.002);
        output.WriteLine($"Thread modeled by a worker without reflection-based JSON: {hole.Result.AssetId} (host source generation only: {CadJsonMetadata.SourceGenerationOnly}).");
    }
}
