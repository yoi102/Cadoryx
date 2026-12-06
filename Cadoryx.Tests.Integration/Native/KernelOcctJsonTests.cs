using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Drawings;
using Cadoryx.Kernel.Occt;
using Cadoryx.Kernel.Occt.Workers;
using Cadoryx.NativeOcct.Features;
using Xunit;

namespace Cadoryx.Tests.Native;

/// <summary>
/// The generated JSON contexts of the kernel (used under NativeAOT or with CADORYX_JSON_SOURCE_GENERATION_ONLY=1) write the very text its
/// reflection-based options write: the worker files that host and worker exchange, a worker's refusal, the import profile and the native
/// options of a guided modeling stage. The reflection-based options are built here as the kernel builds them.
/// </summary>
public sealed class KernelOcctJsonTests
{
    private static JsonSerializerOptions WorkerReflection()=>new(){MaxDepth=64,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        Converters={new IsolatedMetricThreadExecutor.PathConverter()}};
    private static JsonSerializerOptions GuidedReflection()
    {
        var options=new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase,WriteIndented=true,MaxDepth=128,
            UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow};options.Converters.Add(new JsonStringEnumConverter());return options;
    }
    private static readonly DocumentId Document=new(Guid.Parse("0b6d8f3e-5d0c-4e43-9e36-1f0c2a7d9b11"));
    private static AssetId Asset(char digit)=>new(new string(digit,64));
    private static GeometryRevisionId Revision(int n)=>new(new Guid(n,0,0,[1,2,3,4,5,6,7,8]));
    private static GeometryAssetRef Geometry(char digit)=>new(Asset(digit),Revision(digit),BodyKind.Solid,new(new(-1,-2,-3),new(10,20,30.25)),6000.5);
    private static DrawingTopologyReference Selection()=>new(new OccurrencePath(Document,[new ComponentSlotId(new Guid(7,0,0,[8,7,6,5,4,3,2,1]))]),
        new DefinitionId(new Guid(9,0,0,[1,1,1,1,1,1,1,1])),new BodyId(new Guid(10,0,0,[2,2,2,2,2,2,2,2])),new FeatureId(new Guid(11,0,0,[3,3,3,3,3,3,3,3])),
        Revision(12),Asset('a'),"fingerprint-\u00e9",3,TopologyKind.Face,DrawingAttachmentGeometry.CylinderFace,-1,.5,new(1,2.5,-3));
    private static WorkerRefusal Refusal()
    {
        var inner=new CadMessage("Kernel.SpanRoleUntil","Until");
        return WorkerRefusal.Of(CadMessage.Failure("Kernel.AnalyticBranchRequired","Refused \"0\" <1> & 2.",inner,new[]{inner,new CadMessage("Kernel.AnalyticStopDegenerateRadius","Other",1)},
            2.5,16,(byte)3,-4L,7u,1.25f,10.5m,true,"text \u4e2d",DrawingViewKind.Section,new[]{1,2,3},new Vector3d(1,2,3),null!))!;
    }

    [Fact]
    public void WorkerFilesHaveTheReflectionContract()
    {
        var reflection=WorkerReflection();var generated=KernelOcctWorkerJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(reflection,generated);
        var types=SourceGeneratedJson.AssertSameContracts(reflection,generated,typeof(IsolatedMetricThreadExecutor.Request),
            typeof(IsolatedMetricThreadExecutor.Response),typeof(IsolatedMetricThreadExecutor.PathData),typeof(IsolatedDrawingExecutor.Request),
            typeof(IsolatedDrawingExecutor.Response));
        // Every recipe a thread request can carry and the drawing inputs and results are among them.
        Assert.Contains(typeof(HoleRecipe),types);Assert.Contains(typeof(HolePatternRecipe),types);Assert.Contains(typeof(DrawingHoleEvidence),types);
        Assert.Contains(typeof(OccurrencePath),types);Assert.Contains(typeof(DrawingProjectionResult),types);Assert.Contains(typeof(TopologyHistory),types);
    }

    [Fact]
    public void WorkerFilesAreWrittenAsReflectionWritesThem()
    {
        var reflection=WorkerReflection();var generated=KernelOcctWorkerJsonContext.Default.Options;
        GeometryRecipe recipe=new BoxRecipe(10,20,30.5,new RigidTransform3d(new(1,2,3),new(0,0,.5,Math.Sqrt(.75))));
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.Request(1,recipe,[Asset('a'),Asset('b')],Geometry('c'),Selection(),[Asset('d')]),
            reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.Request(1,recipe,[Asset('a')]),reflection,generated);
        var history=new TopologyHistory(Revision(1),Asset('a'),Revision(2),Asset('b'),"adapter","f1","f2",2,3,
            [new(0,HistoryShapeKind.Face,TopologyEvolution.Modified,1,HistoryShapeKind.Face),new(1,HistoryShapeKind.Edge,TopologyEvolution.Deleted,null,null,0,Guid.Empty,true)]);
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.Response(1,"OCCT.CSharp.Wrapper 8",Geometry('e'),history,
            [new CadDiagnostic("W1","warning \u00b0"),new CadDiagnostic("E1","error",true)]),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.Response(1,"kernel",Diagnostics:[],Proof:new DrawingHoleEvidence(Selection(),
            new(0,0,1),new(0,0,-1),6.6,false,12,HoleHead.Counterbore,11,6.5,90)),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.Response(1,"kernel",Diagnostics:[],Error:"Refused \"0\" <1> & 2.",Validation:true,
            Refusal:Refusal()),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedMetricThreadExecutor.PathData(Document,[new ComponentSlotId(Guid.NewGuid())]),reflection,generated);
        var instance=new GeometryInstance(new OccurrencePath(Document,[]),new BodyId(Guid.NewGuid()),Geometry('f'),RigidTransform3d.Identity);
        SourceGeneratedJson.AssertSameText(new IsolatedDrawingExecutor.Request(1,[instance],[Asset('f')],DrawingViewKind.Section,new Vector3d(0,1,0),
            2.5,1.25,[new SectionHatchPattern(45,2.5),new SectionHatchPattern(135,1,false)],[Asset('g')]),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedDrawingExecutor.Request(1,[instance],[Asset('f')],DrawingViewKind.Front,null,0,2.5,null),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedDrawingExecutor.Response(1,"kernel",new DrawingProjectionResult(
            [new DrawingStroke(DrawingLineKind.Sharp,false,[new(0,0),new(10,0.125)]),new DrawingStroke(DrawingLineKind.SectionHatch,true,[new(1,1),new(2,2),new(1,2)],true)],
            new(0,0),new(10,2))),reflection,generated);
        SourceGeneratedJson.AssertSameText(new IsolatedDrawingExecutor.Response(1,"kernel",Error:"failed",Validation:true,Refusal:Refusal()),reflection,generated);
    }

    [Fact]
    public void ARefusalIsCarriedAsReflectionCarriesIt()
    {
        var reflection=new JsonSerializerOptions();var generated=KernelOcctJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(reflection,generated);
        SourceGeneratedJson.AssertSameContracts(reflection,generated,typeof(WorkerRefusal),typeof(WorkerRefusal[]),typeof(OcctGeometryKernel.ImportProfile));
        var refusal=Refusal();
        SourceGeneratedJson.AssertSameText(refusal,reflection,generated);
        // Each argument is written as the value it was given, whichever metadata writes it.
        foreach(var argument in new object?[]{refusal,new[]{refusal},"x",true,(sbyte)-1,(byte)2,(short)-3,(ushort)4,5,6u,-7L,8UL,1.5f,2.25,3.125m,null})
            Assert.Equal(JsonSerializer.SerializeToElement<object?>(argument).GetRawText(),
                JsonSerializer.SerializeToElement<object?>(argument,generated).GetRawText());
        Assert.Equal(JsonSerializer.Serialize(Refusal()),JsonSerializer.Serialize(Refusal(),reflection));
        Assert.Equal(JsonSerializer.Serialize(Refusal()),JsonSerializer.Serialize(Refusal(),KernelOcctJson.Default));
        // A carried refusal reads back to its message in either mode.
        var raised=CadMessage.Failure("Kernel.SpanSurfaceUndercoversProfile","The Until surface does not cover the whole material profile on this branch (2.5 of 16 mm²).",
            new CadMessage("Kernel.SpanRoleUntil","Until"),2.5,16);
        var carried=JsonSerializer.Deserialize<WorkerRefusal>(JsonSerializer.Serialize(WorkerRefusal.Of(raised),generated),generated);
        Assert.Equal(raised.Message,WorkerRefusal.Failure(carried,raised.Message).Message);
        SourceGeneratedJson.AssertSameText(new OcctGeometryKernel.ImportProfile(@"C:\models\part \u00e9.step",true,1.5,2,3,4,5,6,7,8,9,10,11,12,13,14,
            new DateTimeOffset(2026,12,6,1,2,3,TimeSpan.FromHours(9))),reflection,generated);
    }

    [Fact]
    public void GuidedStageOptionsAreWrittenAsTheReportWritesThem()
    {
        var reflection=GuidedReflection();var generated=KernelOcctGuidedJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(reflection,generated);
        SourceGeneratedJson.AssertSameSettings(GuidedModelingReport.JsonOptions,generated);
        SourceGeneratedJson.AssertSameContracts(reflection,generated,typeof(OcctGeometryKernel.GuidedCurveOptions),typeof(GuidedSweepOptions),
            typeof(GuidedLoftOptions));
        // Every type the guided recorder is given as native options (curve preparation, sweep, loft).
        foreach(object value in new object[]{new OcctGeometryKernel.GuidedCurveOptions(1e-10,64,11),new GuidedSweepOptions(),
            new GuidedSweepOptions{Frame=GuidedSweepFrame.AuxiliarySpine,FrameOrigin=new Cadoryx.NativeOcct.ModelPoint(1,-2,3.5),Contact=GuidedSweepContact.KeepContact,
                Transition=GuidedSweepTransition.RoundCorner,SolidPolicy=SweepSolidPolicy.AllowValidShellIfSolidificationFails,ForceApproximationC1=true,
                MaximumDegree=9,MaximumSegments=128,Tolerance3d=1e-7,ToleranceBoundary=1e-6,ToleranceAngular=.005},
            new GuidedLoftOptions(),
            new GuidedLoftOptions{Parameterization=LoftParameterization.Centripetal,Solid=true,Ruled=true,Tolerance=1e-10,Continuity=AuthoringContinuity.C1}})
        {
            string expected=JsonSerializer.Serialize(value,GuidedModelingReport.JsonOptions);
            Assert.Equal(expected,JsonSerializer.Serialize(value,reflection));
            Assert.Equal(expected,JsonSerializer.Serialize(value,generated));
            Assert.Equal(expected,JsonSerializer.Serialize(value,KernelOcctJson.GuidedNativeOptions));
        }
    }
}
