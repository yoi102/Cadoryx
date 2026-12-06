using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadoryx.Agent.Codex;

// The JSON-RPC messages the client writes to the Codex app server, with the names (camel case under the web defaults) and order of the
// anonymous objects they replace. A request's parameters and a turn's input items are written by their runtime types.
internal sealed record CodexRequest(string method,long id,object @params);
internal sealed record CodexNotification(string method,object @params);
internal sealed record CodexErrorReply(long id,CodexError error);
internal sealed record CodexError(int code,string message);
internal sealed record CodexToolReply(long id,CodexToolResult result);
internal sealed record CodexToolResult(CodexContentItem[] contentItems,bool success);
internal sealed record CodexContentItem(string type,string text);
internal sealed record CodexModelListParams(int limit,bool includeHidden);
internal sealed record CodexTurnStartParams(string threadId,IReadOnlyList<object> input,string? model,string effort);
internal sealed record CodexTextInput(string type,string text);
internal sealed record CodexImageInput(string type,string url);
internal sealed record CodexThreadParams(string? threadId);
internal sealed record CodexInitializeParams(CodexClientInfo clientInfo,CodexCapabilities capabilities);
internal sealed record CodexClientInfo(string name,string title,string version);
internal sealed record CodexCapabilities(bool experimentalApi);
/// <summary>An empty object: <c>{}</c>.</summary>
internal sealed record CodexEmptyObject;
internal sealed record CodexThreadStartParams(string? model,string cwd,string approvalPolicy,string sandbox,bool ephemeral,
    string developerInstructions,CodexDynamicTool[] dynamicTools);
internal sealed record CodexDynamicTool(string name,string @namespace,string description,JsonElement inputSchema,bool deferLoading);

/// <summary>
/// The settings of the client's reflection-based options (<see cref="JsonSerializerDefaults.Web"/>), for the messages it writes, every
/// parameter object and input item they carry, and the empty result of a request answered without one.
/// </summary>
[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(object))]
[JsonSerializable(typeof(CodexRequest))]
[JsonSerializable(typeof(CodexNotification))]
[JsonSerializable(typeof(CodexErrorReply))]
[JsonSerializable(typeof(CodexToolReply))]
[JsonSerializable(typeof(CodexModelListParams))]
[JsonSerializable(typeof(CodexTurnStartParams))]
[JsonSerializable(typeof(CodexTextInput))]
[JsonSerializable(typeof(CodexImageInput))]
[JsonSerializable(typeof(CodexThreadParams))]
[JsonSerializable(typeof(CodexInitializeParams))]
[JsonSerializable(typeof(CodexEmptyObject))]
[JsonSerializable(typeof(CodexThreadStartParams))]
internal sealed partial class CodexJsonContext:JsonSerializerContext;
