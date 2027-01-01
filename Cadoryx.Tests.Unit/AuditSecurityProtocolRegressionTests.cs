using System.IO.Pipes;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Cadoryx.Agent;
using Cadoryx.Agent.Codex;
using Cadoryx.Agent.Mcp;
using Cadoryx.AI.Contracts;
using Cadoryx.AI.LmStudio;
using Cadoryx.CommandLine;
using Cadoryx.Db;
using Xunit;

namespace Cadoryx.Tests;

public sealed class AuditSecurityProtocolRegressionTests
{
    [Theory]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":null,\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":{},\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":[1],\"method\":\"ping\"}")]
    [InlineData("{\"jsonrpc\":\"2.0\",\"id\":true,\"method\":\"ping\"}")]
    public async Task McpToolServerRejectsNullAndNonPrimitiveIds(string json)
    {
        var server = new McpToolServer(new EchoTools(), () => EchoTools.Tools, "cadoryx", "1", "inst");
        var reply = (JsonObject)JsonNode.Parse((await server.HandleAsync(json, default))!)!;
        Assert.Equal(-32600, (int)reply["error"]!["code"]!);
    }

    [Fact]
    public async Task McpToolServerCapsBatchSize()
    {
        var server = new McpToolServer(new EchoTools(), () => EchoTools.Tools, "cadoryx", "1", "inst");
        var batch = new JsonArray();
        for (int i = 0; i <= McpToolServer.MaximumBatchSize; i++)
            batch.Add(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = i, ["method"] = "ping" });
        var reply = (JsonObject)JsonNode.Parse((await server.HandleAsync(batch.ToJsonString(), default))!)!;
        Assert.Equal(-32600, (int)reply["error"]!["code"]!);
    }

    [Fact]
    public async Task McpHttpHostValidatesHostOriginContentTypeAndPerSessionServer()
    {
        const string token = "audit-http-token-0123456789abcdef";
        int serverCount = 0;
        await using var host = new McpHttpHost(() =>
        {
            Interlocked.Increment(ref serverCount);
            return new McpToolServer(new EchoTools(), () => EchoTools.Tools, "cadoryx", "1", "inst");
        }, 0, token);
        host.Start();

        static async Task<string> RawRequestAsync(int port, string raw)
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(IPAddress.Loopback, port);
            var stream = tcp.GetStream();
            await stream.WriteAsync(Encoding.ASCII.GetBytes(raw));
            var buf = new byte[4096];
            int n = await stream.ReadAsync(buf);
            return Encoding.ASCII.GetString(buf, 0, n);
        }

        // Missing Host header -> 400
        var missingHost = await RawRequestAsync(host.Port,
            $"POST /mcp HTTP/1.1\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}");
        Assert.StartsWith("HTTP/1.1 400 ", missingHost, StringComparison.Ordinal);

        // DNS-rebinding Host header -> 403
        var evilHost = await RawRequestAsync(host.Port,
            $"POST /mcp HTTP/1.1\r\nHost: evil.example:{host.Port}\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}");
        Assert.StartsWith("HTTP/1.1 403 ", evilHost, StringComparison.Ordinal);

        // Non-http(s) Origin -> 403
        var fileOrigin = await RawRequestAsync(host.Port,
            $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{host.Port}\r\nOrigin: file://localhost\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}");
        Assert.StartsWith("HTTP/1.1 403 ", fileOrigin, StringComparison.Ordinal);

        // Bad media type prefix bypass -> 415
        var badType = await RawRequestAsync(host.Port,
            $"POST /mcp HTTP/1.1\r\nHost: 127.0.0.1:{host.Port}\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json-evil\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{{}}");
        Assert.StartsWith("HTTP/1.1 415 ", badType, StringComparison.Ordinal);

        // Valid request -> 200
        const string ping = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
        var ok = await RawRequestAsync(host.Port,
            $"POST /mcp HTTP/1.1\r\nHost: localhost:{host.Port}\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {ping.Length}\r\nConnection: close\r\n\r\n{ping}");
        Assert.StartsWith("HTTP/1.1 200 ", ok, StringComparison.Ordinal);
        // A request without a session is answered by the host's one shared server, whatever connection carries it.
        Assert.Equal(1, serverCount);

        // Each initialize opens a session with its own server; its id routes later requests on any connection.
        string Raw(string body, string? session) =>
            $"POST /mcp HTTP/1.1\r\nHost: localhost:{host.Port}\r\nAuthorization: Bearer {token}\r\nContent-Type: application/json\r\n" +
            (session is null ? "" : $"Mcp-Session-Id: {session}\r\n") + $"Content-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
        static string SessionOf(string response) =>
            response.Split("\r\n").Single(l => l.StartsWith("Mcp-Session-Id: ", StringComparison.Ordinal))["Mcp-Session-Id: ".Length..];
        const string init = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-06-18\"}}";
        var first = SessionOf(await RawRequestAsync(host.Port, Raw(init, null)));
        var second = SessionOf(await RawRequestAsync(host.Port, Raw(init, null)));
        Assert.Matches("^[0-9A-F]{32}$", first);
        Assert.NotEqual(first, second);
        Assert.Equal(3, serverCount);
        Assert.StartsWith("HTTP/1.1 200 ", await RawRequestAsync(host.Port, Raw(ping, first)), StringComparison.Ordinal);
        Assert.Equal(3, serverCount);
        Assert.StartsWith("HTTP/1.1 404 ", await RawRequestAsync(host.Port, Raw(ping, "0123456789ABCDEF")), StringComparison.Ordinal);
        var delete = $"DELETE /mcp HTTP/1.1\r\nHost: localhost:{host.Port}\r\nAuthorization: Bearer {token}\r\nMcp-Session-Id: {first}\r\nConnection: close\r\n\r\n";
        Assert.StartsWith("HTTP/1.1 200 ", await RawRequestAsync(host.Port, delete), StringComparison.Ordinal);
        Assert.StartsWith("HTTP/1.1 404 ", await RawRequestAsync(host.Port, Raw(ping, first)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(@"C:\tools\codex&calc.cmd")]
    [InlineData(@"C:\tools\codex|evil.BAT")]
    [InlineData(@"C:\tools\codex^evil.cmd")]
    [InlineData(@"C:\tools\codex%OS%.bat")]
    public void CodexTransportRejectsBatchPathMetacharacters(string path)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Throws<ArgumentException>(() => ProcessCodexAppServerTransport.CreateStartInfo(path, "default"));
    }

    [Fact]
    public void CodexTransportUsesSystemCmdForUppercaseBatch()
    {
        if (!OperatingSystem.IsWindows()) return;
        var info = ProcessCodexAppServerTransport.CreateStartInfo(@"C:\Tools\CODEX.CMD", "default");
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "cmd.exe"), info.FileName, ignoreCase: true);
    }

    [Fact]
    public async Task CodexClientReconnectsAfterTransportEof()
    {
        var factory = new ReconnectFactory();
        using var client = new CodexAppServerClient(factory);
        var options = new CodexAgentOptions("fake-codex", "m1", "medium", "default", Environment.CurrentDirectory);

        var firstModels = await client.GetModelsAsync(options);
        Assert.Equal(["m1"], firstModels);
        Assert.Single(factory.Transports);

        // Simulate abrupt child exit / stdout EOF on first transport and wait deterministically for teardown.
        factory.Transports[0].CloseOutput();
        await factory.Transports[0].DisposedTask.WaitAsync(TimeSpan.FromSeconds(5));

        // Next call must start a fresh transport instead of hanging on the dead one.
        var secondModels = await client.GetModelsAsync(options).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["m1"], secondModels);
        Assert.Equal(2, factory.Transports.Count);
    }

    [Fact]
    public async Task LmStudioRejectsCleartextRemoteHttpAndOversizedResponse()
    {
        using var okHandler = new StaticHandler("{\"data\":[{\"id\":\"m1\"}]}");
        using var http = new HttpClient(okHandler);
        var lookups = new List<string>();
        var client = new LmStudioChatClient(http) { ResolveHostAsync = (host, _) => { lookups.Add(host); throw new InvalidOperationException("No lookup expected for " + host); } };

        // Cleartext HTTP to a public host is rejected, a public name without being looked up (12-11; message translated since 12-14).
        var publicName = await Assert.ThrowsAsync<ArgumentException>(() => client.GetModelsAsync("http://llm.example.com/v1"));
        Assert.Equal("Ui.LmStudioCleartextPublic", Assert.IsType<CadMessage>(publicName.Data[CadMessage.DataKey]).Key);
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetModelsAsync("http://8.8.8.8:1234/v1"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.GetModelsAsync("http://[2001:4860::8888]:1234/v1"));
        Assert.Empty(lookups);

        // Loopback HTTP and remote HTTPS are allowed
        Assert.Equal(["m1"], await client.GetModelsAsync("http://127.0.0.1:1234/v1"));
        Assert.Equal(["m1"], await client.GetModelsAsync("https://llm.example.com/v1"));
        // 2026-12-14: LM Studio on another machine of the local network (it was refused with an English error).
        Assert.Equal(["m1"], await client.GetModelsAsync("http://192.168.1.50:1234/v1"));

        // Oversized metadata response (> 2 MB) is rejected
        using var bigHandler = new StaticHandler(new string(' ', 3 * 1024 * 1024));
        using var bigHttp = new HttpClient(bigHandler);
        await Assert.ThrowsAsync<InvalidDataException>(() => new LmStudioChatClient(bigHttp).GetModelsAsync("http://localhost:1234/v1"));
    }

    /// <summary>2026-12-14: plain HTTP to LM Studio stays on this computer or the local network.</summary>
    [Theory]
    [InlineData("http://10.0.0.7:1234/v1", true)]
    [InlineData("http://172.16.0.1:1234/v1", true)]
    [InlineData("http://172.31.255.254:1234/v1", true)]
    [InlineData("http://192.168.0.20:1234/v1", true)]
    [InlineData("http://169.254.10.10:1234/v1", true)]
    [InlineData("http://[fe80::1]:1234/v1", true)]
    [InlineData("http://[fd12:3456::1]:1234/v1", true)]
    [InlineData("http://[::1]:1234/v1", true)]
    [InlineData("http://[::ffff:192.168.1.2]:1234/v1", true)]
    [InlineData("http://localhost:1234/v1", true)]
    [InlineData("http://172.32.0.1:1234/v1", false)]
    [InlineData("http://172.15.255.255:1234/v1", false)]
    [InlineData("http://11.0.0.1:1234/v1", false)]
    [InlineData("http://100.64.0.1:1234/v1", false)]
    [InlineData("http://[::ffff:8.8.8.8]:1234/v1", false)]
    [InlineData("http://[2606:4700::1111]:1234/v1", false)]
    [InlineData("http://0.0.0.0:1234/v1", false)]
    [InlineData("http://lmstudio.example:1234/v1", false)]
    public async Task LmStudioAllowsPlainHttpOnlyOnTheLocalNetwork(string endpoint, bool allowed)
    {
        using var okHandler = new StaticHandler("{\"data\":[{\"id\":\"m1\"}]}");
        using var http = new HttpClient(okHandler);
        var client = new LmStudioChatClient(http) { ResolveHostAsync = (host, _) => throw new InvalidOperationException("No lookup expected for " + host) };
        if (allowed) Assert.Equal(["m1"], await client.GetModelsAsync(endpoint));
        else await Assert.ThrowsAsync<ArgumentException>(() => client.GetModelsAsync(endpoint));
    }

    /// <summary>An mDNS or bare machine name is looked up once; every address it has must be local. A failed lookup refuses.</summary>
    [Theory]
    [InlineData("http://lmstudio.local:1234/v1", "192.168.1.20", true)]
    [InlineData("http://LMSTUDIO-PC:1234/v1", "10.1.2.3|fe80::2", true)]
    [InlineData("http://lmstudio.local:1234/v1", "192.168.1.20|8.8.8.8", false)]
    [InlineData("http://gpu-box:1234/v1", "", false)]
    [InlineData("http://gpu-box:1234/v1", "fail", false)]
    public async Task LmStudioLooksUpLocalNamesBeforePlainHttp(string endpoint, string addresses, bool allowed)
    {
        using var okHandler = new StaticHandler("{\"data\":[{\"id\":\"m1\"}]}");
        using var http = new HttpClient(okHandler);
        var lookups = new List<string>();
        var client = new LmStudioChatClient(http)
        {
            ResolveHostAsync = (host, _) =>
            {
                lookups.Add(host);
                if (addresses == "fail") throw new SocketException((int)SocketError.HostNotFound);
                return Task.FromResult(addresses.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(IPAddress.Parse).ToArray());
            }
        };
        if (allowed) Assert.Equal(["m1"], await client.GetModelsAsync(endpoint));
        else
        {
            var refused = await Assert.ThrowsAsync<ArgumentException>(() => client.GetModelsAsync(endpoint));
            Assert.Equal("Ui.LmStudioCleartextPublic", Assert.IsType<CadMessage>(refused.Data[CadMessage.DataKey]).Key);
        }
        Assert.Single(lookups);
    }

    [Fact]
    public async Task LmStudioConnectCallbackBlocksDnsRebindingToPublicIpAndAllowsLocalLoopback()
    {
        // 1. DNS rebinding: BuildEndpointAsync sees a local IP, then ConnectCallback receives a public IP -> blocked before socket connect.
        int calls = 0;
        Task<IPAddress[]> RebindingResolver(string host, CancellationToken ct) =>
            Task.FromResult(Interlocked.Increment(ref calls) == 1
                ? new[] { IPAddress.Parse("192.168.1.20") }
                : new[] { IPAddress.Parse("8.8.8.8") });
        using (var rebindHttp = LmStudioChatClient.CreateHttpClient(RebindingResolver))
        {
            var client = new LmStudioChatClient(rebindHttp) { ResolveHostAsync = RebindingResolver };
            var blocked = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetModelsAsync("http://rebind.local:1234/v1"));
            Assert.Equal("Ui.LmStudioCleartextPublic", Assert.IsType<CadMessage>(blocked.Data[CadMessage.DataKey]).Key);
            Assert.Equal(2, calls);
        }

        // 2. Valid local name resolving to loopback connects cleanly to a local TCP listener without hitting external DNS.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serveTask = Task.Run(async () =>
        {
            using var tcp = await listener.AcceptTcpClientAsync();
            using var stream = tcp.GetStream();
            var buf = new byte[1024];
            _ = await stream.ReadAsync(buf);
            const string body = "{\"data\":[{\"id\":\"local-m1\"}]}";
            var response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}";
            await stream.WriteAsync(System.Text.Encoding.ASCII.GetBytes(response));
        });
        static Task<IPAddress[]> LoopbackResolver(string host, CancellationToken ct) => Task.FromResult(new[] { IPAddress.Loopback });
        using var okHttp = LmStudioChatClient.CreateHttpClient(LoopbackResolver);
        var okClient = new LmStudioChatClient(okHttp) { ResolveHostAsync = LoopbackResolver };
        Assert.Equal(["local-m1"], await okClient.GetModelsAsync($"http://lmstudio.local:{port}/v1"));
        await serveTask;
    }

    [Fact]
    public async Task AgentRunnerRefusesUndeclaredToolsAndCatchesToolExceptions()
    {
        var fakeChat = new SequenceChatClient(
            new AiChatCompletion(null, [
                new AiToolCall("c1", "undeclared_tool", "{}"),
                new AiToolCall("c2", "throw", "{}")
            ], "fixture"),
            new AiChatCompletion("Recovered cleanly", [], "fixture"));
        var tools = new EchoTools();
        var conversation = new AgentConversation();
        conversation.AddUser("Run tools");

        var result = await new AgentRunner(fakeChat).RunAsync(
            new("http://localhost/v1", "fixture", "System", "Run tools", conversation, 8192, 0.2, tools, 4));

        Assert.False(result.ResponseWasEmpty);
        var toolReplies = conversation.Messages.Where(m => m.Role == AiChatRole.Tool).ToArray();
        Assert.Equal(2, toolReplies.Length);
        Assert.Contains("not available", toolReplies[0].Content);
        Assert.Contains("Boom", toolReplies[1].Content);
        Assert.DoesNotContain("undeclared_tool", tools.Executed);
    }

    [Theory]
    [InlineData(@"\\server\share\file.step", false)]
    [InlineData(@"//server/share/file.step", false)]
    [InlineData(@"\\.\pipe\cadoryx", false)]
    [InlineData(@"\\?\C:\temp\file.step", false)]
    [InlineData(@"relative\file.step", false)]
    [InlineData(@"\??\UNC\server\share\file.step", false)]
    [InlineData(@"/??/UNC/server/share/file.step", false)]
    [InlineData(@"\??\C:\temp\file.step", false)]
    [InlineData(@"\Device\Mup\server\share\file.step", false)]
    [InlineData(@"\temp\file.step", false)]
    [InlineData(@"C:file.step", false)]
    [InlineData(@"C:\temp\NUL", false)]
    [InlineData(@"C:\temp\com1.step", false)]
    [InlineData(@"C:\temp\lpt1 .step", false)]
    [InlineData(@"C:\temp\file.step", true)]
    [InlineData(@"C:/temp/file.step", true)]
    [InlineData(@"D:\Console\nullable.step", true)]
    public void LocalPathGuardRejectsUncDeviceAndRelativePaths(string path, bool expected)
    {
        Assert.Equal(expected, LocalPathGuard.IsAllowedLocalAbsolutePath(path));
    }

    [Fact]
    public async Task CommandLineRejectsDuplicateJsonKeysInDrawingAndModel()
    {
        var service = new CadCommandLineService();
        var drawing = await service.ExecuteAsync("DRAWING {\"action\":\"contract\",\"action\":\"inspect\"}", new DummyContext());
        Assert.False(drawing.Success);
        Assert.Contains("Duplicate", drawing.Message);

        var model = await service.ExecuteAsync("MODEL {\"action\":\"create\",\"action\":\"edit\"}", new DummyContext());
        Assert.False(model.Success);
        Assert.Contains("Duplicate", model.Message);
    }

    private sealed class EchoTools : IAgentToolset
    {
        public static readonly IReadOnlyList<AiToolDefinition> Tools =
            new[] { "echo", "throw" }.Select(n => new AiToolDefinition(n, n, JsonSerializer.SerializeToElement(new { type = "object" }))).ToArray();
        public List<string> Executed { get; } = [];
        public IReadOnlyList<AiToolDefinition> ToolDefinitions => Tools;
        public IReadOnlyList<AiToolDefinition> SelectTools(string prompt, bool aggressive = false) => Tools;
        public Task<string> ExecuteAsync(AiToolCall call, CancellationToken cancellationToken)
        {
            Executed.Add(call.Name);
            if (call.Name == "throw") throw new InvalidOperationException("Boom");
            return Task.FromResult("{\"success\":true}");
        }
    }

    private sealed class StaticHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private sealed class SequenceChatClient(params AiChatCompletion[] replies) : IAiChatClient
    {
        private readonly Queue<AiChatCompletion> queue = new(replies);
        public Task<IReadOnlyList<string>> GetModelsAsync(string endpoint, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<AiChatCompletion> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken = default) => Task.FromResult(queue.Dequeue());
    }

    private sealed class ReconnectFactory : ICodexAppServerTransportFactory
    {
        public List<FakeCodexTransport> Transports { get; } = [];
        public ICodexAppServerTransport Start(CodexAgentOptions options)
        {
            var t = new FakeCodexTransport();
            Transports.Add(t);
            return t;
        }
    }

    private sealed class FakeCodexTransport : ICodexAppServerTransport
    {
        private readonly Channel<string> incoming = Channel.CreateUnbounded<string>();
        private readonly TaskCompletionSource disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task DisposedTask => disposed.Task;
        public void CloseOutput() => incoming.Writer.TryComplete();
        public async Task<string?> ReadLineAsync(CancellationToken cancellationToken)
        {
            try
            {
                if (await incoming.Reader.WaitToReadAsync(cancellationToken) && incoming.Reader.TryRead(out var line))
                    return line;
                return null;
            }
            catch (ChannelClosedException) { return null; }
        }
        public Task WriteLineAsync(string line, CancellationToken cancellationToken)
        {
            using var doc = JsonDocument.Parse(line);
            if (!doc.RootElement.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out var id)) return Task.CompletedTask;
            var method = doc.RootElement.GetProperty("method").GetString();
            if (method == "initialize")
                incoming.Writer.TryWrite(JsonSerializer.Serialize(new { id, result = new { } }));
            else if (method == "model/list")
                incoming.Writer.TryWrite(JsonSerializer.Serialize(new { id, result = new { data = new[] { new { id = "m1" } } } }));
            return Task.CompletedTask;
        }
        public string GetErrorSummary() => "";
        public void Dispose() { incoming.Writer.TryComplete(); disposed.TrySetResult(); }
    }

    private sealed class DummyContext : ICadCommandContext
    {
        public string DocumentName => "Dummy";
        public int BodyCount => 0;
        public int SelectionCount => 0;
        public bool CanUndo => false;
        public bool CanRedo => false;
        public IReadOnlyList<string> ListBodies(int limit) => [];
        public IReadOnlyList<string> FindBodies(string query, int limit) => [];
        public IReadOnlyList<string> ListSelection(int limit) => [];
        public IReadOnlyList<string> ListParts(int limit) => [];
        public IReadOnlyList<string> ListFeatures(int limit) => [];
        public IReadOnlyList<string> ListLayers(int limit) => [];
        public IReadOnlyList<string> ListMaterials(int limit) => [];
        public IReadOnlyList<string> ListSketches(int limit) => [];
        public IReadOnlyList<string> ListDrawings(int limit) => [];
        public IReadOnlyList<string> ListOccurrences(int limit) => [];
        public string ScaleSummary => "";
        public CadGridState Grid => new(true, 10, true);
        public Task SetGridAsync(bool? visible = null, double? spacingMm = null, bool? snap = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public string DisplayMode => "Shaded";
        public void SetDisplayMode(string mode) { }
        public CadCommandResult IsolateSelection() => new(true, "");
        public CadCommandResult HideSelection() => new(true, "");
        public CadCommandResult ShowAll() => new(true, "");
        public CadCommandResult FocusSelection() => new(true, "");
        public CadCommandResult SelectBody(string exactName) => new(true, "");
        public Task UndoAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RedoAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Fit() { }
        public void SetView(string direction) { }
        public void ClearSelection() { }
        public void StartInteractiveTool(string kind) { }
        public bool CancelInteractiveTool() => false;
        public Task CreateBoxAsync(string name, double width, double depth, double height, double x, double y, double z, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task CreateCylinderAsync(string name, double radius, double height, double x, double y, double z, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
