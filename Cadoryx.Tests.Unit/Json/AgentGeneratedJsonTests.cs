using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.Agent.Mcp;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Xunit;

namespace Cadoryx.Tests.Json;

/// <summary>
/// The agents' generated JSON (NativeAOT, or CADORYX_JSON_SOURCE_GENERATION_ONLY=1) writes what the reflection-based options wrote, including
/// the anonymous objects the records replaced: the compacted selection page and an MCP tool failure, the JSON-RPC messages to the Codex app
/// server, and LM Studio's settings file, chat request and tool schemas. Models and servers read this text.
/// </summary>
public sealed class AgentGeneratedJsonTests
{
    private static readonly JsonSerializerOptions DefaultReflection=new();
    private static readonly JsonSerializerOptions WebReflection=new(JsonSerializerDefaults.Web);
    private static JsonElement Element(string json)=>JsonDocument.Parse(json).RootElement.Clone();

    [Fact]
    public void TheCompactedSelectionPageIsWrittenAsBefore()
    {
        var generated=AgentJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(DefaultReflection,generated);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(),generated,typeof(Dictionary<string,object>),typeof(JsonElement[]),
            typeof(AgentToolResultCompactor.OmittedGeometryRead[]),typeof(AgentToolResultCompactor.CompleteSourceItem[]),
            typeof(AgentNativeReadContinuation.NextReadRequest),typeof(McpToolServer.ToolFailure));
        JsonElement[] items=[Element("""{"kind":"Face","geometry":"PlaneFace","selection":{"path":"/0","n":1.50}}"""),Element("""{"text":"\u00e9 <\"x\">"}""")];
        var continuation=new AgentNativeReadContinuation("d","s","/0","b","r");
        Dictionary<string,object> Page(bool records)=>new(StringComparer.Ordinal)
        {
            ["success"]=Element("true"),["total"]=Element("12"),
            ["contextPage"]=new Dictionary<string,object>
            {
                ["hasMore"]=true,["queryHasMore"]=Element("false"),["nextOffset"]=7,["message"]="Context omitted \u00e9 \"rows\".",["toolName"]="cad_drawing",
                ["nextRequest"]=records?continuation.NextRequest(7,8,2):new{action="inspect_sources",documentId="d",stateId="s",path="/0",bodyId="b",revision="r",offset=7,limit=2},
                ["omittedGeometryReads"]=records?new[]{new AgentToolResultCompactor.OmittedGeometryRead("CylinderFace",9,1),new AgentToolResultCompactor.OmittedGeometryRead(null,10,1)}:
                    new[]{new{geometry=(string?)"CylinderFace",offset=9,limit=1},new{geometry=(string?)null,offset=10,limit=1}},
                ["completeSourceItems"]=records?new[]{new AgentToolResultCompactor.CompleteSourceItem(9,items[0])}:new[]{new{offset=9,item=items[0]}},
                ["includedItemCount"]=3
            },
            ["items"]=items[..1]
        };
        Assert.Equal(JsonSerializer.Serialize(Page(false)),JsonSerializer.Serialize(Page(true),generated));
        Assert.Equal(JsonSerializer.Serialize(Page(true)),JsonSerializer.Serialize(Page(true),AgentJson.Default));
        foreach(var item in items)Assert.Equal(JsonSerializer.Serialize(item),JsonSerializer.Serialize(item,generated));
        Assert.Equal(JsonSerializer.Serialize(new{success=false,message="Tool \u00e9 \"failed\" <x>"}),
            SourceGeneratedJson.AssertSameText(new McpToolServer.ToolFailure(false,"Tool \u00e9 \"failed\" <x>"),DefaultReflection,generated));
    }

    [Fact]
    public void CodexMessagesAreWrittenAsBefore()
    {
        var generated=CodexJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(WebReflection,generated);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(JsonSerializerDefaults.Web),generated,typeof(CodexRequest),typeof(CodexNotification),
            typeof(CodexErrorReply),typeof(CodexToolReply),typeof(CodexModelListParams),typeof(CodexTurnStartParams),typeof(CodexTextInput),typeof(CodexImageInput),
            typeof(CodexThreadParams),typeof(CodexInitializeParams),typeof(CodexEmptyObject),typeof(CodexThreadStartParams));
        void Same(object before,object after)=>Assert.Equal(JsonSerializer.Serialize(before,WebReflection),JsonSerializer.Serialize(after,generated));
        var schema=Element("""{"type":"object","properties":{"action":{"type":"string","enum":["a","b"]}},"required":["action"]}""");
        IReadOnlyList<object> before=[new{type="text",text="Prompt \u00e9 \"x\""},new{type="image",url="data:image/png;base64,AA=="},new{type="text",text=""}];
        IReadOnlyList<object> after=[new CodexTextInput("text","Prompt \u00e9 \"x\""),new CodexImageInput("image","data:image/png;base64,AA=="),new CodexTextInput("text","")];
        Same(new{method="model/list",id=1L,@params=(object)new{limit=100,includeHidden=false}},new CodexRequest("model/list",1,new CodexModelListParams(100,false)));
        Same(new{method="turn/start",id=2L,@params=(object)new{threadId="t",input=before,model=(string?)null,effort="medium"}},
            new CodexRequest("turn/start",2,new CodexTurnStartParams("t",after,null,"medium")));
        Same(new{method="thread/unsubscribe",id=3L,@params=(object)new{threadId=(string?)"t"}},new CodexRequest("thread/unsubscribe",3,new CodexThreadParams("t")));
        Same(new{method="initialize",id=4L,@params=(object)new{clientInfo=new{name="cadoryx",title="Cadoryx",version="1.0"},capabilities=new{experimentalApi=true}}},
            new CodexRequest("initialize",4,new CodexInitializeParams(new("cadoryx","Cadoryx","1.0"),new(true))));
        Same(new{method="initialized",@params=(object)new{}},new CodexNotification("initialized",new CodexEmptyObject()));
        Same(new{method="thread/start",id=5L,@params=(object)new{model=(string?)"gpt",cwd="C:\\work",approvalPolicy="never",sandbox="read-only",ephemeral=true,
                developerInstructions="Use the tools.",dynamicTools=new[]{new{name="cad_model",@namespace="cadoryx",description="Model \u00e9",inputSchema=schema,deferLoading=true}}}},
            new CodexRequest("thread/start",5,new CodexThreadStartParams("gpt","C:\\work","never","read-only",true,"Use the tools.",
                [new CodexDynamicTool("cad_model","cadoryx","Model \u00e9",schema,true)])));
        Same(new{id=6L,error=new{code=-32601,message="Unsupported server request: x/y"}},new CodexErrorReply(6,new CodexError(-32601,"Unsupported server request: x/y")));
        Same(new{id=7L,result=new{contentItems=new[]{new{type="inputText",text="{\"success\":true}"}},success=true}},
            new CodexToolReply(7,new CodexToolResult([new CodexContentItem("inputText","{\"success\":true}")],true)));
        Assert.Equal(JsonSerializer.SerializeToElement(new{}).GetRawText(),JsonSerializer.SerializeToElement(new CodexEmptyObject(),generated).GetRawText());
    }

    [Fact]
    public async Task LmStudioSettingsRequestsAndSchemasAreWrittenAsBefore()
    {
        var settingsReflection=new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true};
        var settingsGenerated=LmStudioSettingsJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(settingsReflection,settingsGenerated);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(JsonSerializerDefaults.Web){WriteIndented=true},settingsGenerated,typeof(AiAssistantSettings));
        SourceGeneratedJson.AssertSameText(new AiAssistantSettings{Provider=AiAssistantProvider.Codex,Model="qwen \u00e9",Temperature=.35,EnableCadTools=false,
            ContextWindowTokens=32768,CodexReasoningEffort="high"},settingsReflection,settingsGenerated);
        // A file of another shape still reads the same: names in any case, numbers as text.
        const string loose="""{"PROVIDER":1,"endpoint":"http://x/v1","contextWindowTokens":"16384"}""";
        Assert.Equal(JsonSerializer.Serialize(JsonSerializer.Deserialize<AiAssistantSettings>(loose,settingsReflection),settingsReflection),
            JsonSerializer.Serialize(JsonSerializer.Deserialize<AiAssistantSettings>(loose,settingsGenerated),settingsGenerated));

        var chatReflection=new JsonSerializerOptions(JsonSerializerDefaults.Web){DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull};
        var chatGenerated=LmStudioChatJsonContext.Default.Options;
        SourceGeneratedJson.AssertSameSettings(chatReflection,chatGenerated);
        SourceGeneratedJson.AssertSameContracts(new JsonSerializerOptions(JsonSerializerDefaults.Web){DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull},
            chatGenerated,typeof(LmStudioChatClient.ChatCompletionRequestPayload),typeof(LmStudioChatClient.MessageContentPartPayload[]));
        var payload=new LmStudioChatClient.ChatCompletionRequestPayload("qwen",
        [
            new("system","Be exact \u00e9 \"x\".",null,null),
            new("user",new[]{new LmStudioChatClient.MessageContentPartPayload("text","Look",null),
                new LmStudioChatClient.MessageContentPartPayload("image_url",null,new("data:image/png;base64,AA=="))},null,null),
            new("assistant",null,[new("call-1","function",new("cad_model","{\"action\":\"inspect\"}"))],null),
            new("tool","{\"success\":true}",null,"call-1")
        ],[new("function",new("cad_model","Model",Element("""{"type":"object","properties":{}}""")))],"auto",.2,4096,false,null);
        string body=JsonSerializer.Serialize(payload,chatReflection);
        Assert.Equal(body,JsonSerializer.Serialize(payload,chatGenerated));
        Assert.Equal(body,JsonSerializer.Serialize(payload,LmStudioChatClient.SerializerOptions));
        // PostAsJsonAsync sends what the chosen options write.
        using(var content=System.Net.Http.Json.JsonContent.Create(payload,options:LmStudioChatClient.SerializerOptions))
            Assert.Equal(body,await content.ReadAsStringAsync());
        Assert.Equal(JsonSerializer.Serialize(payload with{Tools=null,ToolChoice=null,ReasoningEffort="none"},chatReflection),
            JsonSerializer.Serialize(payload with{Tools=null,ToolChoice=null,ReasoningEffort="none"},chatGenerated));

        SourceGeneratedJson.AssertSameSettings(DefaultReflection,LmStudioJsonContext.Default.Options);
        var schema=JsonNode.Parse("""{"type":"object","properties":{"action":{"enum":["a","b"]},"n":{"type":"number","minimum":1.50}},"description":"\u00e9 <x>"}""")!.AsObject();
        schema["required"]=new JsonArray("action",JsonValue.Create("n"));
        Assert.Equal(JsonSerializer.SerializeToElement(schema).GetRawText(),JsonSerializer.SerializeToElement(schema,LmStudioJsonContext.Default.Options).GetRawText());
        Assert.Equal(JsonSerializer.SerializeToElement(schema).GetRawText(),JsonSerializer.SerializeToElement(schema,LmStudioJson.Nodes).GetRawText());
    }
}
