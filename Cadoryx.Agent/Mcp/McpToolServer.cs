using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.AI.Contracts;
using Cadoryx.Db;

namespace Cadoryx.Agent.Mcp;

/// <summary>
/// Model Context Protocol server for an agent tool set: answers the JSON-RPC 2.0 messages of one MCP connection
/// (initialize, ping, tools/list, tools/call, notifications/cancelled). Transport-free: the caller frames messages, and gives each
/// client (a pipe connection, an HTTP session) its own server so request ids and their cancellation stay that client's.
/// Tool results are the tool set's own JSON receipts, returned as text content; a receipt with
/// <c>"success": false</c> is marked <c>isError</c> so the client sees the refusal as a tool error.
/// </summary>
public sealed class McpToolServer
{
    /// <summary>Protocol revisions this server speaks; the newest is offered to clients asking for another one.</summary>
    public static IReadOnlyList<string> SupportedProtocolVersions {get;}=["2025-06-18","2025-03-26","2024-11-05"];
    public const int MaximumBatchSize=64;
    private readonly IAgentToolset tools;
    private readonly Func<IReadOnlyList<AiToolDefinition>> definitions;
    private readonly string name,version,instructions;
    private readonly ConcurrentDictionary<string,CancellationTokenSource> running=new();
    /// <summary>The receipt of a tool that threw, written with these names in this order.</summary>
    internal sealed record ToolFailure(bool success,string message);

    public McpToolServer(IAgentToolset tools,Func<IReadOnlyList<AiToolDefinition>> definitions,string name,string version,string instructions)
    {
        this.tools=tools??throw new ArgumentNullException(nameof(tools));
        this.definitions=definitions??throw new ArgumentNullException(nameof(definitions));
        this.name=name;this.version=version;this.instructions=instructions;
    }

    /// <summary>Whether a message is a single <c>initialize</c> request, which a transport with sessions answers by opening one.</summary>
    public static bool IsInitializeRequest(string message)
    {
        if(!message.Contains("\"initialize\"",StringComparison.Ordinal))return false;
        try
        {
            return JsonNode.Parse(message) is JsonObject request&&request.ContainsKey("id")&&
                request["method"] is JsonValue method&&method.GetValueKind()==JsonValueKind.String&&(string?)method=="initialize";
        }
        catch(JsonException){return false;}
    }

    /// <summary>Handles one JSON-RPC message (or batch); returns the response text, or null when nothing is answered.</summary>
    public async Task<string?> HandleAsync(string message,CancellationToken cancellationToken)
    {
        JsonNode? root;
        try{root=JsonNode.Parse(message);}
        catch(JsonException){return Error(null,-32700,"Parse error").ToJsonString();}
        if(root is JsonArray batch)
        {
            if(batch.Count==0)return Error(null,-32600,"Invalid Request").ToJsonString();
            if(batch.Count>MaximumBatchSize)return Error(null,-32600,$"Batch exceeds the maximum of {MaximumBatchSize} requests.").ToJsonString();
            var replies=await Task.WhenAll(batch.Select(item=>HandleOneAsync(item,cancellationToken)));
            var answered=new JsonArray(replies.Where(r=>r is not null).Select(r=>(JsonNode)r!).ToArray());
            return answered.Count==0?null:answered.ToJsonString();
        }
        return (await HandleOneAsync(root,cancellationToken))?.ToJsonString();
    }

    private async Task<JsonObject?> HandleOneAsync(JsonNode? node,CancellationToken cancellationToken)
    {
        if(node is not JsonObject request||request["jsonrpc"]?.GetValueKind()!=JsonValueKind.String||(string?)request["jsonrpc"]!="2.0"||
           request["method"] is not JsonValue methodValue||methodValue.GetValueKind()!=JsonValueKind.String)
        {
            // A response sent to us (we never send requests) or a malformed message.
            if(node is JsonObject reply&&reply.ContainsKey("id")&&(reply.ContainsKey("result")||reply.ContainsKey("error")))return null;
            return Error(IdOf(node),-32600,"Invalid Request");
        }
        string method=(string)methodValue!;
        bool notification=!request.ContainsKey("id");
        var id=request["id"]?.DeepClone();
        var parameters=request["params"] as JsonObject;
        if(notification)
        {
            if(method=="notifications/cancelled"&&parameters?["requestId"] is {} cancelled&&IsValidId(cancelled)&&running.TryGetValue(Key(cancelled),out var source))
            {
                try{source.Cancel();}
                catch(ObjectDisposedException){}
            }
            return null;
        }
        if(!IsValidId(id))return Error(null,-32600,"Invalid Request: id must be a string or number.");
        try
        {
            return method switch
            {
                "initialize"=>Result(id,Initialize(parameters)),
                "ping"=>Result(id,new JsonObject()),
                "tools/list"=>Result(id,ListTools()),
                "tools/call"=>Result(id,await CallToolAsync(id!,parameters,cancellationToken)),
                _=>Error(id,-32601,$"Method not found: {method}")
            };
        }
        catch(McpInvalidParamsException error){return Error(id,-32602,error.Message);}
        catch(OperationCanceledException) when(!cancellationToken.IsCancellationRequested){return Error(id,-32800,"Request cancelled");}
    }

