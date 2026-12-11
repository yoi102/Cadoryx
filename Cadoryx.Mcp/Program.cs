using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Cadoryx.Agent.Mcp;

// MCP stdio server: each line on stdin is a JSON-RPC message for the running Cadoryx window, each line Cadoryx
// answers goes to stdout. Cadoryx itself executes the tools on the documents it has open. When Cadoryx is not
// running, every request is answered with an error instead of the process exiting, and the next request reconnects.
string pipeName=McpPipeHost.DefaultPipeName;
for(int i=0;i<args.Length;i++)
{
    if(args[i]=="--pipe"&&i+1<args.Length)pipeName=args[++i];
    else if(args[i] is "--help" or "-h")
    {
        Console.Error.WriteLine("Cadoryx.Mcp [--pipe <name>]\nMCP stdio server for the running Cadoryx window. Register it with your agent, e.g.\n  claude mcp add cadoryx -- \"<path>\\Cadoryx.Mcp.exe\"");
        return 0;
    }
    else{Console.Error.WriteLine($"Unknown argument: {args[i]}");return 2;}
}
return await new McpBridge(pipeName).RunAsync(Console.OpenStandardInput(),Console.OpenStandardOutput());

sealed class McpBridge(string pipeName)
{
    private const string NotRunning="Cadoryx is not running, or its MCP service is turned off (Application settings > General). Start Cadoryx and try again.";
    private const string Disconnected="Cadoryx closed the connection before answering (the window was closed or the MCP service was turned off).";
    private readonly SemaphoreSlim output=new(1,1);
    private readonly Lock gate=new();
    private HashSet<string> pending=[];
    private StreamWriter? stdout;
    private NamedPipeClientStream? pipe;
    private StreamWriter? toCadoryx;

    private Task? pumpTask;
    private TaskCompletionSource? drained;

    public async Task<int> RunAsync(Stream input,Stream outputStream)
    {
        await using var outWriter=new StreamWriter(outputStream,new UTF8Encoding(false),4096,leaveOpen:true){NewLine="\n",AutoFlush=true};
        stdout=outWriter;
        using var stdin=new StreamReader(input,new UTF8Encoding(false));
        try
        {
            while(await stdin.ReadLineAsync() is {} line)
            {
                if(line.Length==0)continue;
                var id=RequestId(line);
                if(!await EnsureConnectedAsync())
                {
                    if(id is not null)await WriteAsync(ErrorReply(id,NotRunning));
                    continue;
                }
                if(id is not null)lock(gate){pending.Add(id);drained=null;}
                try{await toCadoryx!.WriteLineAsync(line);}
                catch(IOException)
                {
                    Drop();
                    if(id is not null){lock(gate)pending.Remove(id);await WriteAsync(ErrorReply(id,NotRunning));}
                }
            }
            // Wait briefly for in-flight replies when stdin closes after pipelined requests.
            Task? waitDrained=null;
            lock(gate)
            {
                if(pending.Count>0)
                {
                    drained??=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    waitDrained=drained.Task;
                }
            }
            if(waitDrained is not null)
            {
                try{await waitDrained.WaitAsync(TimeSpan.FromSeconds(5));}
                catch(TimeoutException){}
            }
            Drop();
            if(pumpTask is {} pump)
            {
                try{await pump.WaitAsync(TimeSpan.FromSeconds(2));}
                catch(TimeoutException){}
            }
            return 0;
        }
        finally
        {
            Drop();
            output.Dispose();
        }
    }

    private async Task<bool> EnsureConnectedAsync()
    {
        if(pipe is {IsConnected:true})return true;
        Drop();
        var client=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        try{await client.ConnectAsync(1500);}
        catch(Exception error) when(error is TimeoutException or IOException or UnauthorizedAccessException)
        {await client.DisposeAsync();return false;}
        pipe=client;var requests=new HashSet<string>();lock(gate)pending=requests;
        toCadoryx=new StreamWriter(client,new UTF8Encoding(false),4096,leaveOpen:true){NewLine="\n",AutoFlush=true};
        pumpTask=Task.Run(()=>PumpRepliesAsync(client,requests));
        return true;
    }

    private async Task PumpRepliesAsync(NamedPipeClientStream client,HashSet<string> requests)
    {
        try
        {
            using var reader=new StreamReader(client,new UTF8Encoding(false),false,4096,leaveOpen:true);
            while(await reader.ReadLineAsync() is {} line)
            {
                if(ResponseId(line) is {} id)
                {
                    lock(gate)
                    {
                        requests.Remove(id);
                        if(requests.Count==0)drained?.TrySetResult();
                    }
                }
                await WriteAsync(line);
            }
        }
        catch(Exception error) when(error is IOException or ObjectDisposedException){}
        // Requests Cadoryx accepted but never answered get an error, so the agent does not wait forever.
        string[] lost;
        lock(gate){lost=[..requests];requests.Clear();drained?.TrySetResult();}
        foreach(var id in lost)await WriteAsync(ErrorReply(id,Disconnected));
    }

    private void Drop()
    {
        try{toCadoryx?.Dispose();}catch(IOException){}
        pipe?.Dispose();
        pipe=null;toCadoryx=null;
    }

    private async Task WriteAsync(string line)
    {
        try
        {
            await output.WaitAsync();
            try{await stdout!.WriteLineAsync(line);}
            finally{output.Release();}
        }
        catch(ObjectDisposedException){}
    }

    // Request ids are kept as raw JSON so 1 and "1" stay distinct, exactly as the client sent them.
    private static string? RequestId(string line)
    {
        try
        {
            using var message=JsonDocument.Parse(line);
            var root=message.RootElement;
            return root.ValueKind==JsonValueKind.Object&&root.TryGetProperty("method",out _)&&root.TryGetProperty("id",out var id)?id.GetRawText():null;
        }
        catch(JsonException){return null;}
    }

    private static string? ResponseId(string line)
    {
        try
        {
            using var message=JsonDocument.Parse(line);
            var root=message.RootElement;
            return root.ValueKind==JsonValueKind.Object&&!root.TryGetProperty("method",out _)&&root.TryGetProperty("id",out var id)?id.GetRawText():null;
        }
        catch(JsonException){return null;}
    }

    // The source-generated string type: the same text as the reflection-based default, and the bridge needs no reflection, so it is published
    // with NativeAOT beside the Avalonia interface.
    private static string ErrorReply(string rawId,string message)=>
        $"{{\"jsonrpc\":\"2.0\",\"id\":{rawId},\"error\":{{\"code\":-32000,\"message\":{JsonSerializer.Serialize(message,McpBridgeJson.Default.String)}}}}}";
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class McpBridgeJson:System.Text.Json.Serialization.JsonSerializerContext;
