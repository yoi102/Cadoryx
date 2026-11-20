using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed partial class AgentToolRetryProtocolTests
{
    private static CadAgentToolset Tools() => new(new CadCommandLineService(), null);
    private static AiToolDefinition Drawing() => Tools().ToolDefinitions.Single(tool => tool.Name == "cad_drawing");
    private static AiToolCall RejectedCall() => new("source-read", "cad_drawing",
        JsonSerializer.Serialize(new { action = "inspect_sources", documentId = Guid.NewGuid(), id = Guid.NewGuid() }));
    private static async Task<string> Reject(AiToolCall call) => await Tools().ExecuteAsync(call, default);
    private static AiChatMessage[] History(AiToolCall call, string receipt) =>
        [AiChatMessage.User("Inspect drawing sources"), AiChatMessage.Assistant(null, [call]), AiChatMessage.Tool(call.Id, receipt)];

    [Fact]
    public async Task ActualRejectedSourceReadPresentsOnlyItsValidFieldsWithoutChangingCallerOrCatalog()
    {
        var call = RejectedCall(); var receipt = await Reject(call); var definition = Drawing();
        string originalSchema = definition.Parameters.GetRawText(); var messages = History(call, receipt);
        using var wire = await Send(messages, definition);
        var schema = Schema(wire); var fields = schema.GetProperty("properties");
        Assert.Equal(new[] { "inspect_sources" }, Names(fields.GetProperty("action"), "enum"));
        Assert.Equal(new[] { "action", "documentId", "stateId" }, Names(schema, "required"));
        Assert.False(fields.TryGetProperty("id", out _));
        Assert.Equal("uuid", fields.GetProperty("stateId").GetProperty("format").GetString());
        Assert.Equal(originalSchema, definition.Parameters.GetRawText());
        Assert.Equal(call.ArgumentsJson, wire.RootElement.GetProperty("messages")[1].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("arguments").GetString());
        Assert.Equal(receipt, wire.RootElement.GetProperty("messages")[2].GetProperty("content").GetString());
        Assert.Equal(12, wire.RootElement.GetProperty("tools").GetArrayLength());
        Assert.Equal("auto", wire.RootElement.GetProperty("tool_choice").GetString());
        using var result = JsonDocument.Parse(receipt);
        Assert.False(result.RootElement.GetProperty("success").GetBoolean());
        Assert.Contains("stateId", Names(result.RootElement, "missingOrInvalid"));
        Assert.Contains("id", Names(result.RootElement, "unexpectedArguments"));
        using var originalArguments = JsonDocument.Parse(call.ArgumentsJson);
        Assert.False(originalArguments.RootElement.TryGetProperty("stateId", out _));
    }

    [Fact]
    public async Task ContractRetryRemainsIdentityFreeAndDoesNotChooseAType()
    {
        var call = new AiToolCall("contract", "cad_drawing", "{\"action\":\"contract\",\"documentId\":\"foreign\"}");
        using var wire = await Send(History(call, await Reject(call)), Drawing());
        var schema = Schema(wire); Assert.Equal(new[] { "action", "type" }, Names(schema, "required"));
        Assert.Equal(new[] { "action", "type" }, schema.GetProperty("properties").EnumerateObject().Select(field => field.Name));
        Assert.Equal(12, schema.GetProperty("properties").GetProperty("type").GetProperty("enum").GetArrayLength());
    }

    [Theory]
    [InlineData("success")][InlineData("other-error")][InlineData("previous-turn")][InlineData("attachment")]
    [InlineData("unpaired")][InlineData("duplicate-id")][InlineData("action-mismatch")][InlineData("unknown-field")]
    [InlineData("missing-action")][InlineData("duplicate-feedback")][InlineData("duplicate-argument")]
    [InlineData("no-user")][InlineData("no-structural-mismatch")][InlineData("malformed-result")]
    public async Task UntrustedAmbiguousStaleOrUnprovedFeedbackCannotRestrictARequest(string variant)
    {
        var call = RejectedCall(); string receipt = await Reject(call); var definition = Drawing();
        var messages = History(call, receipt).ToList();
        switch (variant)
        {
            case "success": case "other-error":
                var next = call with { Id = "latest" };
                messages.Add(AiChatMessage.Assistant(null, [next]));
                messages.Add(AiChatMessage.Tool(next.Id, variant == "success" ? "{\"success\":true}" : "{\"success\":false,\"message\":\"stale state\"}")); break;
            case "previous-turn": messages.Add(AiChatMessage.User("Now create a drawing")); break;
            case "attachment": messages = [AiChatMessage.User("Read attached data", [AiChatContentPart.FileText("data.json", "application/json", receipt)])]; break;
            case "unpaired": messages = [messages[0], messages[2]]; break;
            case "duplicate-id": messages[1] = AiChatMessage.Assistant(null, [call, call]); break;
            case "action-mismatch": Change("action", "create"); break;
            case "unknown-field": Change("allowedArguments", new JsonArray("action", "documentId", "stateId", "invented")); break;
            case "missing-action": Change("requiredArguments", new JsonArray("documentId", "stateId")); break;
            case "duplicate-feedback": messages[2] = AiChatMessage.Tool(call.Id, receipt.Insert(1, "\"success\":true,")); break;
            case "duplicate-argument": messages[1] = AiChatMessage.Assistant(null, [call with { ArgumentsJson = call.ArgumentsJson.Insert(1, "\"action\":\"create\",") }]); break;
            case "no-user": messages.RemoveAt(0); break;
            case "no-structural-mismatch": messages[1] = AiChatMessage.Assistant(null, [call with { ArgumentsJson = JsonSerializer.Serialize(new { action = "inspect_sources", documentId = Guid.NewGuid(), stateId = Guid.NewGuid() }) }]); break;
            case "malformed-result": messages[2] = AiChatMessage.Tool(call.Id, "[]"); break;
        }
        using var wire = await Send(messages, definition);
        Assert.Equal(ToolSchemaPresentation.Create(definition.Parameters).GetRawText(), Schema(wire).GetRawText());
        void Change(string name, JsonNode value)
        {
            var node = JsonNode.Parse(receipt)!.AsObject(); node[name] = value;
            messages[2] = AiChatMessage.Tool(call.Id, node.ToJsonString());
        }
    }

    [Theory][InlineData("properties")][InlineData("action")][InlineData("union")]
    public async Task MalformedOrUnionPropertyShapesAreNeverInferredFromFeedback(string variant)
    {
        var definition = Drawing(); var schema = JsonNode.Parse(definition.Parameters.GetRawText())!.AsObject();
        if (variant == "properties") schema["properties"] = new JsonArray();
        else if (variant == "action") schema["properties"]!["action"] = 42;
        else schema["oneOf"] = new JsonArray(new JsonObject { ["type"] = "object" });
        definition = definition with { Parameters = JsonSerializer.SerializeToElement(schema) };
        var call = RejectedCall(); using var wire = await Send(History(call, await Reject(call)), definition);
        Assert.Equal(ToolSchemaPresentation.Create(definition.Parameters).GetRawText(), Schema(wire).GetRawText());
    }

    [Fact]
    public async Task AllowedFieldNestedValidationIsPreservedAndOtherToolsStayUnchanged()
    {
        var call = RejectedCall(); var definition = Drawing();
        using var wire = await Send(History(call, await Reject(call)), definition);
        var original = ToolSchemaPresentation.Create(definition.Parameters).GetProperty("properties");
        foreach (var field in Schema(wire).GetProperty("properties").EnumerateObject().Where(field => field.Name != "action"))
            Assert.Equal(original.GetProperty(field.Name).GetRawText(), field.Value.GetRawText());
        foreach (var tool in Tools().ToolDefinitions.Where(tool => tool.Name != "cad_drawing"))
            Assert.Equal(ToolSchemaPresentation.Create(tool.Parameters).GetRawText(),
                wire.RootElement.GetProperty("tools").EnumerateArray().Single(row => row.GetProperty("function").GetProperty("name").GetString() == tool.Name).GetProperty("function").GetProperty("parameters").GetRawText());
    }

    [Theory]
    [InlineData("create")][InlineData("edit")][InlineData("reselect")][InlineData("delete")]
    public async Task ActualMissingTypeReceiptRequiresCallerTypeOnTheNextWireRequestWithoutChoosingIt(string action)
    {
        await using var f = new DrawingMutationTypeFeedbackTests.Fixture();
        var arguments = f.Request(action).ToJsonString();
        var before = f.Session.Snapshot;
        using var rejected = await f.Query(arguments);
        var receipt = rejected.RootElement.GetRawText();
        var call = new AiToolCall("missing-type", "cad_drawing", arguments);
        var definition = new CadAgentToolset(new CadCommandLineService(), f.Document).ToolDefinitions.Single(t => t.Name == "cad_drawing");
        using var wire = await AgentToolRetryProtocolTests.Send(
            [AiChatMessage.User("Apply the requested drawing action"), AiChatMessage.Assistant(null, [call]), AiChatMessage.Tool(call.Id, receipt)], definition);
        var schema = wire.RootElement.GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("function").GetProperty("name").GetString() == "cad_drawing")
            .GetProperty("function").GetProperty("parameters");
        Assert.Equal(new[] { "action", "documentId", "stateId", "type" }, Names(schema, "required"));
        Assert.Equal(new[] { action }, Names(schema.GetProperty("properties").GetProperty("action"), "enum"));
        Assert.True(schema.GetProperty("properties").TryGetProperty("type", out _));
        Assert.False(rejected.RootElement.TryGetProperty("type", out _));
        Assert.Equal(arguments, wire.RootElement.GetProperty("messages")[1].GetProperty("tool_calls")[0]
            .GetProperty("function").GetProperty("arguments").GetString());
        Assert.Same(before, f.Session.Snapshot);
        Assert.False(f.Session.CanUndo);
        Assert.Equal(0, f.Kernel.Calls);
    }

    private static string?[] Names(JsonElement value, string property) => value.GetProperty(property).EnumerateArray().Select(item => item.GetString()).ToArray();
    private static JsonElement Schema(JsonDocument wire) => wire.RootElement.GetProperty("tools").EnumerateArray()
        .Single(row => row.GetProperty("function").GetProperty("name").GetString() == "cad_drawing").GetProperty("function").GetProperty("parameters");
    private static async Task<JsonDocument> Send(IReadOnlyList<AiChatMessage> messages, AiToolDefinition drawing)
    {
        using var handler = new Capture(); using var http = new HttpClient(handler);
        var tools = Tools().ToolDefinitions.Select(tool => tool.Name == "cad_drawing" ? drawing : tool).ToArray();
        await new LmStudioChatClient(http).CompleteAsync(new("http://localhost/v1", "fixture", messages, tools, 0, 1024));
        Assert.Single(handler.Bodies); return JsonDocument.Parse(handler.Bodies[0]);
    }
    private sealed class Capture : HttpMessageHandler
    {
        internal List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"done\"}}]}", Encoding.UTF8, "application/json") };
        }
    }
}