    private JsonObject Initialize(JsonObject? parameters)
    {
        var requested=parameters?["protocolVersion"]?.GetValueKind()==JsonValueKind.String?(string?)parameters["protocolVersion"]:null;
        var agreed=requested is not null&&SupportedProtocolVersions.Contains(requested)?requested:SupportedProtocolVersions[0];
        return new JsonObject
        {
            ["protocolVersion"]=agreed,
            ["capabilities"]=new JsonObject{["tools"]=new JsonObject{["listChanged"]=false}},
            ["serverInfo"]=new JsonObject{["name"]=name,["version"]=version},
            ["instructions"]=instructions
        };
    }

    private JsonObject ListTools()
    {
        var list=new JsonArray();
        foreach(var tool in definitions())
            list.Add((JsonNode)new JsonObject
            {
                ["name"]=tool.Name,
                ["description"]=tool.Description,
                ["inputSchema"]=JsonNode.Parse(tool.Parameters.GetRawText())
            });
        return new JsonObject{["tools"]=list};
    }

    private async Task<JsonObject> CallToolAsync(JsonNode id,JsonObject? parameters,CancellationToken cancellationToken)
    {
        if(parameters?["name"] is not JsonValue nameValue||nameValue.GetValueKind()!=JsonValueKind.String)
            throw new McpInvalidParamsException("tools/call needs a tool name.");
        string tool=(string)nameValue!;
        if(!definitions().Any(d=>d.Name==tool))throw new McpInvalidParamsException($"Unknown tool: {tool}");
        var arguments=parameters["arguments"];
        if(arguments is not null and not JsonObject)throw new McpInvalidParamsException("Tool arguments must be a JSON object.");
        using var source=CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        string key=Key(id);running[key]=source;
        try
        {
            string receipt;
            try{receipt=await tools.ExecuteAsync(new AiToolCall("mcp-"+key,tool,arguments?.ToJsonString()??"{}"),source.Token);}
            catch(OperationCanceledException){throw;}
            catch(Exception error)
            {
                // A tool that throws is a tool error for the model to read, not a protocol failure.
                receipt=JsonSerializer.Serialize(new ToolFailure(false,error.Message),AgentJson.Default.TypeInfo<ToolFailure>());
            }
            return new JsonObject
            {
                ["content"]=new JsonArray(new JsonObject{["type"]="text",["text"]=receipt}),
                ["isError"]=IsRefusal(receipt)
            };
        }
        finally{running.TryRemove(key,out _);}
    }

    private static bool IsRefusal(string receipt)
    {
        try
        {
            using var parsed=JsonDocument.Parse(receipt);
            return parsed.RootElement.ValueKind==JsonValueKind.Object&&
                parsed.RootElement.TryGetProperty("success",out var success)&&success.ValueKind==JsonValueKind.False;
        }
        catch(JsonException){return false;}
    }

    private static bool IsValidId(JsonNode? id)=>id is JsonValue value&&value.GetValueKind() is JsonValueKind.String or JsonValueKind.Number;
    private static string Key(JsonNode id)=>id.ToJsonString();
    private static JsonNode? IdOf(JsonNode? node)=>node is JsonObject o?o["id"]?.DeepClone():null;
    private static JsonObject Result(JsonNode? id,JsonObject result)=>new(){["jsonrpc"]="2.0",["id"]=id,["result"]=result};
    private static JsonObject Error(JsonNode? id,int code,string message)=>
        new(){["jsonrpc"]="2.0",["id"]=id,["error"]=new JsonObject{["code"]=code,["message"]=message}};
}

internal sealed class McpInvalidParamsException(string message):Exception(message);
