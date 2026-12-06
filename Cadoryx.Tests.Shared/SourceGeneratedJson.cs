using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Xunit;
using Xunit.Sdk;

namespace Cadoryx.Tests;

/// <summary>
/// Shows that the options of a source-generated JSON context write what the reflection-based options they stand in for write (NativeAOT, or
/// CADORYX_JSON_SOURCE_GENERATION_ONLY=1): the same settings; for every type reachable from some roots the same contract (kind, members in
/// order with their names, types, requirements, accessors and constructor parameters, polymorphism, custom converters and the text of enum
/// values); and the same text for given values, which both read back.
/// </summary>
internal static class SourceGeneratedJson
{
    private static readonly string[] NamingSamples=["Name","SectionOffsetMm","IOStream","x","ABC","rgbaBase64"];

    /// <summary>Every public setting of the two options is the same; converters are compared per type by <see cref="AssertSameContracts"/>.</summary>
    public static void AssertSameSettings(JsonSerializerOptions reflection,JsonSerializerOptions generated)
    {
        foreach(var property in typeof(JsonSerializerOptions).GetProperties(BindingFlags.Public|BindingFlags.Instance))
        {
            if(property.GetIndexParameters().Length>0||property.Name is nameof(JsonSerializerOptions.TypeInfoResolver) or
                nameof(JsonSerializerOptions.TypeInfoResolverChain) or nameof(JsonSerializerOptions.Converters) or nameof(JsonSerializerOptions.IsReadOnly))continue;
            object? expected=property.GetValue(reflection),actual=property.GetValue(generated);
            if(expected is JsonNamingPolicy||actual is JsonNamingPolicy)
            {
                Same(property.Name,string.Join(",",NamingSamples.Select(s=>((JsonNamingPolicy?)expected)?.ConvertName(s))),
                    string.Join(",",NamingSamples.Select(s=>((JsonNamingPolicy?)actual)?.ConvertName(s))));
                continue;
            }
            // A list setting (such as the type classifiers) is the same when it holds the same kinds of entries.
            if(expected is System.Collections.IEnumerable list&&expected is not string)
            {
                Same(property.Name,string.Join(",",list.Cast<object?>().Select(e=>e?.GetType().ToString())),
                    string.Join(",",((System.Collections.IEnumerable?)actual)?.Cast<object?>().Select(e=>e?.GetType().ToString())??[]));
                continue;
            }
            if(!Equals(expected,actual))throw new XunitException($"Setting {property.Name}: reflection {expected}, generated {actual}.");
        }
    }

    /// <summary>
    /// Compares the contracts of every type reachable from <paramref name="roots"/> through members, elements, keys and derived types, and
    /// returns the types compared. A member declared as <see cref="object"/> is followed only through the roots given for its values.
    /// </summary>
    public static IReadOnlyCollection<Type> AssertSameContracts(JsonSerializerOptions reflection,JsonSerializerOptions generated,params Type[] roots)
    {
        // Options that have not written anything yet get their reflection-based resolver only when they are made read-only.
        if(!reflection.IsReadOnly)reflection.MakeReadOnly(populateMissingResolver:true);
        var seen=new HashSet<Type>();var pending=new Queue<Type>(roots);
        while(pending.TryDequeue(out var type))
        {
            if(!seen.Add(type))continue;
            var r=reflection.GetTypeInfo(type);JsonTypeInfo g;
            try{g=generated.GetTypeInfo(type);}
            catch(Exception error) when(error is NotSupportedException or InvalidOperationException)
            {throw new XunitException($"{type}: the generated options have no metadata for it: {error.Message}");}
            string at=type.ToString();
            Same(at+" kind",r.Kind,g.Kind);
            Same(at+" converter",Custom(r.Converter),Custom(g.Converter));
            Same(at+" number handling",r.NumberHandling,g.NumberHandling);
            Same(at+" unmapped members",r.UnmappedMemberHandling,g.UnmappedMemberHandling);
            Same(at+" object creation",r.PreferredPropertyObjectCreationHandling,g.PreferredPropertyObjectCreationHandling);
            Same(at+" element",r.ElementType,g.ElementType);Same(at+" key",r.KeyType,g.KeyType);
            Same(at+" constructor",r.CreateObject is null,g.CreateObject is null);
            Same(at+" callbacks",Callbacks(r),Callbacks(g));
            if(r.ElementType is {} element)pending.Enqueue(element);
            if(r.KeyType is {} key)pending.Enqueue(key);
            Same(at+" polymorphism",Polymorphism(r),Polymorphism(g));
            foreach(var derived in r.PolymorphismOptions?.DerivedTypes??[])pending.Enqueue(derived.DerivedType);
            if(r.Kind==JsonTypeInfoKind.Object)
            {
                Same(at+" members",string.Join(",",r.Properties.Select(p=>p.Name)),string.Join(",",g.Properties.Select(p=>p.Name)));
                for(int i=0;i<r.Properties.Count;i++)
                {
                    var (rp,gp)=(r.Properties[i],g.Properties[i]);
                    // A member that is never written or read ([JsonIgnore]) only keeps its name; the generator types it as object.
                    if(Ignored(rp)||Ignored(gp)){Same(at+"."+rp.Name+" ignored",Ignored(rp),Ignored(gp));continue;}
                    Same(at+"."+rp.Name,Member(rp),Member(gp));
                    if(rp.PropertyType!=typeof(object))pending.Enqueue(rp.PropertyType);
                }
            }
            if((Nullable.GetUnderlyingType(type)??type) is {IsEnum:true} enumType)AssertSameEnumText(type,enumType,reflection,generated);
        }
        return seen;
    }

