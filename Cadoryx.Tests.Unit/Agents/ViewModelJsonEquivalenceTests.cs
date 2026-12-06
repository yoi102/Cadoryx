using System.Collections;
using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

/// <summary>
/// The source-generated JSON contexts of the view models (used without dynamic code, NativeAOT) write the same text as the
/// reflection-based options they stand for: every root type of each context is written from a filled sample with both and compared,
/// then read back by the generated metadata and written again.
/// </summary>
public sealed class ViewModelJsonEquivalenceTests
{
    public static TheoryData<string> AgentContexts => new() { "plain", "authoring", "web" };

    private static (JsonSerializerOptions Reflection, JsonSerializerOptions Generated, Type Context) Agent(string name) => name switch
    {
        // The reflection options exactly as the code built them before the generated contexts existed.
        "plain" => (new JsonSerializerOptions(), CadAgentJsonContext.Default.Options, typeof(CadAgentJsonContext)),
        "authoring" => (new JsonSerializerOptions(JsonSerializerDefaults.Web)
            { Converters = { new JsonStringEnumConverter() }, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull },
            CadAuthoringJsonContext.Default.Options, typeof(CadAuthoringJsonContext)),
        "web" => (new JsonSerializerOptions(JsonSerializerDefaults.Web), CadAgentWebJsonContext.Default.Options, typeof(CadAgentWebJsonContext)),
        _ => throw new ArgumentException(name)
    };

    [Theory, MemberData(nameof(AgentContexts))]
    public void EveryAgentReplyShapeIsWrittenAsByReflection(string context)
    {
        var (reflection, generated, contextType) = Agent(context);
        var roots = Roots(contextType).Where(t => t != typeof(object)).ToArray();
        Assert.True(roots.Length > (context == "web" ? 30 : 200), "Unexpectedly few root types: " + roots.Length);
        var failures = new List<string>();
        foreach (var type in roots)
            foreach (var variant in new[] { 0, 1 })
            {
                var value = Samples.Create(type, variant);
                var expected = Write(value, type, reflection);
                var actual = Write(value, type, generated);
                if (expected != actual) { failures.Add(type + ": " + expected + " <> " + actual); continue; }
                if (!actual.StartsWith('!') && RoundTrip(actual, type, generated) is { } again && again != actual) failures.Add(type + " read back: " + again);
            }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
    }

