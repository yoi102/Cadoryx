using System.Net;
using System.Text;
using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Xunit;

namespace Cadoryx.Tests.Agents;

/// <summary>
/// Qwen's chat template raises "System message must be at the beginning." The context builder
/// places its compaction marker as a system message after the user turn; on 2026-11-26 that
/// ended the drawing probe's first turn with a server error. LM Studio now receives one leading
/// system message that carries the marker text unchanged.
/// </summary>
public sealed class LmStudioSystemMessagePlacementTests
{
    private const string Marker = "Context omitted the latest complete tool feedback for this user turn; its result is unavailable in this request.";
    private const string Reply = "{\"model\":\"fixture\",\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"done\",\"tool_calls\":null}}]}";

    private static async Task<JsonDocument> Sent(params AiChatMessage[] messages)
    {
        var handler = new Recording();
        using var http = new HttpClient(handler);
        await new LmStudioChatClient(http).CompleteAsync(
            new AiChatRequest("http://localhost/v1", "fixture", messages, [], .2, 512));
        return JsonDocument.Parse(handler.Body!);
    }

    private static string[] Roles(JsonDocument wire) =>
        wire.RootElement.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()!).ToArray();

    [Fact]
    public async Task ACompactionMarkerAfterTheUserTurnTravelsInTheLeadingSystemMessage()
    {
        var call = new AiToolCall("c1", "cad_status", "{}");
        using var wire = await Sent(
            AiChatMessage.System("CAD assistant"),
            AiChatMessage.User("Add a diameter dimension"),
            AiChatMessage.System(Marker),
            AiChatMessage.Assistant(null, [call]),
            AiChatMessage.Tool("c1", "{\"success\":true}"));
        Assert.Equal(new[] { "system", "user", "assistant", "tool" }, Roles(wire));
        var system = wire.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Equal("CAD assistant\n\n" + Marker, system);
        Assert.Equal("Add a diameter dimension", wire.RootElement.GetProperty("messages")[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task OrdinaryConversationsAreSentExactlyAsBefore()
    {
        using var wire = await Sent(AiChatMessage.System("CAD assistant"), AiChatMessage.User("Status"));
        Assert.Equal(new[] { "system", "user" }, Roles(wire));
        Assert.Equal("CAD assistant", wire.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
    }

    private sealed class Recording : HttpMessageHandler
    {
        internal string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Body = await request.Content!.ReadAsStringAsync(token);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Reply, Encoding.UTF8, "application/json") };
        }
    }
}
