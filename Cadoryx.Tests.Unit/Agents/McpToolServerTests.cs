using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Cadoryx.Agent;
using Cadoryx.Agent.Mcp;
using Cadoryx.AI.Contracts;
using Xunit;

namespace Cadoryx.Tests.Agents;

public sealed class McpToolServerTests
{
    private sealed class FakeTools : IAgentToolset
    {
        public static readonly IReadOnlyList<AiToolDefinition> Tools=
            new[]{"echo","refuse","throw","wait"}.Select(n=>new AiToolDefinition(n,n+" tool",JsonSerializer.SerializeToElement(new{type="object"}))).ToArray();
        public IReadOnlyList<AiToolDefinition> ToolDefinitions=>Tools;
        public IReadOnlyList<AiToolDefinition> SelectTools(string prompt,bool aggressive=false)=>Tools;
        public async Task<string> ExecuteAsync(AiToolCall call,CancellationToken cancellationToken)
        {
            switch(call.Name)
            {
                case "echo":return JsonSerializer.Serialize(new{success=true,arguments=JsonNode.Parse(call.ArgumentsJson)});
                case "refuse":return JsonSerializer.Serialize(new{success=false,message="Stale stateId."});
                case "throw":throw new InvalidOperationException("Kernel failed.");
                default:await Task.Delay(Timeout.Infinite,cancellationToken);return "";
            }
        }
    }

    private static McpToolServer Server()=>new(new FakeTools(),()=>FakeTools.Tools,"cadoryx","1.2.3","Use cad_status first.");
    private static async Task<JsonObject> Send(McpToolServer server,object message)=>
        (JsonObject)JsonNode.Parse((await server.HandleAsync(JsonSerializer.Serialize(message),default))!)!;

    [Theory]
    [InlineData("2025-03-26","2025-03-26")]
    [InlineData("2024-11-05","2024-11-05")]
    [InlineData("2099-01-01","2025-06-18")]
    public async Task InitializeAgreesOnAVersionAndAdvertisesTools(string requested,string agreed)
    {
        var reply=await Send(Server(),new{jsonrpc="2.0",id=1,method="initialize",
            @params=new{protocolVersion=requested,capabilities=new{},clientInfo=new{name="test",version="1"}}});
        var result=reply["result"]!;
        Assert.Equal(1,(int)reply["id"]!);
        Assert.Equal(agreed,(string)result["protocolVersion"]!);
        Assert.NotNull(result["capabilities"]!["tools"]);
        Assert.Equal("cadoryx",(string)result["serverInfo"]!["name"]!);
        Assert.Equal("Use cad_status first.",(string)result["instructions"]!);
    }

    [Fact]
    public async Task ToolsListCarriesEveryToolWithItsSchema()
    {
        var tools=(JsonArray)(await Send(Server(),new{jsonrpc="2.0",id="a",method="tools/list"}))["result"]!["tools"]!;
        Assert.Equal(["echo","refuse","throw","wait"],tools.Select(t=>(string)t!["name"]!));
        Assert.All(tools,t=>Assert.Equal("object",(string)t!["inputSchema"]!["type"]!));
    }

    [Fact]
    public async Task ToolCallsReturnTheReceiptAndMarkRefusalsAsErrors()
    {
        var server=Server();
        var echo=(await Send(server,new{jsonrpc="2.0",id=2,method="tools/call",@params=new{name="echo",arguments=new{width=2}}}))["result"]!;
        Assert.False((bool)echo["isError"]!);
        var receipt=JsonNode.Parse((string)echo["content"]![0]!["text"]!)!;
        Assert.Equal(2,(int)receipt["arguments"]!["width"]!);
        Assert.Equal("text",(string)echo["content"]![0]!["type"]!);

        var refused=(await Send(server,new{jsonrpc="2.0",id=3,method="tools/call",@params=new{name="refuse",arguments=new{}}}))["result"]!;
        Assert.True((bool)refused["isError"]!);
        var thrown=(await Send(server,new{jsonrpc="2.0",id=4,method="tools/call",@params=new{name="throw"}}))["result"]!;
        Assert.True((bool)thrown["isError"]!);
        Assert.Contains("Kernel failed.",(string)thrown["content"]![0]!["text"]!);
    }

