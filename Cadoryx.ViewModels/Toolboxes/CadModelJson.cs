using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Cadoryx.Db;
using static Cadoryx.ViewModels.Toolboxes.CadAgentParameterTools;
using static Cadoryx.ViewModels.Toolboxes.CadDatumAuthoring;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using static Cadoryx.ViewModels.Toolboxes.CadAgentJsonShapes;

namespace Cadoryx.ViewModels.Toolboxes;

/// <summary>Only pure authored profile/reference types use the shared codec. Recipes and native caches never do.</summary>
internal static class CadModelJson
{
    private static readonly object MissingFieldsKey=new();
    internal sealed record MissingAuthorFields(Type RootType,Type ObjectType,string ObjectPointer,ImmutableArray<string> Names);
    internal static MissingAuthorFields? MissingFields(Exception error)=>error.Data[MissingFieldsKey] as MissingAuthorFields;
    /// <summary>The reflection-based options of the JIT (made for <see cref="Options"/> only when <see cref="CadJsonMetadata.UseReflection"/>).</summary>
    [RequiresUnreferencedCode(CadJsonMetadata.ReflectionOnly)]
    [RequiresDynamicCode(CadJsonMetadata.ReflectionOnly)]
    internal static JsonSerializerOptions CreateOptions()
    {
        var resolver=new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(RemoveUnsettable);
        return new(JsonSerializerDefaults.Web){PropertyNameCaseInsensitive=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,TypeInfoResolver=resolver,
            Converters={new JsonStringEnumConverter(allowIntegerValues:false),new IdConverterFactory()}};
    }
    /// <summary>
    /// The same settings over <see cref="CadModelJsonContext"/>, for NativeAOT: the read-only properties are removed from the generated
    /// metadata by the same modifier, and enums and identities get converters made per type instead of at run time.
    /// </summary>
    internal static JsonSerializerOptions CreateGeneratedOptions()
    {
        var options=new JsonSerializerOptions(JsonSerializerDefaults.Web){PropertyNameCaseInsensitive=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
            DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,TypeInfoResolver=CadModelJsonContext.Default.WithAddedModifier(RemoveUnsettable)};
        foreach(var converter in StrictEnumConverters)options.Converters.Add(converter);
        options.Converters.Add(new KnownIdConverterFactory());
        return options;
    }
    private static void RemoveUnsettable(JsonTypeInfo info)
    {
        if(info.Kind!=JsonTypeInfoKind.Object)return;
        foreach(var property in info.Properties.Where(p=>p.Set is null).ToArray())info.Properties.Remove(property);
    }
    private static JsonTypeInfo<T> Metadata<T>()=>(JsonTypeInfo<T>)Options.GetTypeInfo(typeof(T));
    internal static T Read<T>(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Null)throw new ArgumentException("Missing author input.");
        Validate(value,typeof(T),0,"",typeof(T));
        return value.Deserialize(Metadata<T>())??throw new ArgumentException("Missing author input.");
    }
    internal static JsonElement Write<T>(T value)=>JsonSerializer.SerializeToElement(value,Metadata<T>());
    private static Type? Element(Type type)=>type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(ImmutableArray<>)?type.GetGenericArguments()[0]:null;
    /// <summary>A settable author property: its camel-case name, type, whether the constructor requires it and its nullability.</summary>
    internal readonly record struct AuthorProperty(string Name,Type Type,bool Required,NullabilityState ReadState);
    private static AuthorProperty[] Properties(Type type)=>CadJsonMetadata.UseReflection?ReflectedProperties(type):GeneratedProperties(type,Options);
    /// <summary>The author properties as reflection finds them (the JIT): settable, not ignored, required when the widest constructor has no default.</summary>
    [RequiresUnreferencedCode(CadJsonMetadata.ReflectionOnly)]
    internal static AuthorProperty[] ReflectedProperties(Type type)
    {
        var required=ConstructorRequired(type);
        return type.GetProperties().Where(p=>p.SetMethod is not null&&p.GetCustomAttribute<JsonIgnoreAttribute>() is null)
            .Select(p=>new AuthorProperty(JsonNamingPolicy.CamelCase.ConvertName(p.Name),p.PropertyType,required.Contains(p.Name),
                new NullabilityInfoContext().Create(p).ReadState)).ToArray();
    }
    private static HashSet<string> ConstructorRequired([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type)
    {
        var constructor=type.GetConstructors().OrderByDescending(c=>c.GetParameters().Length).FirstOrDefault();
        return constructor?.GetParameters().Where(p=>!p.HasDefaultValue).Select(p=>p.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase)??[];
    }
    /// <summary>
    /// The same author properties from source-generated metadata (NativeAOT has neither the members to reflect on nor nullability
    /// information): the settable properties the modifier keeps, their constructor parameters and their compile-time nullability.
    /// A value type is created from its default constructor, so its metadata has no constructor parameters: its widest constructor
    /// (kept for NativeAOT by <see cref="ValueAuthorTypes"/>) tells which fields are required, as by reflection.
    /// </summary>
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors,typeof(Point2d))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors,typeof(Vector3d))]
    [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors,typeof(SketchEllipseGeometry))]
    [UnconditionalSuppressMessage("Trimming","IL2067",Justification="Constructors are read only for the value authors of ValueAuthorTypes, kept above.")]
    internal static AuthorProperty[] GeneratedProperties(Type type,JsonSerializerOptions options)
    {
        var valueRequired=type.IsValueType?ConstructorRequired(type):null;
        return options.GetTypeInfo(type).Properties
            .Select(p=>(Property:p,Member:p.AttributeProvider as MemberInfo))
            .Where(p=>p.Member?.GetCustomAttribute<JsonIgnoreAttribute>() is null)
            .Select(p=>new AuthorProperty(JsonNamingPolicy.CamelCase.ConvertName(p.Member?.Name??p.Property.Name),p.Property.PropertyType,
                valueRequired?.Contains(p.Member?.Name??p.Property.Name)??p.Property.AssociatedParameter is {HasDefaultValue:false},
                p.Property.IsGetNullable?NullabilityState.Nullable:NullabilityState.NotNull)).ToArray();
    }
    /// <summary>The value-type author objects; a test keeps this list complete.</summary>
    internal static readonly Type[] ValueAuthorTypes=[typeof(Point2d),typeof(Vector3d),typeof(SketchEllipseGeometry)];
    private static void Validate(JsonElement value,Type type,int depth,string pointer,Type rootType)
    {
        if(depth>24)throw new ArgumentException("Author region nesting exceeds its budget.");
        var underlying=Nullable.GetUnderlyingType(type);
        if(value.ValueKind==JsonValueKind.Null)
        {
            if(underlying is not null||!type.IsValueType)return;
            throw new ArgumentException("Null author value.");
        }
        type=underlying??type;
        if(type==typeof(string))
        {if(value.ValueKind!=JsonValueKind.String||value.GetString()!.Length>8192)throw new ArgumentException("Invalid author text.");return;}
        if(type==typeof(uint))
        {if(value.ValueKind!=JsonValueKind.Number||!value.TryGetUInt32(out _))throw new ArgumentException("Invalid author color.");return;}
        if(type==typeof(Guid)||typeof(ICadId).IsAssignableFrom(type))
        {
            if(value.ValueKind!=JsonValueKind.String||!Guid.TryParseExact(value.GetString(),"D",out var id)||id==Guid.Empty)
                throw new ArgumentException("Author identity requires a nonempty exact GUID.");return;
        }
        if(type==typeof(double))
        {if(value.ValueKind!=JsonValueKind.Number||!value.TryGetDouble(out var n)||!double.IsFinite(n)||Math.Abs(n)>1000000)throw new ArgumentException("Invalid author coordinate.");return;}
        if(type==typeof(int))
        {if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out var n)||Math.Abs((long)n)>1000000)throw new ArgumentException("Invalid author integer.");return;}
        if(type==typeof(bool))
        {if(value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))throw new ArgumentException("Invalid author boolean.");return;}
        if(type.IsEnum)
        {if(value.ValueKind!=JsonValueKind.String||!Enum.GetNames(type).Contains(value.GetString(),StringComparer.Ordinal))throw new ArgumentException("Unknown author enum.");return;}
        if(Element(type) is {} item)
        {
            if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>1050)throw new ArgumentException("Author array exceeds its budget.");
            int index=0;foreach(var element in value.EnumerateArray())
                Validate(element,item,depth+1,pointer+"/"+(index++).ToString(System.Globalization.CultureInfo.InvariantCulture),rootType);return;
        }
        var properties=Properties(type);var names=properties.Select(p=>p.Name).ToArray();
        RequireFields(value,names);
        foreach(var property in properties)
        {
            var name=property.Name;
            if(value.TryGetProperty(name,out var field))
            {
                if(field.ValueKind==JsonValueKind.Null&&property.ReadState==NullabilityState.NotNull)
                    throw new ArgumentException("Null author field: "+name+".");
                Validate(field,property.Type,depth+1,pointer+"/"+name.Replace("~","~0").Replace("/","~1"),rootType);
            }
            else if(property.Required)
            {
                // Keep the public exception type/message while carrying codec-owned
                // location data. Native/owner errors and arbitrary prose cannot mint it.
                var error=new ArgumentException("Missing author field: "+name+".");
                var missing=properties.Where(p=>p.Required&&!value.TryGetProperty(p.Name,out _)).Select(p=>p.Name).ToImmutableArray();
                error.Data[MissingFieldsKey]=new MissingAuthorFields(rootType,type,pointer,missing);throw error;
            }
        }
    }
    internal static object TypeSchema(Type type,Dictionary<string,object> definitions)
    {
        var nullable=Nullable.GetUnderlyingType(type);if(nullable is not null)return new AnyOfSchema(anyOf:new[]{TypeSchema(nullable,definitions),new TypeOnlySchema(type:"null")});
        if(type==typeof(string))return new MaxLengthSchema(type:"string",maxLength:8192);
        if(type==typeof(uint))return new UnsignedSchema(type:"integer",minimum:0L,maximum:(long)uint.MaxValue);
        if(type==typeof(Guid)||typeof(ICadId).IsAssignableFrom(type))return new UuidSchema(type:"string",format:"uuid",minLength:36,maxLength:36);
        if(type==typeof(double))return new RangeSchema(type:"number",minimum:-1000000,maximum:1000000);
        if(type==typeof(int))return new RangeSchema(type:"integer",minimum:-1000000,maximum:1000000);
        if(type==typeof(bool))return new TypeOnlySchema(type:"boolean");
        if(type.IsEnum)return new Dictionary<string,object>{["type"]="string",["enum"]=Enum.GetNames(type)};
        if(Element(type) is {} item)return new BoundedArraySchema(type:"array",items:TypeSchema(item,definitions),maxItems:1050);
        var name=type.Name;
        if(!definitions.ContainsKey(name))
        {
            definitions[name]=new EmptyObject();var properties=Properties(type);
            definitions[name]=new ObjectSchema(type:"object",properties:properties.ToDictionary(p=>p.Name,p=>
                !p.Type.IsValueType&&p.ReadState==NullabilityState.Nullable?
                    new AnyOfSchema(anyOf:new[]{TypeSchema(p.Type,definitions),new TypeOnlySchema(type:"null")}):TypeSchema(p.Type,definitions)),
                required:properties.Where(p=>p.Required).Select(p=>p.Name).ToArray(),additionalProperties:false);
        }
        return new Dictionary<string,object>{["$ref"]="#/$defs/"+name};
    }
    internal static FeatureDefinition Input(DocumentSnapshot doc,DefinitionId part,JsonElement args)
    {
        RequireFields(args,["featureId","revision"]);var id=new FeatureId(RequiredGuid(args,"featureId"));
        var feature=doc.Features.GetValueOrDefault(id)??throw new ArgumentException("Exact input feature is missing.");
        if(feature.PartId!=part||feature.IsStale||feature.IsSuppressed||feature.Result.Revision.Value!=RequiredGuid(args,"revision"))
            throw new ArgumentException("Input feature is foreign, blocked or has an old result revision.");
        return feature;
    }
    internal static object Input(FeatureDefinition feature)=>new FeatureInputJson(featureId:feature.Id.ToString(),revision:feature.Result.Revision.ToString());
    internal static ExactTopologySelection Selection(DocumentSnapshot doc,DefinitionId part,JsonElement args,HistoryShapeKind kind=HistoryShapeKind.Face)
    {
        RequireFields(args,["featureId","revision","asset","fingerprint","index","kind","adapterVersion"]);
        var feature=doc.Features.GetValueOrDefault(new(RequiredGuid(args,"featureId")))??throw new ArgumentException("Exact face source is missing.");
        var selection=new ExactTopologySelection(doc.Id,feature.Id,new(RequiredGuid(args,"revision")),new(RequiredString(args,"asset",64)),
            RequiredString(args,"fingerprint",64),Integer(args,"index",null,0,100000),EnumValue<HistoryShapeKind>(args,"kind"),RequiredString(args,"adapterVersion",128));
        selection.Validate();
        if(feature.PartId!=part||feature.IsStale||feature.IsSuppressed||feature.Result.Revision!=selection.Revision||feature.Result.AssetId!=selection.Asset||selection.Kind!=kind)
            throw new ArgumentException("Exact face identity is foreign, blocked or changed.");
        return selection;
    }
    internal static bool Bool(JsonElement args,string name,bool fallback=false)=>args.TryGetProperty(name,out var value)?
        value.ValueKind is JsonValueKind.True or JsonValueKind.False?value.GetBoolean():throw new ArgumentException("Invalid "+name+" boolean."):fallback;
    internal static JsonElement[] Array(JsonElement args,string name,int minimum=0,int maximum=256)
    {
        if(!args.TryGetProperty(name,out var value)||value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()<minimum||value.GetArrayLength()>maximum)
            throw new ArgumentException("Invalid "+name+" array budget.");return value.EnumerateArray().ToArray();
    }
    private sealed class IdConverterFactory:JsonConverterFactory
    {
        public override bool CanConvert(Type type)=>typeof(ICadId).IsAssignableFrom(type);
        public override JsonConverter CreateConverter(Type type,JsonSerializerOptions options)=>(JsonConverter)Activator.CreateInstance(typeof(IdConverter<>).MakeGenericType(type))!;
    }
    private sealed class IdConverter<T>:JsonConverter<T> where T:struct,ICadId
    {
        public override T Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {var id=reader.GetGuid();if(id==Guid.Empty)throw new JsonException("Empty identity.");return (T)Activator.CreateInstance(typeof(T),id)!;}
        public override void Write(Utf8JsonWriter writer,T value,JsonSerializerOptions options)=>writer.WriteStringValue(value.Value);
    }
    /// <summary>
    /// <see cref="IdConverterFactory"/> without run-time generic instantiation: a converter per identity type of Cadoryx.Db. An identity
    /// type missing here is refused rather than written as an object, so generated JSON never silently differs.
    /// </summary>
    internal static readonly IReadOnlyDictionary<Type,JsonConverter> IdConverters=new Dictionary<Type,JsonConverter>
    {
        [typeof(DocumentId)]=new KnownIdConverter<DocumentId>(id=>new(id)),[typeof(DocumentStateId)]=new KnownIdConverter<DocumentStateId>(id=>new(id)),
        [typeof(DefinitionId)]=new KnownIdConverter<DefinitionId>(id=>new(id)),[typeof(ComponentSlotId)]=new KnownIdConverter<ComponentSlotId>(id=>new(id)),
        [typeof(AssemblyConstraintId)]=new KnownIdConverter<AssemblyConstraintId>(id=>new(id)),[typeof(BodyId)]=new KnownIdConverter<BodyId>(id=>new(id)),
        [typeof(FeatureId)]=new KnownIdConverter<FeatureId>(id=>new(id)),[typeof(SketchId)]=new KnownIdConverter<SketchId>(id=>new(id)),
        [typeof(DatumId)]=new KnownIdConverter<DatumId>(id=>new(id)),[typeof(LayerId)]=new KnownIdConverter<LayerId>(id=>new(id)),
        [typeof(MaterialId)]=new KnownIdConverter<MaterialId>(id=>new(id)),[typeof(GeometryRevisionId)]=new KnownIdConverter<GeometryRevisionId>(id=>new(id)),
        [typeof(HistoryQueryId)]=new KnownIdConverter<HistoryQueryId>(id=>new(id)),[typeof(TopologyReferenceId)]=new KnownIdConverter<TopologyReferenceId>(id=>new(id)),
        [typeof(SketchEntityId)]=new KnownIdConverter<SketchEntityId>(id=>new(id)),[typeof(SketchConstraintId)]=new KnownIdConverter<SketchConstraintId>(id=>new(id))
    };
    private sealed class KnownIdConverterFactory:JsonConverterFactory
    {
        public override bool CanConvert(Type type)=>typeof(ICadId).IsAssignableFrom(type);
        public override JsonConverter CreateConverter(Type type,JsonSerializerOptions options)=>IdConverters.TryGetValue(type,out var converter)?converter:
            throw new NotSupportedException("No identity converter for "+type.FullName+" in CadModelJson.IdConverters.");
    }
    private sealed class KnownIdConverter<T>(Func<Guid,T> create):JsonConverter<T> where T:struct,ICadId
    {
        public override T Read(ref Utf8JsonReader reader,Type type,JsonSerializerOptions options)
        {var id=reader.GetGuid();if(id==Guid.Empty)throw new JsonException("Empty identity.");return create(id);}
        public override void Write(Utf8JsonWriter writer,T value,JsonSerializerOptions options)=>writer.WriteStringValue(value.Value);
    }
    /// <summary>
    /// The JsonStringEnumConverter(allowIntegerValues:false) of the reflection options, made per enum type of the author contracts. An
    /// enum missing here is still written by name (the context's UseStringEnumConverter), only numbers would be accepted when read.
    /// </summary>
    internal static readonly JsonConverter[] StrictEnumConverters=
    [
        new JsonStringEnumConverter<DrawingCaptionLanguage>(allowIntegerValues:false),new JsonStringEnumConverter<DrawingDatumFeatureType>(allowIntegerValues:false),
        new JsonStringEnumConverter<DrawingGeometricCharacteristic>(allowIntegerValues:false),new JsonStringEnumConverter<DrawingMaterialCondition>(allowIntegerValues:false),
        new JsonStringEnumConverter<DrawingMeasureKind>(allowIntegerValues:false),new JsonStringEnumConverter<DrawingPaperFormat>(allowIntegerValues:false),
        new JsonStringEnumConverter<DrawingProjectionMethod>(allowIntegerValues:false),new JsonStringEnumConverter<DrawingStandard>(allowIntegerValues:false),
        new JsonStringEnumConverter<DrawingToleranceTarget>(allowIntegerValues:false),new JsonStringEnumConverter<DrawingViewKind>(allowIntegerValues:false),
        new JsonStringEnumConverter<ClearanceFit>(allowIntegerValues:false),new JsonStringEnumConverter<ThreadHand>(allowIntegerValues:false),
        new JsonStringEnumConverter<ThreadHoleRepresentation>(allowIntegerValues:false),new JsonStringEnumConverter<LengthUnit>(allowIntegerValues:false),
        new JsonStringEnumConverter<SketchCurveExpressionKind>(allowIntegerValues:false),new JsonStringEnumConverter<SketchFreeformKind>(allowIntegerValues:false),
        new JsonStringEnumConverter<SketchPointOrigin>(allowIntegerValues:false)
    ];
    // After the converter tables the generated options take: static fields are initialized in this order. Read-only from the start, as
    // their first use made them before.
    internal static readonly JsonSerializerOptions Options=CadJsonMetadata.ReadOnly(CadJsonMetadata.UseReflection?CreateOptions():CreateGeneratedOptions());
    internal sealed record MaxLengthSchema(string type,int maxLength);
    internal sealed record UnsignedSchema(string type,long minimum,long maximum);
    internal sealed record BoundedArraySchema(string type,object items,int maxItems);
    internal sealed record FeatureInputJson(string featureId,string revision);
}

