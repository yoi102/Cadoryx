using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Agent.Mcp;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Agents;

/// <summary>An MCP client reaching a real document through the assistant's CAD tools, as Cadoryx.Mcp does.</summary>
public sealed class CadMcpServerTests
{
    private static async Task<JsonNode> Call(McpToolServer server,int id,string tool,object arguments)
    {
        var reply=JsonNode.Parse((await server.HandleAsync(JsonSerializer.Serialize(new{jsonrpc="2.0",id,method="tools/call",
            @params=new{name=tool,arguments}}),default))!)!;
        Assert.Null(reply["error"]);
        return reply["result"]!;
    }
    private static JsonNode Receipt(JsonNode result)=>JsonNode.Parse((string)result["content"]![0]!["text"]!)!;

    [Fact]
    public async Task AnMcpClientListsTheCadToolsAndBuildsABoxInTheOpenDocument()
    {
        var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Mcp"),new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            var server=new McpToolServer(new CadAgentToolset(new CadCommandLineService(),document),()=>CadAgentToolset.AllDefinitions,
                "cadoryx","test",MainWindowViewModel.McpInstructions);
            var init=JsonNode.Parse((await server.HandleAsync("{\"jsonrpc\":\"2.0\",\"id\":0,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}",default))!)!;
            Assert.Contains("documentId",(string)init["result"]!["instructions"]!);

            var listed=JsonNode.Parse((await server.HandleAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}",default))!)!;
            var names=((JsonArray)listed["result"]!["tools"]!).Select(t=>(string)t!["name"]!).ToArray();
            Assert.Contains("cad_status",names);Assert.Contains("cad_edit",names);Assert.Contains("cad_model",names);
            Assert.Contains("cad_material",names);
            Assert.Equal(names.Length,names.Distinct().Count());

            var status=Receipt(await Call(server,2,"cad_status",new{}));
            Assert.True((bool)status["active"]!);
            string documentId=(string)status["documentId"]!,stateId=(string)status["stateId"]!;

            var created=await Call(server,3,"cad_edit",new{action="create_box",documentId,stateId,name="Mcp box",width=2,depth=3,height=4});
            Assert.False((bool)created["isError"]!,created.ToJsonString());
            var body=Assert.Single(session.Snapshot.Bodies.Values);
            Assert.Equal("Mcp box",body.Name);Assert.Equal(24,body.Geometry.VolumeMm3,6);

            // The same, now stale, stateId is refused and reported to the client as a tool error.
            var stale=await Call(server,4,"cad_edit",new{action="create_box",documentId,stateId,name="Again",width=1,depth=1,height=1});
            Assert.True((bool)stale["isError"]!);
            Assert.Single(session.Snapshot.Bodies);

            await session.UndoAsync();
            Assert.Empty(session.Snapshot.Bodies);

            // The same tools over the Streamable HTTP transport.
            const string token="integration-token-0123456789";
            await using var http=new McpHttpHost(server,0,token);http.Start();
            using var client=new HttpClient();
            var current=session.Snapshot;
            var request=new HttpRequestMessage(HttpMethod.Post,http.Url){Content=new StringContent(JsonSerializer.Serialize(new{jsonrpc="2.0",id=5,method="tools/call",
                @params=new{name="cad_edit",arguments=new{action="create_box",documentId=current.Id.ToString(),stateId=current.StateId.ToString(),name="Http box",width=1,depth=2,height=3}}}),
                System.Text.Encoding.UTF8,"application/json")};
            request.Headers.Authorization=new("Bearer",token);
            var response=await client.SendAsync(request);
            Assert.Equal(200,(int)response.StatusCode);
            Assert.False((bool)JsonNode.Parse(await response.Content.ReadAsStringAsync())!["result"]!["isError"]!);
            Assert.Equal("Http box",Assert.Single(session.Snapshot.Bodies.Values).Name);

            // Deleting through cad_edit: a missing ID is a tool error, the real body goes with its feature.
            current=session.Snapshot;
            var missing=await Call(server,6,"cad_edit",new{action="delete",documentId=current.Id.ToString(),stateId=current.StateId.ToString(),id=Guid.NewGuid().ToString()});
            Assert.True((bool)missing["isError"]!);
            var deleted=await Call(server,7,"cad_edit",new{action="delete",documentId=current.Id.ToString(),stateId=current.StateId.ToString(),
                id=session.Snapshot.Bodies.Keys.Single().ToString()});
            Assert.False((bool)deleted["isError"]!,deleted.ToJsonString());
            Assert.Empty(session.Snapshot.Bodies);Assert.Empty(session.Snapshot.Features);
        }
        finally{document.Detach();}
    }
}
