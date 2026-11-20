using System.Text.Json;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed partial class AgentNativeSelectionRetentionTests
{
    [Theory, InlineData(2400), InlineData(6000)]
    public void CapturedCompleteSourceGuidanceDistinguishesActualSelectorsFromPositionOnlyHints(int budget)
    {
        var (messages, _, _, source) = Captured();
        string historyBefore = JsonSerializer.Serialize(messages);
        var call = messages.Where(m => m.Role == AiChatRole.Assistant)
            .SelectMany(m => m.ToolCalls ?? []).Single(c => c.Id == source);
        string raw = messages.Single(m => m.ToolCallId == source).Content!;
        Assert.True(AgentToolResultCompactor.TryCompactNativeSelectionPage(raw, budget, out var compacted, call));
        Assert.InRange(compacted.Length, 1, budget);
        using var original = JsonDocument.Parse(raw);
        using var output = JsonDocument.Parse(compacted);
        var page = output.RootElement;
        var context = page.GetProperty("contextPage");
        Assert.Contains("completeSourceItems[].item.selection", context.GetProperty("message").GetString());
        Assert.Contains("fetch more only if", context.GetProperty("message").GetString());
        Assert.Contains("item.selection verbatim", context.GetProperty("completeSourceItemsNote").GetString());
        Assert.Contains("No selection or edit was executed", context.GetProperty("completeSourceItemsNote").GetString());
        Assert.Contains("not topology indices", context.GetProperty("completeSourceItemsNote").GetString());
        Assert.Contains("Not executed", context.GetProperty("requestNote").GetString());
        Assert.Contains("positions", context.GetProperty("requestNote").GetString());

        // The explanatory change must retain the actual cylinder and its
        // complete native identity, including when only a tiny prefix fits.
        var cylinder = Assert.Single(context.GetProperty("completeSourceItems").EnumerateArray(),
            row => row.GetProperty("item").GetProperty("geometry").GetString() == "CylinderFace");
        int position = cylinder.GetProperty("offset").GetInt32();
        Assert.Equal(JsonSerializer.Serialize(original.RootElement.GetProperty("items")[position]),
            JsonSerializer.Serialize(cylinder.GetProperty("item")));
        foreach (var hint in context.GetProperty("omittedGeometryReads").EnumerateArray())
            Assert.False(hint.TryGetProperty("selection", out _));
        foreach (string field in new[] { "documentId", "stateId", "offset", "limit", "total", "hasMore" })
            Assert.Equal(original.RootElement.GetProperty(field).GetRawText(), page.GetProperty(field).GetRawText());
        Assert.Equal(historyBefore, JsonSerializer.Serialize(messages));
    }
}
