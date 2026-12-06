using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;

namespace Cadoryx.CommandLine;

/// <summary>
/// The options of the requests the command line writes for positional forms: the default ones as before, or, where only generated metadata
/// may be used (<see cref="CadJsonMetadata.SourceGenerationOnly"/>), those of <see cref="CommandLineJsonContext"/>.
/// </summary>
internal static class CommandLineJson
{
    internal static JsonSerializerOptions Default {get;}=CadJsonMetadata.Choose(()=>JsonSerializerOptions.Default,()=>CommandLineJsonContext.Default.Options);
}

/// <summary>Default settings: the DATUM requests.</summary>
[JsonSerializable(typeof(CadCommandLineService.DatumTarget))]
[JsonSerializable(typeof(CadCommandLineService.DatumSketchBinding))]
[JsonSerializable(typeof(CadCommandLineService.DatumWorkplaneBinding))]
[JsonSerializable(typeof(CadCommandLineService.DatumSourcesPage))]
internal sealed partial class CommandLineJsonContext:JsonSerializerContext;