/// <summary>
/// Generated metadata of the author codec, with the settings of <see cref="CadModelJson.CreateOptions"/>: every type read, written or
/// described (TypeSchema) by <see cref="CadModelJson"/>, and the drawing authors written behind object.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web,PropertyNameCaseInsensitive=false,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull,UseStringEnumConverter=true)]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(ImmutableArray<Guid>))]
[JsonSerializable(typeof(ImmutableArray<double>))]
[JsonSerializable(typeof(ImmutableArray<int>))]
[JsonSerializable(typeof(ImmutableArray<ComponentSlotId>))]
[JsonSerializable(typeof(ContourRadiusLaw))]
[JsonSerializable(typeof(ImmutableArray<ContourRadiusSample>))]
[JsonSerializable(typeof(ImmutableArray<ContourRadiusPole>))]
[JsonSerializable(typeof(Point2d))]
[JsonSerializable(typeof(MetricClearanceSpec))]
[JsonSerializable(typeof(MetricThreadSpec))]
[JsonSerializable(typeof(SketchProfile))]
[JsonSerializable(typeof(SketchProfileReference))]
[JsonSerializable(typeof(SketchPathReference))]
[JsonSerializable(typeof(ImmutableArray<SketchBoundaryCurve>))]
[JsonSerializable(typeof(ImmutableArray<SketchPoint>))]
[JsonSerializable(typeof(ImmutableArray<SketchLine>))]
[JsonSerializable(typeof(ImmutableArray<SketchCircle>))]
[JsonSerializable(typeof(ImmutableArray<SketchArc>))]
[JsonSerializable(typeof(ImmutableArray<SketchBezier>))]
[JsonSerializable(typeof(ImmutableArray<SketchSpline>))]
[JsonSerializable(typeof(ImmutableArray<SketchEllipse>))]
[JsonSerializable(typeof(ImmutableArray<SketchFreeform>))]
[JsonSerializable(typeof(DrawingSheetAuthor))]
[JsonSerializable(typeof(DrawingViewAuthor))]
[JsonSerializable(typeof(DrawingDimensionAuthor))]
[JsonSerializable(typeof(DrawingDatumAuthor))]
[JsonSerializable(typeof(DrawingControlAuthor))]
[JsonSerializable(typeof(DrawingBalloonAuthor))]
[JsonSerializable(typeof(DrawingHoleTableAuthor))]
[JsonSerializable(typeof(DrawingFieldAuthor))]
[JsonSerializable(typeof(DrawingNoteAuthor))]
[JsonSerializable(typeof(DrawingPartsAuthor))]
[JsonSerializable(typeof(DrawingZonesAuthor))]
internal sealed partial class CadModelJsonContext:JsonSerializerContext;
