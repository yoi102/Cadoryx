using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Cadoryx.Db;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>
/// The options of the agent tool replies that used to pass none. With the JIT they are <see cref="JsonSerializerOptions.Default"/>, as
/// before; without dynamic code (NativeAOT) or with CADORYX_JSON_SOURCE_GENERATION_ONLY=1 the same settings over the source-generated
/// <see cref="CadAgentJsonContext"/>, which writes the same text.
/// </summary>
internal static class CadAgentJson
{
    internal static readonly JsonSerializerOptions Plain=CadJsonMetadata.Choose(()=>JsonSerializerOptions.Default,()=>CadAgentJsonContext.Default.Options);
    /// <summary>The options of new JsonSerializerOptions(JsonSerializerDefaults.Web), each call its own instance as before.</summary>
    internal static JsonSerializerOptions Web()=>CadJsonMetadata.Choose(()=>new JsonSerializerOptions(JsonSerializerDefaults.Web),()=>CadAgentWebJsonContext.Default.Options);
    /// <summary>
    /// JsonSerializer.Serialize(value, options) through the options' metadata of <typeparamref name="T"/>: the same text, without the
    /// reflection-only overload (so a NativeAOT publish has nothing to warn about here).
    /// </summary>
    internal static string Serialize<T>(T value,JsonSerializerOptions options)=>JsonSerializer.Serialize(value,Metadata<T>(options));
    internal static JsonElement SerializeToElement<T>(T value,JsonSerializerOptions options)=>JsonSerializer.SerializeToElement(value,Metadata<T>(options));
    internal static JsonTypeInfo<T> Metadata<T>(JsonSerializerOptions options)
    {
        // Options made without a resolver (the reflection options of the JIT) get the default one, as JsonSerializer.Serialize gives them.
        if(options.TypeInfoResolver is null)UseReflection(options);
        return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
    }
    [UnconditionalSuppressMessage("Trimming","IL2026",Justification="Only the reflection options chosen with dynamic code lack a resolver; generated options always have their context.")]
    [UnconditionalSuppressMessage("AOT","IL3050",Justification="Only the reflection options chosen with dynamic code lack a resolver; generated options always have their context.")]
    private static void UseReflection(JsonSerializerOptions options)=>options.MakeReadOnly(populateMissingResolver:true);
}
