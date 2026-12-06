using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Cadoryx.Db;

/// <summary>
/// Where the JSON of Cadoryx finds the shape of its types. Published with NativeAOT (the Avalonia interface) there is no reflection-based
/// serialization: every JSON options instance of the shared projects then comes from a source-generated context of its project. Running
/// with the JIT (the WPF interface, the CLI, the tests) the options stay the reflection-based ones they always were, unless the variable
/// CADORYX_JSON_SOURCE_GENERATION_ONLY is 1: then the JIT uses the generated metadata too, so that the existing unit and integration
/// tests can show that the generated contexts cover everything that is written and read, and write it as reflection does.
/// </summary>
public static class CadJsonMetadata
{
    public const string SourceGenerationOnlyVariable="CADORYX_JSON_SOURCE_GENERATION_ONLY";
    /// <summary>True when only source-generated metadata may be used: always without dynamic code, and on request with the JIT.</summary>
    public static bool SourceGenerationOnly {get;}=!RuntimeFeature.IsDynamicCodeSupported||Environment.GetEnvironmentVariable(SourceGenerationOnlyVariable)=="1";
    /// <summary>
    /// <paramref name="generated"/> (options of a source-generated context, with the same settings) when only generated metadata may be
    /// used, otherwise the reflection-based options <paramref name="reflection"/> makes, as before.
    /// </summary>
    public static JsonSerializerOptions Choose(Func<JsonSerializerOptions> reflection,Func<JsonSerializerOptions> generated)=>
        SourceGenerationOnly?generated():reflection();
}
