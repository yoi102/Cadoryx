using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Cadoryx.Db;

/// <summary>
/// Where the JSON of Cadoryx finds the shape of its types. Published with NativeAOT (the Avalonia interface) there is no reflection-based
/// serialization: every JSON options instance of the shared projects then comes from a source-generated context of its project. Running
/// with the JIT (the WPF interface, the CLI, the tests) the options stay the reflection-based ones they always were, unless the variable
/// CADORYX_JSON_SOURCE_GENERATION_ONLY is 1: then the JIT uses the generated metadata too, so that the existing unit and integration
/// tests can show that the generated contexts cover everything that is written and read, and write it as reflection does.
/// </summary>
/// <remarks>
/// An options instance is chosen as <c>CadJsonMetadata.UseReflection ? CadJsonMetadata.Reflection(new JsonSerializerOptions{…}) :
/// SomeContext.Default.Options</c>, and written and read through the <see cref="JsonTypeInfo{T}"/> overloads of <see cref="JsonSerializer"/>
/// with <see cref="TypeInfo{T}"/>. <see cref="UseReflection"/> is a feature guard: the trimming and AOT analysis of the NativeAOT publish
/// knows that the reflection-based options are never made there and has nothing to warn about. Every options instance is read-only before
/// it is first used (a context's options are; others are made so by <see cref="Reflection"/> or <see cref="ReadOnly"/>), so its metadata is
/// made once and kept, as the options overloads of <see cref="JsonSerializer"/> keep it.
/// </remarks>
public static class CadJsonMetadata
{
    public const string SourceGenerationOnlyVariable="CADORYX_JSON_SOURCE_GENERATION_ONLY";
    /// <summary>Why the reflection-based options need the members and dynamic code they do: they are made only when <see cref="UseReflection"/>.</summary>
    public const string ReflectionOnly="Reflection-based JSON options; made only when CadJsonMetadata.UseReflection is true, which it never is without dynamic code (NativeAOT).";
    /// <summary>True when only source-generated metadata may be used: always without dynamic code, and on request with the JIT.</summary>
    public static bool SourceGenerationOnly {get;}=!RuntimeFeature.IsDynamicCodeSupported||Environment.GetEnvironmentVariable(SourceGenerationOnlyVariable)=="1";
    /// <summary>
    /// True when the reflection-based options are used: with the JIT, unless CADORYX_JSON_SOURCE_GENERATION_ONLY is 1. Never without
    /// dynamic code (NativeAOT), where the analysis treats what it guards as left out.
    /// </summary>
    [FeatureGuard(typeof(RequiresUnreferencedCodeAttribute))]
    [FeatureGuard(typeof(RequiresDynamicCodeAttribute))]
    public static bool UseReflection=>RuntimeFeature.IsDynamicCodeSupported&&!SourceGenerationOnly;
    /// <summary>
    /// <paramref name="options"/>, reflection-based options, made read-only with the reflection-based resolver: what the options overloads
    /// of <see cref="JsonSerializer"/> did to them when they first wrote or read, so nothing they write changes; done here so that
    /// <see cref="TypeInfo{T}"/> can be asked for metadata before that.
    /// </summary>
    [RequiresUnreferencedCode(ReflectionOnly)]
    [RequiresDynamicCode(ReflectionOnly)]
    public static JsonSerializerOptions Reflection(JsonSerializerOptions options)
    {
        options.MakeReadOnly(populateMissingResolver:true);
        return options;
    }
    /// <summary>
    /// <paramref name="options"/>, which already have their resolver (source-generated metadata, or a copy of chosen options), made
    /// read-only as their first use would make them.
    /// </summary>
    public static JsonSerializerOptions ReadOnly(JsonSerializerOptions options)
    {
        if(!options.IsReadOnly)options.MakeReadOnly();
        return options;
    }
    /// <summary>
    /// The metadata of <typeparamref name="T"/> in <paramref name="options"/>, for the <see cref="JsonTypeInfo{T}"/> overloads of
    /// <see cref="JsonSerializer"/>: the options overloads take this same metadata, so the text is the same. Options that are not yet
    /// read-only are made so first, as the options overloads make them: with the reflection-based resolver when they have none and
    /// <see cref="UseReflection"/>; options without a resolver otherwise are refused, as the options overloads refuse them without dynamic code.
    /// </summary>
    public static JsonTypeInfo<T> TypeInfo<T>(this JsonSerializerOptions options)
    {
        if(!options.IsReadOnly)
        {
            if(options.TypeInfoResolver is null&&UseReflection)Reflection(options);
            // Without a resolver this throws the InvalidOperationException the options overloads throw without dynamic code.
            else options.MakeReadOnly();
        }
        return (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T));
    }
}
