using System.Net;
using System.Text;
using System.Text.Json;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed class AgentFinalResponseBudgetTests
{
    [Fact]
    public async Task FifteenActualBatchesAndFinalAnswerFitTheOriginalSixteenCompletions()
    {
        using var handler = new Provider(); using var http = new HttpClient(handler);
        var conversation = Conversation(); var tools = new CountingTools();
        var result = await new AgentRunner(new LmStudioChatClient(http)).RunAsync(Request(conversation, tools));
        Assert.False(result.ResponseWasEmpty); Assert.Equal(16, handler.Posts.Count); Assert.Equal(15, tools.Calls);
        Assert.Equal(15, conversation.Messages.Count(message => message.Role == AiChatRole.Tool));
        Assert.Equal("Actual final answer", conversation.Messages[^1].Content);
        for (int index = 0; index < handler.Posts.Count; index++)
        {
            using var wire = JsonDocument.Parse(handler.Posts[index]); var root = wire.RootElement;
            Assert.Equal(index == 15 ? "none" : "auto", root.GetProperty("tool_choice").GetString());
            Assert.Equal(12, root.GetProperty("tools").GetArrayLength()); Assert.Equal(1024, root.GetProperty("max_tokens").GetInt32());
            Assert.Equal(0, root.GetProperty("temperature").GetDouble()); Assert.False(root.GetProperty("stream").GetBoolean());
            Assert.Equal("fixture", root.GetProperty("model").GetString());
        }
        using var final = JsonDocument.Parse(handler.Posts[^1]);
        Assert.Contains(final.RootElement.GetProperty("messages").EnumerateArray(), message => message.GetProperty("role").GetString() == "tool" && message.GetProperty("content").GetString()!.Contains("actual-receipt-15", StringComparison.Ordinal));
    }

    [Theory][InlineData(false)][InlineData(true)]
    public async Task FinalRoundBackendToolCallsAreRejectedBeforeDispatchOrHistoryAcceptance(bool rawProvider)
    {
        var conversation = Conversation(); var tools = new CountingTools();
        using var handler = new Provider { IgnoreFinalChoice = true }; using var http = new HttpClient(handler);
        IAiChatClient chat = rawProvider ? new LmStudioChatClient(http) : new IgnoringClient();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new AgentRunner(chat).RunAsync(Request(conversation, tools, 2)));
        Assert.Contains("final response-only", error.Message); Assert.Equal(1, tools.Calls);
        Assert.Equal(3, conversation.Messages.Count); Assert.Single(conversation.Messages, message => message.Role == AiChatRole.Tool);
        if (rawProvider) Assert.Equal(2, handler.Posts.Count);
    }

    [Fact]
    public async Task EmptyFinalReplyRemainsEmptyWithoutSynthesizingSuccessOrAnotherRequest()
    {
        using var handler = new Provider { EmptyFinal = true }; using var http = new HttpClient(handler);
        var conversation = Conversation(); var tools = new CountingTools();
        var result = await new AgentRunner(new LmStudioChatClient(http)).RunAsync(Request(conversation, tools, 2));
        Assert.True(result.ResponseWasEmpty); Assert.Equal(2, handler.Posts.Count); Assert.Equal(1, tools.Calls);
        Assert.Equal("", conversation.Messages[^1].Content);
    }

    [Fact]
    public async Task OneRoundWithoutEarlierToolsRetainsExistingExecutionAndFailureBudget()
    {
        using var handler = new Provider(); using var http = new HttpClient(handler); var tools = new CountingTools();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => new AgentRunner(new LmStudioChatClient(http)).RunAsync(Request(Conversation(), tools, 1)));
        Assert.Contains("maximum number", error.Message); Assert.Equal(1, tools.Calls); Assert.Single(handler.Posts);
        using var wire = JsonDocument.Parse(handler.Posts[0]); Assert.Equal("auto", wire.RootElement.GetProperty("tool_choice").GetString());
    }

    private static AgentConversation Conversation() { var value = new AgentConversation(); value.AddUser("Inspect current document"); return value; }
    private static AgentRunRequest Request(AgentConversation conversation, IAgentToolset tools, int rounds = 16) =>
        new("http://localhost/v1", "fixture", "CAD assistant", "Inspect current document", conversation, 8192, 0, tools, rounds);
    private sealed class CountingTools : IAgentToolset
    {
        public IReadOnlyList<AiToolDefinition> ToolDefinitions { get; } = new CadAgentToolset(new CadCommandLineService(), null).ToolDefinitions;
        internal int Calls { get; private set; }
        public IReadOnlyList<AiToolDefinition> SelectTools(string prompt, bool aggressive = false) => ToolDefinitions;
        public Task<string> ExecuteAsync(AiToolCall call, CancellationToken token)
        {
            Assert.Equal("cad_status", call.Name); Calls++;
            return Task.FromResult(JsonSerializer.Serialize(new { success = true, receipt = "actual-receipt-" + Calls }));
        }
    }
    private sealed class IgnoringClient : IAiChatClient
    {
        private int calls;
        public Task<IReadOnlyList<string>> GetModelsAsync(string endpoint, CancellationToken token) => throw new NotSupportedException();
        public Task<AiChatCompletion> CompleteAsync(AiChatRequest request, CancellationToken token)
        {
            calls++; Assert.Equal(calls == 2, request.FinalResponseOnly);
            return Task.FromResult(new AiChatCompletion(null, [new("call-" + calls, "cad_status", "{}")], "fixture"));
        }
    }
    private sealed class Provider : HttpMessageHandler
    {
        internal bool IgnoreFinalChoice { get; init; }
        internal bool EmptyFinal { get; init; }
        internal List<string> Posts { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string body = await request.Content!.ReadAsStringAsync(token); Posts.Add(body); using var wire = JsonDocument.Parse(body);
            bool final = wire.RootElement.GetProperty("tool_choice").GetString() == "none" && !IgnoreFinalChoice;
            var response = JsonSerializer.Serialize(new { model = "fixture", choices = new[] { new {
                finish_reason = final ? "stop" : "tool_calls", message = new {
                    content = final ? EmptyFinal ? "" : "Actual final answer" : null,
                    tool_calls = final ? Array.Empty<object>() : [new { id = "call-" + Posts.Count, type = "function", function = new { name = "cad_status", arguments = "{}" } }]
                } } } });
            return new(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
