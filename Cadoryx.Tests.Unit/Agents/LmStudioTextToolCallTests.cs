using System.Net;
using System.Text;
using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Xunit;

namespace Cadoryx.Tests.Agents;

/// <summary>
/// Local Qwen-family models sometimes write their tool call as text in the answer and LM Studio
/// leaves <c>tool_calls</c> empty; a 2026-11-26 probe turn ended there because the text was taken
/// as the final answer. Only answers made entirely of complete blocks for offered tools are recovered.
/// </summary>
public sealed class LmStudioTextToolCallTests
{
    private static readonly AiToolDefinition Command = new("cad_command", "Run a command", JsonSerializer.SerializeToElement(new
    {
        type = "object",
        properties = new { command = new { type = "string" }, count = new { type = "integer" }, scale = new { type = "number" } }
    }));
    private static readonly AiToolDefinition Status = new("cad_status", "Read status", JsonSerializer.SerializeToElement(new { type = "object" }));

    private static async Task<AiChatCompletion> Complete(string content, string reason = "stop", bool finalOnly = false)
    {
        var body = "{\"model\":\"fixture\",\"choices\":[{\"finish_reason\":\"" + reason + "\",\"message\":{\"content\":" +
                   JsonSerializer.Serialize(content) + ",\"tool_calls\":null}}]}";
        using var http = new HttpClient(new Reply(body));
        return await new LmStudioChatClient(http).CompleteAsync(
            new AiChatRequest("http://localhost/v1", "fixture", [AiChatMessage.User("Undo")], [Command, Status], .2, 1024)
            { FinalResponseOnly = finalOnly });
    }

    [Fact]
    public async Task TheActualQwenStyleAnswerFromTheProbeBecomesTheCallItSpells()
    {
        var completion = await Complete("<tool_call>\n<function=cad_command>\n<parameter=command>\nUNDO\n</parameter>\n</function>\n</tool_call>");
        var call = Assert.Single(completion.ToolCalls);
        Assert.Equal("cad_command", call.Name);
        Assert.Equal("{\"command\":\"UNDO\"}", call.ArgumentsJson);
        Assert.Null(completion.Content);
    }

    [Fact]
    public async Task ValuesFollowTheToolSchemaSoAStringThatLooksNumericStaysAString()
    {
        var completion = await Complete("<think>use the command</think>\n<tool_call>\n<function=cad_command>\n" +
            "<parameter=command>\n42\n</parameter>\n<parameter=count>\n3\n</parameter>\n<parameter=scale>\n1.5\n</parameter>\n</function>\n</tool_call>");
        using var arguments = JsonDocument.Parse(Assert.Single(completion.ToolCalls).ArgumentsJson);
        Assert.Equal(JsonValueKind.String, arguments.RootElement.GetProperty("command").ValueKind);
        Assert.Equal("42", arguments.RootElement.GetProperty("command").GetString());
        Assert.Equal(3, arguments.RootElement.GetProperty("count").GetInt32());
        Assert.Equal(1.5, arguments.RootElement.GetProperty("scale").GetDouble());
    }

    [Fact]
    public async Task JsonBlocksAndSeveralBlocksAreRecoveredInOrderWithDistinctIds()
    {
        var completion = await Complete("<tool_call>{\"name\":\"cad_status\",\"arguments\":{}}</tool_call>\n" +
            "<tool_call>{\"name\":\"cad_command\",\"arguments\":\"{\\\"command\\\":\\\"REDO\\\"}\"}</tool_call>");
        Assert.Equal(new[] { "cad_status", "cad_command" }, completion.ToolCalls.Select(call => call.Name));
        Assert.Equal(2, completion.ToolCalls.Select(call => call.Id).Distinct().Count());
        Assert.Equal("{\"command\":\"REDO\"}", completion.ToolCalls[1].ArgumentsJson);
    }

    [Theory]
    [InlineData("<tool_call>\n<function=cad_delete>\n</function>\n</tool_call>")]
    [InlineData("<tool_call>\n<function=cad_command>\n<parameter=command>\nUNDO\n</parameter>\n</function>")]
    [InlineData("I will undo now.\n<tool_call>\n<function=cad_command>\n<parameter=command>\nUNDO\n</parameter>\n</function>\n</tool_call>")]
    [InlineData("<tool_call>\n<function=cad_command>\n<parameter=command>\nUNDO\n</parameter>\n</function>\n</tool_call>\nDone.")]
    [InlineData("<tool_call>\n<function=cad_command>\n<parameter=count>\nthree\n</parameter>\n</function>\n</tool_call>")]
    [InlineData("<tool_call>\n<function=cad_command>\n<parameter=command>\nA\n</parameter>\n<parameter=command>\nB\n</parameter>\n</function>\n</tool_call>")]
    [InlineData("<tool_call>{\"name\":\"cad_command\",\"arguments\":[]}</tool_call>")]
    [InlineData("<tool_call>{\"name\":\"cad_command\",\"arguments\":{},\"extra\":1}</tool_call>")]
    [InlineData("<tool_call>\n<function=cad_status>\n</function>\n</tool_call>\n<tool_call>\n<function=cad_unknown>\n</function>\n</tool_call>")]
    public async Task AnythingIncompleteUnknownOrMixedWithProseStaysAnOrdinaryAnswer(string content)
    {
        var completion = await Complete(content);
        Assert.Empty(completion.ToolCalls);
        Assert.Equal(content, completion.Content);
    }

    [Fact]
    public async Task AWrittenCallInAFinalResponseOnlyRoundIsRefusedLikeAStructuredOne()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Complete("<tool_call>\n<function=cad_status>\n</function>\n</tool_call>", finalOnly: true));
        Assert.Contains("final response-only round", error.Message);
    }

    [Fact]
    public async Task AnAnswerWithoutTagsIsUntouched()
    {
        var completion = await Complete("The extrusion is 3 mm.");
        Assert.Empty(completion.ToolCalls);
        Assert.Equal("The extrusion is 3 mm.", completion.Content);
    }

    private sealed class Reply(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json")
            });
    }
}
