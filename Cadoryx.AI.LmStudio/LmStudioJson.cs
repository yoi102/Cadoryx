using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cadoryx.AI.Contracts;
using Cadoryx.Db;

namespace Cadoryx.AI.LmStudio;

/// <summary>
/// The options the tool schemas are turned into elements with: the default ones as before, or, where only generated metadata may be used
/// (<see cref="CadJsonMetadata.SourceGenerationOnly"/>), those of <see cref="LmStudioJsonContext"/>.
/// </summary>
internal static class LmStudioJson
{
    internal static JsonSerializerOptions Nodes {get;}=CadJsonMetadata.Choose(()=>JsonSerializerOptions.Default,()=>LmStudioJsonContext.Default.Options);
}

/// <summary>Default settings: a narrowed or expanded tool schema.</summary>
[JsonSerializable(typeof(JsonObject))]
internal sealed partial class LmStudioJsonContext:JsonSerializerContext;

/// <summary>The settings of the assistant settings file (<see cref="JsonSerializerDefaults.Web"/>, indented).</summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web,WriteIndented=true)]
[JsonSerializable(typeof(AiAssistantSettings))]
internal sealed partial class LmStudioSettingsJsonContext:JsonSerializerContext;

/// <summary>
/// The settings of the chat completion request (<see cref="JsonSerializerDefaults.Web"/>, nulls left out). A message's content is a text or
/// its parts, written by its runtime type.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web,DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(LmStudioChatClient.ChatCompletionRequestPayload))]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(LmStudioChatClient.MessageContentPartPayload[]))]
internal sealed partial class LmStudioChatJsonContext:JsonSerializerContext;