    [Fact]
    public async Task ProtocolErrorsUseTheJsonRpcCodes()
    {
        var server=Server();
        Assert.Equal(-32602,(int)(await Send(server,new{jsonrpc="2.0",id=5,method="tools/call",@params=new{name="missing"}}))["error"]!["code"]!);
        Assert.Equal(-32602,(int)(await Send(server,new{jsonrpc="2.0",id=6,method="tools/call",@params=new{name="echo",arguments=new[]{1}}}))["error"]!["code"]!);
        Assert.Equal(-32601,(int)(await Send(server,new{jsonrpc="2.0",id=7,method="resources/list"}))["error"]!["code"]!);
        var parse=(JsonObject)JsonNode.Parse((await server.HandleAsync("{not json",default))!)!;
        Assert.Equal(-32700,(int)parse["error"]!["code"]!);Assert.Null(parse["id"]);
        Assert.Null(await server.HandleAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",default));
        Assert.Equal("{}",(await Send(server,new{jsonrpc="2.0",id=8,method="ping"}))["result"]!.ToJsonString());
        var batch=(JsonArray)JsonNode.Parse((await server.HandleAsync(
            "[{\"jsonrpc\":\"2.0\",\"id\":9,\"method\":\"ping\"},{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}]",default))!)!;
        Assert.Equal(9,(int)Assert.Single(batch)!["id"]!);
    }

    [Fact]
    public async Task CancelledNotificationStopsTheRunningCall()
    {
        var server=Server();
        var call=server.HandleAsync("{\"jsonrpc\":\"2.0\",\"id\":10,\"method\":\"tools/call\",\"params\":{\"name\":\"wait\"}}",default);
        await Task.Delay(50);
        Assert.Null(await server.HandleAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":10}}",default));
        var reply=(JsonObject)JsonNode.Parse((await call.WaitAsync(TimeSpan.FromSeconds(10)))!)!;
        Assert.Equal(-32800,(int)reply["error"]!["code"]!);
    }

    private static string UniquePipe()=>"Cadoryx.Mcp.Test."+Guid.NewGuid().ToString("N");

