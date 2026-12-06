using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Db;
using Cadoryx.Editor.Cam;

namespace Cadoryx.Editor;

/// <summary>
/// The options of the editor's JSON that <see cref="JsonSerializer"/> used without options: the default ones as before, or, where only
/// generated metadata may be used (<see cref="CadJsonMetadata.SourceGenerationOnly"/>), those of <see cref="EditorJsonContext"/>.
/// </summary>
internal static class EditorJson
{
    internal static JsonSerializerOptions Default {get;}=CadJsonMetadata.Choose(()=>JsonSerializerOptions.Default,()=>EditorJsonContext.Default.Options);
}

/// <summary>Writes an enumeration as its name and refuses integers, as <c>new JsonStringEnumConverter(allowIntegerValues: false)</c> does.</summary>
internal sealed class StrictEnumConverter<TEnum>():JsonStringEnumConverter<TEnum>(null,allowIntegerValues:false) where TEnum:struct,Enum;

/// <summary>Default settings: a material edit receipt and the inputs a CAM path is hashed from.</summary>
[JsonSerializable(typeof(CadMaterialAuthoringService.EditReceipt))]
[JsonSerializable(typeof(CamService.CamInputs))]
internal sealed partial class EditorJsonContext:JsonSerializerContext;

/// <summary>
/// The settings of the material authoring's options: camel case, depth 32, no unknown members, every enumeration of a material appearance
/// by name only (a new one must be listed here; the equivalence test lists them from the reflection-based contract).
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,MaxDepth=32,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
    Converters=new[]{typeof(StrictEnumConverter<CadMaterialShading>),typeof(StrictEnumConverter<CadMaterialCulling>),
        typeof(StrictEnumConverter<CadMaterialAlphaMode>),typeof(StrictEnumConverter<CadTextureFilter>),typeof(StrictEnumConverter<CadTextureAnisotropy>)})]
[JsonSerializable(typeof(CadMaterialAppearance))]
[JsonSerializable(typeof(CadMaterialAuthoringService.BodyPage))]
[JsonSerializable(typeof(CadMaterialAuthoringService.MaterialPage))]
[JsonSerializable(typeof(CadMaterialAuthoringService.ContractReceipt))]
internal sealed partial class EditorMaterialJsonContext:JsonSerializerContext;
