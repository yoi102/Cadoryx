using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Agent.Mcp;
using Cadoryx.Db;

namespace Cadoryx.Agent;

/// <summary>
/// The options of the agent's JSON that <see cref="JsonSerializer"/> used without options: the default ones as before, or, where only
/// generated metadata may be used (<see cref="CadJsonMetadata.SourceGenerationOnly"/>), those of <see cref="AgentJsonContext"/>.
/// </summary>
internal static class AgentJson
{
    internal static JsonSerializerOptions Default {get;}=CadJsonMetadata.Choose(()=>JsonSerializerOptions.Default,()=>AgentJsonContext.Default.Options);
}

/// <summary>
/// Default settings: a compacted native selection page, whose values are written by their runtime types (every type a page or its context
/// page holds is listed), and the receipt of a tool that threw.
/// </summary>
[JsonSerializable(typeof(Dictionary<string,object>))]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(JsonElement[]))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(AgentToolResultCompactor.OmittedGeometryRead[]))]
[JsonSerializable(typeof(AgentToolResultCompactor.CompleteSourceItem[]))]
[JsonSerializable(typeof(AgentNativeReadContinuation.NextReadRequest))]
[JsonSerializable(typeof(McpToolServer.ToolFailure))]
internal sealed partial class AgentJsonContext:JsonSerializerContext;
