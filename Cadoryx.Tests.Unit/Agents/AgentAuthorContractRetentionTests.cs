using System.Text.Json;
using System.Net;
using System.Text;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed class AgentAuthorContractRetentionTests
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task ActualMissingKindRetryRetainsItsPairedAuthorContractWithinTheOriginalBudget(bool aggressive)
    {
        using var before = Read("before-rejection.json");
        using var after = Read("after-rejection.json");
        var original = before.RootElement.GetProperty("Messages").Deserialize<AiChatMessage[]>()!;
        var rejected = after.RootElement.GetProperty("Messages").Deserialize<AiChatMessage[]>()!;
        var tools = before.RootElement.GetProperty("Tools").Deserialize<AiToolDefinition[]>()!;
        var contract = original[^1];
        var contractCall = Assert.Single(original[^2].ToolCalls!);
        var latest = rejected[^1];
        var latestCall = Assert.Single(rejected[^2].ToolCalls!);
        Assert.True(AgentDrawingContractReceipt.IsCompleteAuthorContract(contract.Content!, contractCall));
        // Restore the actual contract exchange that the captured next request omitted.
        var history = original.Skip(1).Concat(rejected.TakeLast(2)).ToArray();
        // The runner owns the original source page; captured HTTP already has a
        // compacted page, which cannot prove that the native exchange is protected.
        var sourceIndex = Array.FindIndex(history, m => m.Role == AiChatRole.Tool &&
            m.Content!.Contains("CylinderFace", StringComparison.Ordinal));
        Assert.True(sourceIndex >= 0);
        history[sourceIndex] = history[sourceIndex] with { Content = File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory, "Fixtures/AgentContext/AuthorContractRetry/original-native-receipt.json")) };
        var context = AgentRequestContextBuilder.Build(original[0].Content!, history, tools, 8192, aggressive);
        Assert.Equal(1024, context.MaxOutputTokens);
        Assert.True(context.EstimatedPromptTokens <= 8192 - 1024 - (aggressive ? 1280 : 640));
        Assert.Equal(contract.Content, Assert.Single(context.Messages, m => m.ToolCallId == contract.ToolCallId).Content);
        Assert.Equal(contractCall, Assert.Single(context.Messages.SelectMany(m => m.ToolCalls ?? []), c => c.Id == contractCall.Id));
        Assert.Equal(latest.Content, Assert.Single(context.Messages, m => m.ToolCallId == latest.ToolCallId).Content);
        Assert.Equal(latestCall, Assert.Single(context.Messages.SelectMany(m => m.ToolCalls ?? []), c => c.Id == latestCall.Id));
        Assert.Contains(context.Messages, m => m.Role == AiChatRole.Tool && m.Content!.Contains("CylinderFace", StringComparison.Ordinal));
        Assert.Equal("{\"action\":\"contract\",\"type\":\"dimension\"}", contractCall.ArgumentsJson);
        foreach (var call in context.Messages.SelectMany(m => m.ToolCalls ?? []))
            Assert.Single(context.Messages, m => m.Role == AiChatRole.Tool && m.ToolCallId == call.Id);
        foreach (var result in context.Messages.Where(m => m.Role == AiChatRole.Tool))
            Assert.Single(context.Messages.SelectMany(m => m.ToolCalls ?? []), c => c.Id == result.ToolCallId);
        using var capture = new Capture();
        using var http = new HttpClient(capture);
        await new LmStudioChatClient(http).CompleteAsync(new("http://localhost/v1", "fixture", context.Messages,
            context.Tools, 0, context.MaxOutputTokens));
        using var wire = JsonDocument.Parse(Assert.Single(capture.Bodies));
        var schema = wire.RootElement.GetProperty("tools").EnumerateArray()
            .Single(t => t.GetProperty("function").GetProperty("name").GetString() == "cad_drawing")
            .GetProperty("function").GetProperty("parameters");
        var fields = schema.GetProperty("properties");
        Assert.Equal(new[] { "dimension" }, fields.GetProperty("type").GetProperty("enum").EnumerateArray().Select(v => v.GetString()));
        var advice = fields.GetProperty("authorJson").GetProperty("description").GetString();
        Assert.Contains("INSIDE authorJson", advice);
        Assert.Contains("kind", advice);
        Assert.Contains("Diameter", advice);
        Assert.Equal(1024, wire.RootElement.GetProperty("max_tokens").GetInt32());
    }

    private static JsonDocument Read(string name) => JsonDocument.Parse(File.ReadAllText(
        Path.Combine(AppContext.BaseDirectory, "Fixtures/AgentContext/AuthorContractRetry", name)));

    private sealed class Capture : HttpMessageHandler
    {
        internal List<string> Bodies { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return new(HttpStatusCode.OK) { Content = new StringContent(
                "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"done\"}}]}", Encoding.UTF8, "application/json") };
        }
    }
}
