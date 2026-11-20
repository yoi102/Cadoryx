using System.Text.Json;
using Cadoryx.Agent;
using Cadoryx.AI.Contracts;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed class AgentLatestToolFeedbackRetentionTests
{
    private static string Fixture(string name)=>Path.Combine(AppContext.BaseDirectory,"Fixtures/AgentContext/LatestToolFeedback",name);
    [Theory,InlineData(false),InlineData(true)]
    public void LatestFeedbackInAMultiCallBatchKeepsEveryOriginalPairAndNoPartialExecution(bool aggressive)
    {
        var (system,conversation,tools,call,receipt)=Read();
        var sibling=new AiToolCall("paired-parameter-feedback","cad_parameter","{\"action\":\"contract\"}");
        const string unchanged="{\"success\":true,\"action\":\"contract\",\"note\":\"actual test sibling receipt\"}";
        conversation.Add(AiChatMessage.Assistant(null,[sibling,call]));
        conversation.Add(AiChatMessage.Tool(sibling.Id,unchanged));conversation.Add(AiChatMessage.Tool(call.Id,receipt));
        AssertContext(system,conversation,tools,call,receipt,aggressive);
        var context=AgentRequestContextBuilder.Build(system,conversation,tools,8192,aggressive);
        Assert.Equal(unchanged,Assert.Single(context.Messages,m=>m.ToolCallId==sibling.Id).Content);
        Assert.Equal(sibling,Assert.Single(context.Messages.SelectMany(m=>m.ToolCalls??[]),c=>c.Id==sibling.Id));
        Assert.Equal(new[]{sibling,call},Assert.Single(context.Messages,m=>m.ToolCalls?.Any(c=>c.Id==call.Id)==true).ToolCalls);
    }
    [Theory,InlineData(false),InlineData(true)]
    public void ActualRejectedContractFeedbackAndNativeCylinderRemainTogetherWithinOriginalBudgets(bool aggressive)
    {
        var (system,conversation,tools,call,receipt)=Read();
        conversation.Add(AiChatMessage.Assistant(null,[call]));conversation.Add(AiChatMessage.Tool(call.Id,receipt));
        AssertContext(system,conversation,tools,call,receipt,aggressive);
    }
    [Theory,InlineData(false),InlineData(true)]
    public void EveryNewRejectedExchangeRemainsVisibleInsteadOfReplayingAnIdenticalBlindRequest(bool aggressive)
    {
        var (system,conversation,tools,call,receipt)=Read();
        for(int index=0;index<8;index++)
        {
            var current=call with{Id=call.Id+"-feedback-"+index};
            conversation.Add(AiChatMessage.Assistant(null,[current]));conversation.Add(AiChatMessage.Tool(current.Id,receipt));
            AssertContext(system,conversation,tools,current,receipt,aggressive);
        }
    }
    private static (string System,List<AiChatMessage> Conversation,AiToolDefinition[] Tools,AiToolCall Call,string Receipt) Read()
    {
        using var request=JsonDocument.Parse(File.ReadAllText(Fixture("request-before-rejection.json")));
        using var response=JsonDocument.Parse(File.ReadAllText(Fixture("response-rejected-call.json")));
        var messages=request.RootElement.GetProperty("Messages").Deserialize<List<AiChatMessage>>()!;
        // Captured requests already contain a compacted page. The runner's actual
        // conversation owns the original receipt; replay that exact full receipt.
        int native=messages.FindIndex(m=>m.Role==AiChatRole.Tool&&m.Content!.Contains("CylinderFace",StringComparison.Ordinal));
        Assert.True(native>=0);
        messages[native]=messages[native] with{Content=File.ReadAllText(Fixture("original-native-receipt.json"))};
        return(messages[0].Content!,messages.Skip(1).ToList(),request.RootElement.GetProperty("Tools").Deserialize<AiToolDefinition[]>()!,
            Assert.Single(response.RootElement.GetProperty("ToolCalls").Deserialize<AiToolCall[]>()!),File.ReadAllText(Fixture("rejected-receipt.json")));
    }
    private static void AssertContext(string system,List<AiChatMessage> conversation,AiToolDefinition[] tools,AiToolCall latest,string receipt,bool aggressive)
    {
        var context=AgentRequestContextBuilder.Build(system,conversation,tools,8192,aggressive);
        Assert.Equal(1024,context.MaxOutputTokens);Assert.Contains(context.Tools,t=>t.Name==latest.Name);
        Assert.True(context.EstimatedPromptTokens<=8192-1024-(aggressive?1280:640));
        var retained=Assert.Single(context.Messages,m=>m.Role==AiChatRole.Tool&&m.ToolCallId==latest.Id);
        Assert.Equal(receipt,retained.Content);
        var caller=Assert.Single(context.Messages.SelectMany(m=>m.ToolCalls??[]),c=>c.Id==latest.Id);
        Assert.Equal(latest,caller);Assert.DoesNotContain("\"type\":\"dimension\"",caller.ArgumentsJson);
        Assert.Contains(context.Messages,m=>m.Role==AiChatRole.Tool&&m.Content!.Contains("CylinderFace",StringComparison.Ordinal));
        foreach(var message in context.Messages.Where(m=>m.Role==AiChatRole.Tool))
            Assert.Single(context.Messages.SelectMany(m=>m.ToolCalls??[]),c=>c.Id==message.ToolCallId);
        foreach(var call in context.Messages.SelectMany(m=>m.ToolCalls??[]))
            Assert.Single(context.Messages,m=>m.Role==AiChatRole.Tool&&m.ToolCallId==call.Id);
    }
}