    /// <summary>Both options write <paramref name="value"/> as the same text, and each reads that text back to a value written the same again.</summary>
    public static string AssertSameText<T>(T value,JsonSerializerOptions reflection,JsonSerializerOptions generated,bool readBack=true)
    {
        string expected=JsonSerializer.Serialize(value,reflection),actual=JsonSerializer.Serialize(value,generated);
        Assert.Equal(expected,actual);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(expected),JsonSerializer.SerializeToUtf8Bytes(value,generated));
        if(readBack)
        {
            Assert.Equal(expected,JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(actual,generated),reflection));
            Assert.Equal(expected,JsonSerializer.Serialize(JsonSerializer.Deserialize<T>(actual,reflection),generated));
        }
        return actual;
    }

    private static void AssertSameEnumText(Type type,Type enumType,JsonSerializerOptions reflection,JsonSerializerOptions generated)
    {
        var values=Enum.GetValuesAsUnderlyingType(enumType).Cast<object>().Select(v=>Enum.ToObject(enumType,v))
            .Append(Enum.ToObject(enumType,123456)).ToArray();
        // An undefined value has no name: a converter that refuses integers refuses to write it too.
        foreach(var value in values)
            Same($"{type} value {value}",Write(value,type,reflection),Write(value,type,generated));
        foreach(var text in new[]{"0","\"0\"",JsonSerializer.Serialize(values[0],type,reflection)})
            Same($"{type} reading {text}",Read(text,type,reflection),Read(text,type,generated));
    }
    private static string Write(object value,Type type,JsonSerializerOptions options)
    {
        try{return JsonSerializer.Serialize(value,type,options);}
        catch(JsonException){return "refused";}
    }
    private static string Read(string text,Type type,JsonSerializerOptions options)
    {
        try{return "read "+Write(JsonSerializer.Deserialize(text,type,options)!,type,options);}
        catch(JsonException){return "refused";}
    }
    private static string Custom(JsonConverter converter)=>converter.GetType().Assembly==typeof(JsonSerializer).Assembly?"built-in":converter.GetType().ToString();
    private static string Callbacks(JsonTypeInfo info)=>
        $"{info.OnSerializing is not null}{info.OnSerialized is not null}{info.OnDeserializing is not null}{info.OnDeserialized is not null}";
    private static string Polymorphism(JsonTypeInfo info)=>info.PolymorphismOptions is not {} p?"none":
        $"{p.TypeDiscriminatorPropertyName}|{p.UnknownDerivedTypeHandling}|{p.IgnoreUnrecognizedTypeDiscriminators}|"+
        string.Join(",",p.DerivedTypes.Select(d=>$"{d.DerivedType}={d.TypeDiscriminator}"));
    private static bool Ignored(JsonPropertyInfo p)=>p.Get is null&&p.Set is null&&p.AssociatedParameter is null;
    private static string Member(JsonPropertyInfo p)=>string.Join("|",
        p.PropertyType,"required "+p.IsRequired,"extension "+p.IsExtensionData,"get "+(p.Get is not null),"set "+(p.Set is not null),
        "should "+(p.ShouldSerialize is not null),"converter "+(p.CustomConverter is {} c?Custom(c):"none"),"numbers "+p.NumberHandling,
        "creation "+p.ObjectCreationHandling,"order "+p.Order,"nullable "+p.IsGetNullable+"/"+p.IsSetNullable,
        p.AssociatedParameter is {} a?$"parameter {a.Position} {a.Name} {a.ParameterType} default {a.HasDefaultValue}:{DefaultOf(a)} nullable {a.IsNullable} initializer {a.IsMemberInitializer}":"no parameter");
    // Reflection reports the default of a struct parameter declared "= default" as null; both create default(T) from it.
    private static object? DefaultOf(JsonParameterInfo parameter)=>parameter.DefaultValue??(parameter.HasDefaultValue&&parameter.ParameterType.IsValueType&&
        Nullable.GetUnderlyingType(parameter.ParameterType) is null?Activator.CreateInstance(parameter.ParameterType):null);
    private static void Same<T>(string what,T expected,T actual)
    {
        if(!EqualityComparer<T>.Default.Equals(expected,actual))throw new XunitException($"{what}: reflection {expected}, generated {actual}.");
    }
}