    [Fact]
    public async Task PipeHostServesLinesAndKeepsItsNameFromASecondHost()
    {
        var name=UniquePipe();
        await using var host=new McpPipeHost(Server,name);host.Start();
        await using(var second=new McpPipeHost(Server,name))
            Assert.ThrowsAny<Exception>(second.Start);
        await using var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await client.ConnectAsync(5000);
        using var reader=new StreamReader(client,new UTF8Encoding(false),false,4096,leaveOpen:true);
        await using var writer=new StreamWriter(client,new UTF8Encoding(false),4096,leaveOpen:true){NewLine="\n",AutoFlush=true};
        await writer.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
        await writer.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"x\":1}}}");
        var reply=JsonNode.Parse((await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)))!)!;
        Assert.Equal(1,(int)reply["id"]!);Assert.False((bool)reply["result"]!["isError"]!);
    }

    private static HttpRequestMessage Post(McpHttpHost host,string json,string? token,string? origin=null,string? version=null)
    {
        var request=new HttpRequestMessage(HttpMethod.Post,host.Url){Content=new StringContent(json,Encoding.UTF8,"application/json")};
        request.Headers.Accept.ParseAdd("application/json");request.Headers.Accept.ParseAdd("text/event-stream");
        if(token is not null)request.Headers.Authorization=new("Bearer",token);
        if(origin is not null)request.Headers.Add("Origin",origin);
        if(version is not null)request.Headers.Add("MCP-Protocol-Version",version);
        return request;
    }

    [Fact]
    public async Task HttpHostAnswersAuthorizedLocalRequestsAndRefusesTheRest()
    {
        const string token="test-token-0123456789abcdef";
        await using var host=new McpHttpHost(Server(),0,token);host.Start();
        Assert.StartsWith("http://127.0.0.1:",host.Url);Assert.EndsWith("/mcp",host.Url);
        using var http=new HttpClient();
        const string init="{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}";

        Assert.Equal(401,(int)(await http.SendAsync(Post(host,init,null))).StatusCode);
        Assert.Equal(401,(int)(await http.SendAsync(Post(host,init,"wrong-token-0123456789abcdef"))).StatusCode);
        Assert.Equal(403,(int)(await http.SendAsync(Post(host,init,token,origin:"https://evil.example"))).StatusCode);
        Assert.Equal(400,(int)(await http.SendAsync(Post(host,init,token,version:"1999-01-01"))).StatusCode);
        var get=new HttpRequestMessage(HttpMethod.Get,host.Url);get.Headers.Authorization=new("Bearer",token);
        Assert.Equal(405,(int)(await http.SendAsync(get)).StatusCode);
        var other=new HttpRequestMessage(HttpMethod.Post,host.Url.Replace("/mcp","/other")){Content=new StringContent("{}",Encoding.UTF8,"application/json")};
        Assert.Equal(404,(int)(await http.SendAsync(other)).StatusCode);

        // The same keep-alive client: initialize, the initialized notification, then a tool call.
        var initialized=await http.SendAsync(Post(host,init,token,origin:"http://localhost:5173"));
        Assert.Equal(200,(int)initialized.StatusCode);
        Assert.Equal("application/json",initialized.Content.Headers.ContentType!.MediaType);
        Assert.Equal("cadoryx",(string)JsonNode.Parse(await initialized.Content.ReadAsStringAsync())!["result"]!["serverInfo"]!["name"]!);
        var notified=await http.SendAsync(Post(host,"{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}",token,version:"2025-06-18"));
        Assert.Equal(202,(int)notified.StatusCode);
        var called=await http.SendAsync(Post(host,"{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"z\":3}}}",token,version:"2025-06-18"));
        var result=JsonNode.Parse(await called.Content.ReadAsStringAsync())!["result"]!;
        Assert.False((bool)result["isError"]!);
        Assert.Equal(3,(int)JsonNode.Parse((string)result["content"]![0]!["text"]!)!["arguments"]!["z"]!);

        await using var second=new McpHttpHost(Server(),host.Port,token);
        Assert.ThrowsAny<System.Net.Sockets.SocketException>(second.Start);
    }

    [Fact]
    public async Task HttpCancellationOnAnotherConnectionStopsOnlyThatSessionsCall()
    {
        // A call keeps its connection busy until it is answered, so the client sends the cancellation on another one.
        const string token="test-token-0123456789abcdef";
        await using var host=new McpHttpHost(Server,0,token);host.Start();
        using var calls=new HttpClient();using var notices=new HttpClient();
        const string init="{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}";
        async Task<string> Open()=>(await calls.SendAsync(Post(host,init,token))).Headers.GetValues("Mcp-Session-Id").Single();
        var first=await Open();var second=await Open();Assert.NotEqual(first,second);
        HttpRequestMessage In(string session,string json){var request=Post(host,json,token,version:"2025-06-18");request.Headers.Add("Mcp-Session-Id",session);return request;}
        // Both sessions use request id 7: a cancellation is the sender's own.
        const string wait="{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"wait\"}}";
        const string cancel="{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":7}}";
        var firstCall=calls.SendAsync(In(first,wait));var secondCall=calls.SendAsync(In(second,wait));
        async Task<JsonNode> Cancel(string session,Task<HttpResponseMessage> call)
        {
            // Repeated until the call has started and ends: a cancellation that arrives before its call is ignored.
            for(int i=0;i<50&&!call.IsCompleted;i++)
            {
                Assert.Equal(202,(int)(await notices.SendAsync(In(session,cancel))).StatusCode);
                await Task.WhenAny(call,Task.Delay(200));
            }
            return JsonNode.Parse(await (await call.WaitAsync(TimeSpan.FromSeconds(10))).Content.ReadAsStringAsync())!;
        }
        Assert.Equal(-32800,(int)(await Cancel(first,firstCall))["error"]!["code"]!);
        await Task.Delay(300);Assert.False(secondCall.IsCompleted);
        Assert.Equal(-32800,(int)(await Cancel(second,secondCall))["error"]!["code"]!);
    }

    private static Process StartBridge(string pipe)
    {
        var exe=Path.Combine(AppContext.BaseDirectory,"Cadoryx.Mcp.exe");
        Assert.True(File.Exists(exe),"Cadoryx.Mcp.exe is copied next to the tests: "+exe);
        var start=new ProcessStartInfo(exe,["--pipe",pipe]){RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            UseShellExecute=false,StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8};
        return Process.Start(start)!;
    }

    private static async Task<JsonNode> ReadReply(Process bridge)=>
        JsonNode.Parse((await bridge.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(20)))!)!;

    [Fact]
    public async Task BridgeAnswersWithAnErrorWhileCadoryxIsNotRunningAndConnectsOnceItIs()
    {
        var name=UniquePipe();
        using var bridge=StartBridge(name);
        try
        {
            bridge.StandardInput.NewLine="\n";
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}");
            await bridge.StandardInput.FlushAsync();
            var refused=await ReadReply(bridge);
            Assert.Equal(1,(int)refused["id"]!);Assert.Equal(-32000,(int)refused["error"]!["code"]!);
            Assert.Contains("not running",(string)refused["error"]!["message"]!);

            await using var host=new McpPipeHost(Server,name);host.Start();
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":\"two\",\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}");
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"echo\",\"arguments\":{\"y\":2}}}");
            await bridge.StandardInput.FlushAsync();
            var initialized=await ReadReply(bridge);
            Assert.Equal("two",(string)initialized["id"]!);Assert.Equal("cadoryx",(string)initialized["result"]!["serverInfo"]!["name"]!);
            var called=await ReadReply(bridge);
            Assert.Equal(3,(int)called["id"]!);
            Assert.Equal(2,(int)JsonNode.Parse((string)called["result"]!["content"]![0]!["text"]!)!["arguments"]!["y"]!);

            bridge.StandardInput.Close();
            Assert.True(bridge.WaitForExit(10000),"The bridge exits when the agent closes stdin.");
            Assert.Equal(0,bridge.ExitCode);
        }
        finally{if(!bridge.HasExited)bridge.Kill();}
    }

    [Fact]
    public async Task BridgeFailsRequestsCadoryxDropsWhenTheWindowCloses()
    {
        var name=UniquePipe();
        var host=new McpPipeHost(Server,name);host.Start();
        using var bridge=StartBridge(name);
        try
        {
            bridge.StandardInput.NewLine="\n";
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}");
            await bridge.StandardInput.FlushAsync();
            Assert.Equal(1,(int)(await ReadReply(bridge))["id"]!);
            await bridge.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"wait\"}}");
            await bridge.StandardInput.FlushAsync();
            await Task.Delay(300);
            await host.DisposeAsync();
            var dropped=await ReadReply(bridge);
            Assert.Equal(2,(int)dropped["id"]!);Assert.Equal(-32000,(int)dropped["error"]!["code"]!);
        }
        finally{if(!bridge.HasExited)bridge.Kill();}
    }
}
