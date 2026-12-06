using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadoryx.Pdm;

/// <summary>Writes an enumeration as its name and refuses integers, as <c>new JsonStringEnumConverter(null, allowIntegerValues: false)</c> does.</summary>
internal sealed class StrictEnumConverter<TEnum>():JsonStringEnumConverter<TEnum>(null,allowIntegerValues:false) where TEnum:struct,Enum;

/// <summary>
/// The vault records (manifest, head, journal events) with the settings of their reflection-based options in <see cref="VaultRecords"/>: camel
/// case, depth 16, no unknown members, nullable annotations and required constructor parameters respected, enumerations by name only (a new
/// one must be listed here; the equivalence test lists them from the reflection-based contract).
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,MaxDepth=16,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,
    Converters=new[]{typeof(StrictEnumConverter<VaultVersionState>),typeof(StrictEnumConverter<VaultRelationKind>)})]
[JsonSerializable(typeof(VaultManifest))]
[JsonSerializable(typeof(VaultHead))]
[JsonSerializable(typeof(VaultEvent))]
internal sealed partial class PdmJsonContext:JsonSerializerContext;