    /// <summary>The text, or the exception type when a sample cannot be written (both options must then refuse it alike).</summary>
    private static string Write(object? value, Type type, JsonSerializerOptions options)
    {
        try { return JsonSerializer.Serialize(value, type, options); }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NullReferenceException)
        { return "!" + error.GetType().Name; }
    }

    [Fact]
    public void AgentOptionsChooseTheReflectionOptionsWithTheJit()
    {
        Assert.False(CadJsonMetadata.SourceGenerationOnly && Environment.GetEnvironmentVariable(CadJsonMetadata.SourceGenerationOnlyVariable) != "1");
        var generated = CadJsonMetadata.SourceGenerationOnly;
        Assert.Equal(generated, CadAgentJson.Plain.TypeInfoResolver is JsonSerializerContext);
        Assert.Equal(generated, CadAuthoringInspection.JsonOptions.TypeInfoResolver is JsonSerializerContext);
        Assert.Equal(generated, CadAgentJson.Web().TypeInfoResolver is JsonSerializerContext);
        Assert.Equal(generated, CadModelJson.Options.Converters.All(c => c.GetType().Name != "IdConverterFactory"));
    }

    [Fact]
    public void AgentReplyRecordsKeepTheNamesAndOrderOfTheFormerAnonymousObjects()
    {
        // Lower-case positional records write the names of the anonymous properties they replace, keywords included.
        Assert.Equal("{\"success\":false,\"message\":\"m\"}",
            JsonSerializer.Serialize(new CadAgentJsonShapes.MessageReply(false, "m"), CadAgentJsonContext.Default.Options));
        Assert.Equal(JsonSerializer.Serialize(new { @const = "x" }), JsonSerializer.Serialize(new CadAgentJsonShapes.ConstSchema("x"), CadAgentJsonContext.Default.Options));
        Assert.Equal(JsonSerializer.Serialize(new { }), JsonSerializer.Serialize(new CadAgentJsonShapes.EmptyObject(), CadAgentJsonContext.Default.Options));
        Assert.Equal(JsonSerializer.Serialize(new { success = true, actions = new[] { "list" }, identity = "i", @new = "n", open = "o", activate = "a", transitions = "t", list = "l" }),
            JsonSerializer.Serialize(new CadWorkspaceAuthoring.WorkspaceContractReply(true, ["list"], "i", "n", "o", "a", "t", "l"), CadAgentJsonContext.Default.Options));
    }

    [Fact]
    public void ModelCodecWritesAndReadsEveryAuthorTypeAsByReflection()
    {
        var reflection = CadModelJson.CreateOptions();
        var generated = CadModelJson.CreateGeneratedOptions();
        var drawingNever = new JsonSerializerOptions(reflection) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
        var generatedNever = new JsonSerializerOptions(generated) { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
        var failures = new List<string>();
        foreach (var type in Roots(typeof(CadModelJsonContext)).Where(t => t != typeof(object)))
            foreach (var variant in new[] { 0, 1 })
            {
                var value = Samples.Create(type, variant);
                foreach (var (r, g) in new[] { (reflection, generated), (drawingNever, generatedNever) })
                {
                    var expected = Write(value, type, r);
                    var actual = Write(value, type, g);
                    if (expected != actual) { failures.Add(type + ": " + expected + " <> " + actual); continue; }
                    if (expected.StartsWith('!')) continue;
                    // Written as object, as CadDrawingAuthoring writes its authors.
                    Assert.Equal(expected, JsonSerializer.Serialize<object>(value!, g));
                    var readByReflection = Read(expected, type, r);
                    var readGenerated = Read(actual, type, g);
                    if (readByReflection != readGenerated) failures.Add(type + " read: " + readByReflection + " <> " + readGenerated);
                }
            }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures.Take(20)));
    }

    [Fact]
    public void ModelCodecDescribesAuthorPropertiesFromGeneratedMetadataAsReflectionDoes()
    {
        var generated = CadModelJson.CreateGeneratedOptions();
        var compared = 0;
        var failures = new List<string>();
        foreach (var type in AuthorObjectTypes(generated))
        {
            var reflected = CadModelJson.ReflectedProperties(type);
            var fromMetadata = CadModelJson.GeneratedProperties(type, generated);
            if (!reflected.SequenceEqual(fromMetadata)) failures.Add(type + ": " + string.Join(", ", reflected) + " <> " + string.Join(", ", fromMetadata));
            compared++;
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        Assert.True(compared > 40, "Unexpectedly few author types: " + compared);
        // Value types keep their constructors for NativeAOT only when listed.
        var unlisted = AuthorObjectTypes(generated).Where(t => t.IsValueType && generated.GetTypeInfo(t).Properties.Count > 0 &&
            !CadModelJson.ValueAuthorTypes.Contains(t)).ToArray();
        Assert.True(unlisted.Length == 0, "Value authors missing from CadModelJson.ValueAuthorTypes: " + string.Join(", ", unlisted.Select(t => t.FullName)));
    }

    [Fact]
    public void ModelCodecHasAConverterForEveryIdentityAndAuthorEnum()
    {
        var identities = typeof(ICadId).Assembly.GetTypes().Where(t => t.IsValueType && typeof(ICadId).IsAssignableFrom(t)).ToArray();
        Assert.DoesNotContain(identities, t => !CadModelJson.IdConverters.ContainsKey(t));
        var strict = CadModelJson.StrictEnumConverters.Select(c => c.GetType().GetGenericArguments()[0]).ToHashSet();
        var generated = CadModelJson.CreateGeneratedOptions();
        var enums = AuthorObjectTypes(generated).SelectMany(t => generated.GetTypeInfo(t).Properties)
            .Select(p => Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType)
            .Select(t => ElementOf(t) is { } e ? Nullable.GetUnderlyingType(e) ?? e : t).Where(t => t.IsEnum).Distinct().ToArray();
        Assert.NotEmpty(enums);
        Assert.DoesNotContain(enums, e => !strict.Contains(e));
        // Numbers are refused for enums by the generated options as by the reflection options.
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DrawingSheetAuthor>(
            "{\"name\":\"a\",\"widthMm\":1,\"heightMm\":1,\"unit\":0,\"title\":\"t\"}", generated));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DrawingSheetAuthor>(
            "{\"name\":\"a\",\"widthMm\":1,\"heightMm\":1,\"unit\":0,\"title\":\"t\"}", CadModelJson.CreateOptions()));
    }

    [Fact]
    public void ApplicationSettingsAreWrittenAndReadAsByTheWpfStore()
    {
        var wpf = new JsonSerializerOptions { WriteIndented = true };
        var settings = CadoryxApplicationSettings.CreateDefault();
        settings.Normalize();
        var changed = settings.Clone();
        changed.General.IsDarkTheme = false;
        changed.General.CultureLcid = 1041;
        changed.General.McpHttpToken = "tök\"en<>";
        changed.Viewport.ShowShadows = !changed.Viewport.ShowShadows;
        changed.RadialMenu.Middle = [changed.RadialMenu.Middle[^1], .. changed.RadialMenu.Middle[..^1]];
        changed.Shortcuts["select-all"] = "Ctrl+A";
        foreach (var value in new[] { settings, changed })
        {
            var expected = JsonSerializer.Serialize(value, wpf);
            var actual = JsonSerializer.Serialize(value, ApplicationSettingsJsonContext.Default.CadoryxApplicationSettings);
            Assert.Equal(expected, actual);
            var read = JsonSerializer.Deserialize(actual, ApplicationSettingsJsonContext.Default.CadoryxApplicationSettings)!;
            Assert.Equal(expected, JsonSerializer.Serialize(read, wpf));
            Assert.Equal(expected, JsonSerializer.Serialize(JsonSerializer.Deserialize<CadoryxApplicationSettings>(expected, wpf), ApplicationSettingsJsonContext.Default.CadoryxApplicationSettings));
        }
    }

    [Fact]
    public void RecentFilesAreWrittenAndReadAsBefore()
    {
        IEnumerable<string> paths = new[] { @"C:\a\b.cadoryx", @"D:\文件\c.step" }.Select(p => p);
        var expected = JsonSerializer.Serialize(paths);
        Assert.Equal(expected, JsonSerializer.Serialize(paths, RecentFilesJsonContext.Default.IEnumerableString));
        Assert.Equal(JsonSerializer.Deserialize<string[]>(expected), JsonSerializer.Deserialize(expected, RecentFilesJsonContext.Default.StringArray));
    }

    private static Type[] Roots(Type context) => context.GetCustomAttributesData()
        .Where(a => a.AttributeType == typeof(JsonSerializableAttribute)).Select(a => (Type)a.ConstructorArguments[0].Value!).ToArray();

    private static Type? ElementOf(Type type) => type.IsArray ? type.GetElementType() :
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) ? type.GetGenericArguments()[0] : null;

    /// <summary>Every object type the author codec can meet: the context's roots, their settable properties and derived types.</summary>
    private static IEnumerable<Type> AuthorObjectTypes(JsonSerializerOptions options)
    {
        var seen = new HashSet<Type>();
        var queue = new Queue<Type>(Roots(typeof(CadModelJsonContext)));
        while (queue.TryDequeue(out var type))
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (ElementOf(type) is { } element) { queue.Enqueue(element); continue; }
            if (!seen.Add(type) || type == typeof(object)) continue;
            var info = options.GetTypeInfo(type);
            if (info.Kind != JsonTypeInfoKind.Object) continue;
            if (!type.IsAbstract) yield return type;
            foreach (var derived in info.PolymorphismOptions?.DerivedTypes ?? []) queue.Enqueue(derived.DerivedType);
            foreach (var property in info.Properties) queue.Enqueue(property.PropertyType);
        }
    }

    private static string Read(string json, Type type, JsonSerializerOptions options)
    {
        try { return JsonSerializer.Serialize(JsonSerializer.Deserialize(json, type, options), type, options); }
        catch (Exception error) when (error is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        { return error.GetType().Name; }
    }

    /// <summary>The text the generated metadata writes again after reading its own text, or null when the type cannot be read (as by reflection).</summary>
    private static string? RoundTrip(string json, Type type, JsonSerializerOptions generated)
    {
        object? read;
        try { read = JsonSerializer.Deserialize(json, type, generated); }
        catch (Exception error) when (error is NotSupportedException or InvalidOperationException or ArgumentException or JsonException) { return null; }
        return JsonSerializer.Serialize(read, type, generated);
    }

    /// <summary>Filled values of a type, built from its widest public constructor, with two variants of every leaf.</summary>
    private static class Samples
    {
        public static object? Create(Type type, int variant) => Make(type, variant, 0);

        private static object? Make(Type type, int variant, int depth)
        {
            if (Nullable.GetUnderlyingType(type) is { } underlying) return variant == 1 && depth > 0 ? null : Make(underlying, variant, depth);
            if (type == typeof(string)) return variant == 0 ? "text" : "q\"<é>/\u2028中";
            if (type == typeof(bool)) return variant == 0;
            if (type == typeof(int)) return variant == 0 ? 7 : -3;
            if (type == typeof(long)) return variant == 0 ? 9L : 4294967295L;
            if (type == typeof(uint)) return variant == 0 ? 3u : 0xFF202020u;
            if (type == typeof(double)) return variant == 0 ? 1.5 : -0.1;
            if (type == typeof(float)) return variant == 0 ? 2.5f : 0.1f;
            if (type == typeof(Guid)) return variant == 0 ? Guid.Parse("5d9a6c9e-35f8-4a3e-a7b8-0d4c1e2f3a4b") : Guid.Parse("0b1c2d3e-4f50-6172-8394-a5b6c7d8e9f0");
            if (type == typeof(DateTime)) return new DateTime(2026, 12, 6, 1, 2, 3, DateTimeKind.Utc);
            if (type == typeof(DateTimeOffset)) return new DateTimeOffset(2026, 12, 6, 1, 2, 3, TimeSpan.Zero);
            if (type == typeof(TimeSpan)) return TimeSpan.FromSeconds(90);
            if (type == typeof(JsonElement)) return JsonDocument.Parse(variant == 0 ? "{\"a\":[1,\"b\",null]}" : "\"x\"").RootElement.Clone();
            if (type.IsEnum) { var values = Enum.GetValues(type); return values.GetValue(Math.Min(variant, values.Length - 1)); }
            if (type == typeof(object))
                return variant == 0 ? new Dictionary<string, object> { ["n"] = 1, ["s"] = "x", ["a"] = new object[] { true, 2.5, new[] { "y" } } } : "plain";
            if (depth > 6)
                return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ImmutableArray<>) ?
                    type.GetField("Empty")!.GetValue(null) : type.IsValueType ? Activator.CreateInstance(type) : null;
            if (type.IsArray)
            {
                var element = type.GetElementType()!;
                var array = Array.CreateInstance(element, 2);
                array.SetValue(Make(element, variant, depth + 1), 0);
                array.SetValue(Make(element, 1 - variant, depth + 1), 1);
                return array;
            }
            if (type.IsGenericType)
            {
                var definition = type.GetGenericTypeDefinition();
                var arguments = type.GetGenericArguments();
                if (definition == typeof(ImmutableArray<>))
                {
                    var items = (Array)Make(arguments[0].MakeArrayType(), variant, depth)!;
                    return typeof(ImmutableArray).GetMethods().Single(m => m.Name == "Create" && m.GetParameters() is [{ ParameterType.IsArray: true }])
                        .MakeGenericMethod(arguments[0]).Invoke(null, [items]);
                }
                if (definition == typeof(IEnumerable<>) || definition == typeof(IReadOnlyList<>) || definition == typeof(IReadOnlyCollection<>) || definition == typeof(IList<>))
                    return Make(arguments[0].MakeArrayType(), variant, depth);
                if (definition == typeof(List<>))
                {
                    var list = (IList)Activator.CreateInstance(type)!;
                    foreach (var item in (Array)Make(arguments[0].MakeArrayType(), variant, depth)!) list.Add(item);
                    return list;
                }
                if (definition == typeof(Dictionary<,>) || definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(ImmutableDictionary<,>))
                {
                    var dictionary = (IDictionary)Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(arguments))!;
                    dictionary[Make(arguments[0], 0, depth + 1)!] = Make(arguments[1], variant, depth + 1);
                    if (definition != typeof(ImmutableDictionary<,>)) return dictionary;
                    return typeof(ImmutableDictionary).GetMethods().First(m => m.Name == "ToImmutableDictionary" && m.GetParameters().Length == 1)
                        .MakeGenericMethod(arguments).Invoke(null, [dictionary]);
                }
            }
            if (type.IsAbstract || type.IsInterface)
            {
                var derived = type.GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => a.DerivedType).ToArray();
                return derived.Length == 0 ? null : Make(derived[variant % derived.Length], variant, depth);
            }
            var constructor = type.GetConstructors().Where(c => !c.GetParameters().Any(p => p.ParameterType == type))
                .OrderByDescending(c => c.GetParameters().Length).FirstOrDefault();
            if (constructor is not null)
                try { return constructor.Invoke(constructor.GetParameters().Select(p => Make(p.ParameterType, variant, depth + 1)).ToArray()); }
                catch (TargetInvocationException) { }
            if (type.IsValueType) return Activator.CreateInstance(type);
            try { return type.GetConstructor(Type.EmptyTypes)?.Invoke(null); }
            catch (TargetInvocationException) { return null; }
        }
    }
}
