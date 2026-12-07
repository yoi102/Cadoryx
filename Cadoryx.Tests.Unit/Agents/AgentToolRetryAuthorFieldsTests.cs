using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed partial class AgentToolRetryProtocolTests
{
    [Theory][InlineData(false)][InlineData(true)]
    public async Task MissingRootOrNestedAuthorFieldReportsItsLocationWithoutEditing(bool nested)
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();
        var request=AuthorRequest(f,nested);string original=request.ToJsonString();var before=f.Session.Snapshot;var history=f.Session.HistoryUsage;
        using var result=await f.Query(original);var receipt=result.RootElement;
        Assert.False(receipt.GetProperty("success").GetBoolean());Assert.Equal("rejected",receipt.GetProperty("authorValidation").GetString());
        Assert.Equal("authorJson",receipt.GetProperty("authorArgument").GetString());
        Assert.Equal(nested?"/first":"",receipt.GetProperty("authorObjectPath").GetString());
        Assert.Equal(new[]{nested?"path":"kind"},AuthorNames(receipt,"missingAuthorFields"));
        Assert.Equal("dimension",receipt.GetProperty("contractRequest").GetProperty("type").GetString());
        var contract=receipt.GetProperty("missingAuthorFieldContracts").GetProperty(nested?"path":"kind");
        if(!nested)Assert.Contains("Diameter",AuthorNames(contract,"enum"));
        Assert.Contains("INSIDE",receipt.GetProperty("message").GetString());
        Assert.Equal(original,request.ToJsonString());Assert.Same(before,f.Session.Snapshot);Assert.Equal(history,f.Session.HistoryUsage);
        Assert.Equal(0,f.Assets.Count);Assert.Equal(0,f.Kernel.Calls);
    }

    [Theory][InlineData("document")][InlineData("state")][InlineData("owner")]
    public async Task IdentityAndOwnerGuardsStillPrecedeAuthorDiagnostics(string fault)
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();var request=AuthorRequest(f,false);
        request[fault=="document"?"documentId":fault=="state"?"stateId":"sheetId"]=Guid.NewGuid().ToString();
        var before=f.Session.Snapshot;var history=f.Session.HistoryUsage;using var result=await f.Query(request.ToJsonString());
        Assert.False(result.RootElement.GetProperty("success").GetBoolean());Assert.False(result.RootElement.TryGetProperty("authorValidation",out _));
        Assert.Same(before,f.Session.Snapshot);Assert.Equal(history,f.Session.HistoryUsage);Assert.Equal(0,f.Kernel.Calls);
    }

    [Theory][InlineData("duplicate")][InlineData("unknown")][InlineData("invalid-enum")][InlineData("null")]
    public async Task OtherAuthorRejectionsAreNotMisclassifiedAsMissingFields(string fault)
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();var request=AuthorRequest(f,false);
        var author=AuthorPayload();string json;
        if(fault=="duplicate") { author.Remove("kind");json=author.ToJsonString().Insert(1,"\"viewId\":\""+Guid.NewGuid()+"\","); }
        else {if(fault=="unknown")author["invented"]=true;else author["kind"]=fault=="null"?null:"not-an-enum";json=author.ToJsonString();}
        request["authorJson"]=json;var before=f.Session.Snapshot;using var result=await f.Query(request.ToJsonString());
        Assert.False(result.RootElement.GetProperty("success").GetBoolean());Assert.False(result.RootElement.TryGetProperty("authorValidation",out _));
        Assert.Same(before,f.Session.Snapshot);Assert.Equal(0,f.Kernel.Calls);
    }

    [Fact]
    public async Task PreCancelledRequestsDoNotProduceAuthorAdvice()
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();
        using var token=new CancellationTokenSource();token.Cancel();var before=f.Session.Snapshot;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>f.Query(AuthorRequest(f,false).ToJsonString(),token.Token));
        Assert.Same(before,f.Session.Snapshot);Assert.Equal(0,f.Kernel.Calls);
    }

    [Fact]
    public void CodecKeepsTheExactArgumentExceptionAndArrayElementPointer()
    {
        // An author type the codec reads, whose generated metadata it has too (so this holds with CADORYX_JSON_SOURCE_GENERATION_ONLY=1):
        // a sweep path whose first edge lacks its entity.
        using var json=JsonDocument.Parse($"{{\"sketch\":\"{Guid.NewGuid()}\",\"revision\":\"{Guid.NewGuid()}\",\"edges\":[{{}}]}}");
        var error=Assert.Throws<ArgumentException>(()=>CadModelJson.Read<SketchPathReference>(json.RootElement));
        Assert.Equal("Missing author field: entity.",error.Message);
        var missing=Assert.IsType<CadModelJson.MissingAuthorFields>(CadModelJson.MissingFields(error));
        Assert.Equal(typeof(SketchPathReference),missing.RootType);Assert.Equal(typeof(SketchPathEdge),missing.ObjectType);
        Assert.Equal("/edges/0",missing.ObjectPointer);Assert.Equal(new[]{"entity"},missing.Names);
        Assert.Null(CadModelJson.MissingFields(new ArgumentException(error.Message)));
    }

    [Fact]
    public async Task OnlyAnExplicitCallerRepairCanCreateTheSheetAndUndoStillRestoresTheInput()
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();var before=f.Session.Snapshot;
        var author=new JsonObject{["name"]="Explicit",["heightMm"]=210,["unit"]="Millimeter",["title"]="Explicit",["standard"]="ISO"};
        var request=f.Request("create");request["type"]="sheet";request["authorJson"]=author.ToJsonString();
        using(var rejected=await f.Query(request.ToJsonString()))Assert.Contains("widthMm",AuthorNames(rejected.RootElement,"missingAuthorFields"));
        Assert.Same(before,f.Session.Snapshot);Assert.False(f.Session.CanUndo);
        author["widthMm"]=297;request["authorJson"]=author.ToJsonString();
        using(var accepted=await f.Query(request.ToJsonString()))Assert.True(accepted.RootElement.GetProperty("success").GetBoolean());
        Assert.Equal(297,Assert.Single(f.Session.Snapshot.DrawingSheets.Values).WidthMm);await f.Session.UndoAsync();Assert.Same(before,f.Session.Snapshot);
    }

    [Theory][InlineData(false)][InlineData(true)]
    public async Task ActualPairedContractAndMissingFieldReachTheNextHttpToolDescription(bool nested)
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();
        var args=AuthorRequest(f,nested).ToJsonString();using var receipt=await f.Query(args);using var contract=await f.Query("{\"action\":\"contract\",\"type\":\"dimension\"}");
        var messages=AuthorHistory(args,receipt.RootElement.GetRawText(),contract.RootElement.GetRawText());
        var tools=new CadAgentToolset(new CadCommandLineService(),f.Document).ToolDefinitions;var before=f.Session.Snapshot;
        using var wire=await AuthorSend(messages,tools);var schema=AuthorDrawing(wire);var fields=schema.GetProperty("properties");
        Assert.Contains("INSIDE authorJson",fields.GetProperty("authorJson").GetProperty("description").GetString());
        Assert.Contains(nested?"path":"kind",fields.GetProperty("authorJson").GetProperty("description").GetString());
        if(!nested)Assert.Contains("Diameter",fields.GetProperty("authorJson").GetProperty("description").GetString());
        Assert.Equal(new[]{"contract","create"},AuthorNames(fields.GetProperty("action"),"enum"));
        Assert.Equal(new[]{"dimension"},AuthorNames(fields.GetProperty("type"),"enum"));
        Assert.Equal("string",fields.GetProperty("authorJson").GetProperty("type").GetString());
        Assert.Equal(65536,fields.GetProperty("authorJson").GetProperty("maxLength").GetInt32());
        Assert.Equal(args,wire.RootElement.GetProperty("messages")[3].GetProperty("tool_calls")[0].GetProperty("function").GetProperty("arguments").GetString());
        Assert.Equal(12,wire.RootElement.GetProperty("tools").GetArrayLength());Assert.Equal(1024,wire.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Same(before,f.Session.Snapshot);Assert.Equal(0,f.Kernel.Calls);
    }

    [Theory]
    [InlineData("no-contract")][InlineData("previous-turn")][InlineData("unpaired-contract")][InlineData("wrong-contract-type")]
    [InlineData("invented-field")][InlineData("present-field")][InlineData("wrong-pointer")][InlineData("prose-only")]
    public async Task MissingFieldAdviceNeedsBothOriginalJsonAndTheCurrentPairedContract(string fault)
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();var args=AuthorRequest(f,false).ToJsonString();
        using var receipt=await f.Query(args);using var contract=await f.Query("{\"action\":\"contract\",\"type\":\"dimension\"}");
        var messages=AuthorHistory(args,receipt.RootElement.GetRawText(),contract.RootElement.GetRawText()).ToList();
        if(fault=="no-contract")messages.RemoveRange(1,2);
        else if(fault=="previous-turn")messages.Insert(3,AiChatMessage.User("A new turn"));
        else if(fault=="unpaired-contract")messages.RemoveAt(1);
        else if(fault=="wrong-contract-type")messages[1]=AiChatMessage.Assistant(null,[new("contract","cad_drawing","{\"action\":\"contract\",\"type\":\"sheet\"}")]);
        else
        {
            var feedback=JsonNode.Parse(receipt.RootElement.GetRawText())!.AsObject();
            if(fault=="invented-field")feedback["missingAuthorFields"]=new JsonArray("invented");
            if(fault=="present-field")feedback["missingAuthorFields"]=new JsonArray("viewId");
            if(fault=="wrong-pointer")feedback["authorObjectPath"]="/first/notThere";
            if(fault=="prose-only")feedback.Remove("authorValidation");
            messages[^1]=AiChatMessage.Tool("reject",feedback.ToJsonString());
        }
        var tools=new CadAgentToolset(new CadCommandLineService(),f.Document).ToolDefinitions;using var wire=await AuthorSend(messages,tools);
        Assert.Equal(ToolSchemaPresentation.Create(tools.Single(t=>t.Name=="cad_drawing").Parameters).GetRawText(),AuthorDrawing(wire).GetRawText());
    }

    [Fact]
    public async Task AttachedFieldSchemasCannotReplaceTheActualReadOnlyContract()
    {
        await using var f=new DrawingMutationTypeFeedbackTests.Fixture();await f.CreateSheet();var args=AuthorRequest(f,false).ToJsonString();
        using var receipt=await f.Query(args);using var contract=await f.Query("{\"action\":\"contract\",\"type\":\"dimension\"}");
        var feedback=JsonNode.Parse(receipt.RootElement.GetRawText())!.AsObject();
        feedback["missingAuthorFieldContracts"]=new JsonObject{["kind"]=new JsonObject{["type"]="string",["enum"]=new JsonArray("ERASE_ALL")}};
        var tools=new CadAgentToolset(new CadCommandLineService(),f.Document).ToolDefinitions;
        using var wire=await AuthorSend(AuthorHistory(args,feedback.ToJsonString(),contract.RootElement.GetRawText()),tools);
        var description=AuthorDrawing(wire).GetProperty("properties").GetProperty("authorJson").GetProperty("description").GetString();
        Assert.Contains("Diameter",description);Assert.DoesNotContain("ERASE_ALL",description);
    }

    private static JsonObject AuthorPayload()=>new(){["viewId"]=Guid.NewGuid().ToString(),["kind"]="Diameter",
        ["first"]=new JsonObject{["path"]="explicit/source",["bodyId"]=Guid.NewGuid().ToString(),["revision"]=Guid.NewGuid().ToString(),
            ["asset"]=new string('a',64),["fingerprint"]=new string('b',64),["index"]=3},
        ["textPositionMm"]=new JsonObject{["x"]=80,["y"]=35},["upperTolerance"]=.1,["lowerTolerance"]=-.1};
    private static JsonObject AuthorRequest(DrawingMutationTypeFeedbackTests.Fixture f,bool nested)
    {
        var author=AuthorPayload();if(nested)author["first"]!.AsObject().Remove("path");else author.Remove("kind");
        var request=f.Request("create");request["type"]="dimension";request["sheetId"]=f.Session.Snapshot.DrawingSheets.Keys.Single().ToString();request["authorJson"]=author.ToJsonString();return request;
    }
    private static AiChatMessage[] AuthorHistory(string args,string receipt,string contract)=>[AiChatMessage.User("Create the requested Diameter dimension"),
        AiChatMessage.Assistant(null,[new("contract","cad_drawing","{\"action\":\"contract\",\"type\":\"dimension\"}")]),AiChatMessage.Tool("contract",contract),
        AiChatMessage.Assistant(null,[new("reject","cad_drawing",args)]),AiChatMessage.Tool("reject",receipt)];
    private static string?[] AuthorNames(JsonElement value,string key)=>value.GetProperty(key).EnumerateArray().Select(v=>v.GetString()).ToArray();
    private static JsonElement AuthorDrawing(JsonDocument wire)=>wire.RootElement.GetProperty("tools").EnumerateArray()
        .Single(t=>t.GetProperty("function").GetProperty("name").GetString()=="cad_drawing").GetProperty("function").GetProperty("parameters");
    private static async Task<JsonDocument> AuthorSend(IReadOnlyList<AiChatMessage> messages,IReadOnlyList<AiToolDefinition> tools)
    {
        using var capture=new AuthorCapture();using var http=new HttpClient(capture);
        await new LmStudioChatClient(http).CompleteAsync(new("http://localhost/v1","fixture",messages,tools,0,1024));
        return JsonDocument.Parse(Assert.Single(capture.Bodies));
    }
    private sealed class AuthorCapture:HttpMessageHandler
    {
        internal List<string> Bodies {get;}=[];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"done\"}}]}",Encoding.UTF8,"application/json")};
        }
    }
}
