using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt.Workers;
using Cadoryx.NativeOcct.Features;

namespace Cadoryx.Kernel.Occt;

/// <summary>
/// The JSON options of the kernel that are not the worker files': the reflection-based ones as before, or, where only generated metadata may
/// be used (<see cref="CadJsonMetadata.UseReflection"/> is false), options of a context below with the same settings.
/// </summary>
internal static class KernelOcctJson
{
    /// <summary>What <see cref="JsonSerializer"/> uses without options: the import profile lines and a worker's refusal.</summary>
    internal static JsonSerializerOptions Default {get;}=CadJsonMetadata.UseReflection?JsonSerializerOptions.Default:KernelOcctJsonContext.Default.Options;
    /// <summary>
    /// The native options a guided modeling stage records, written as <see cref="GuidedModelingReport.JsonOptions"/> writes them. Their types
    /// belong to the kernel and the native layer, which the report's own context cannot know, so the generated settings are repeated here.
    /// </summary>
    internal static JsonSerializerOptions GuidedNativeOptions {get;}=CadJsonMetadata.UseReflection?GuidedModelingReport.JsonOptions:
        KernelOcctGuidedJsonContext.Default.Options;
}

/// <summary>Default settings: the import profile and a worker's refusal with every value one of its arguments can be carried as.</summary>
[JsonSerializable(typeof(OcctGeometryKernel.ImportProfile))]
[JsonSerializable(typeof(ImmutableArray<CadDiagnostic>))]
[JsonSerializable(typeof(ImportWorkerTiming))]
[JsonSerializable(typeof(WorkerRefusal))]
[JsonSerializable(typeof(WorkerRefusal[]))]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(sbyte))]
[JsonSerializable(typeof(byte))]
[JsonSerializable(typeof(short))]
[JsonSerializable(typeof(ushort))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(uint))]
[JsonSerializable(typeof(long))]
[JsonSerializable(typeof(ulong))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(double))]
[JsonSerializable(typeof(decimal))]
internal sealed partial class KernelOcctJsonContext:JsonSerializerContext;

/// <summary>
/// The settings of <see cref="GuidedModelingReport.JsonOptions"/>, for the native options of a guided modeling stage: every type passed as
/// the recorder's nativeOptions (curve preparation, sweep, loft) must be listed here.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,MaxDepth=128,
    UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,UseStringEnumConverter=true)]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(OcctGeometryKernel.GuidedCurveOptions))]
[JsonSerializable(typeof(GuidedSweepOptions))]
[JsonSerializable(typeof(GuidedLoftOptions))]
internal sealed partial class KernelOcctGuidedJsonContext:JsonSerializerContext;

/// <summary>
/// The request.json and response.json of the native thread and drawing workers, with the settings of their reflection-based options: depth 64,
/// no unknown members, occurrence paths through <see cref="IsolatedMetricThreadExecutor.PathConverter"/>.
/// </summary>
[JsonSourceGenerationOptions(MaxDepth=64,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    Converters=new[]{typeof(IsolatedMetricThreadExecutor.PathConverter)})]
[JsonSerializable(typeof(IsolatedMetricThreadExecutor.Request),TypeInfoPropertyName="ThreadRequest")]
[JsonSerializable(typeof(IsolatedMetricThreadExecutor.Response),TypeInfoPropertyName="ThreadResponse")]
[JsonSerializable(typeof(IsolatedMetricThreadExecutor.PathData))]
[JsonSerializable(typeof(IsolatedDrawingExecutor.Request),TypeInfoPropertyName="DrawingRequest")]
[JsonSerializable(typeof(IsolatedDrawingExecutor.Response),TypeInfoPropertyName="DrawingResponse")]
internal sealed partial class KernelOcctWorkerJsonContext:JsonSerializerContext;
