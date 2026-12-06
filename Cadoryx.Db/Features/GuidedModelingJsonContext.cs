using System.Text.Json.Serialization;

namespace Cadoryx.Db.Features;

/// <summary>
/// Source-generated metadata for <see cref="GuidedModelingReport.JsonOptions"/> (see <see cref="CadJsonMetadata"/>), with the settings of the
/// reflection-based options: the recipe hash and the copied report text must be the same whichever of the two writes them.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true,MaxDepth=128,
    UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,UseStringEnumConverter=true)]
[JsonSerializable(typeof(GeometryRecipe))]
[JsonSerializable(typeof(GuidedModelingReport))]
internal sealed partial class GuidedModelingJsonContext:JsonSerializerContext;
