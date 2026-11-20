using System.IO.Pipes;
using System.Text;

namespace Cadoryx.Agent.Mcp;

/// <summary>
/// Serves an <see cref="McpToolServer"/> on a local named pipe. Each client connection is one MCP session of
/// newline-delimited JSON-RPC messages, the framing of the MCP stdio transport, so the stdio bridge only copies lines.
/// The pipe is <see cref="PipeOptions.CurrentUserOnly"/>: other Windows users cannot connect, and nothing listens on the network.
/// </summary>
public sealed class McpPipeHost : IAsyncDisposable
{
    /// <summary>The pipe a running Cadoryx serves for the current Windows user.</summary>
    public static string DefaultPipeName {get;}=$"Cadoryx.Mcp.{Sanitize(Environment.UserDomainName)}.{Sanitize(Environment.UserName)}";
    private const int MaxMessageChars=16*1024*1024;
    private readonly Func<McpToolServer> createServer;
    private readonly string pipeName;
    private readonly CancellationTokenSource stopping=new();
    private readonly List<Task> connections=[];
    private readonly Lock gate=new();
    private Task? accepting;

    public McpPipeHost(Func<McpToolServer> createServer,string? pipeName=null)
    {
        this.createServer=createServer??throw new ArgumentNullException(nameof(createServer));
        this.pipeName=pipeName??DefaultPipeName;
    }

    public string PipeName=>pipeName;

    /// <summary>
    /// Claims the pipe name. Throws <see cref="IOException"/> when another process (for example a second Cadoryx window)
    /// already serves it: the first pipe instance is created exclusively and one listening instance is kept at all times.
    /// </summary>
    public void Start()
    {
        if(accepting is not null)throw new InvalidOperationException("The MCP pipe host is already started.");
        var first=Create(PipeOptions.FirstPipeInstance);
        accepting=Task.Run(()=>AcceptAsync(first));
    }

    private NamedPipeServerStream Create(PipeOptions extra)=>new(pipeName,PipeDirection.InOut,NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly|extra);

    private async Task AcceptAsync(NamedPipeServerStream listening)
    {
        try
        {
            while(true)
            {
                await listening.WaitForConnectionAsync(stopping.Token).ConfigureAwait(false);
                // Open the next instance before serving this one, so the name is never free for another process.
                var connected=listening;listening=Create(PipeOptions.None);
                lock(gate){connections.RemoveAll(t=>t.IsCompleted);connections.Add(ServeAsync(connected));}
            }
        }
        catch(OperationCanceledException){}
        finally{await listening.DisposeAsync().ConfigureAwait(false);}
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        var server=createServer();
        var writeLock=new SemaphoreSlim(1,1);
        var pending=new List<Task>();
        try
        {
            using var reader=new StreamReader(pipe,new UTF8Encoding(false),false,4096,leaveOpen:true);
            await using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,leaveOpen:true){NewLine="\n",AutoFlush=true};
            while(!stopping.IsCancellationRequested)
            {
                var line=await reader.ReadLineAsync(stopping.Token).ConfigureAwait(false);
                if(line is null)break;
                if(line.Length==0)continue;
                if(line.Length>MaxMessageChars){await WriteAsync(writer,writeLock,"{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32600,\"message\":\"Message too large\"}}").ConfigureAwait(false);continue;}
                // Requests run concurrently so a cancellation notification can reach a long tool call.
                pending.RemoveAll(t=>t.IsCompleted);
                pending.Add(Task.Run(async()=>
                {
                    var reply=await server.HandleAsync(line,stopping.Token).ConfigureAwait(false);
                    if(reply is not null)await WriteAsync(writer,writeLock,reply).ConfigureAwait(false);
                }));
            }
            try{await Task.WhenAll(pending).ConfigureAwait(false);}catch(Exception){}
        }
        catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException){}
        finally{await pipe.DisposeAsync().ConfigureAwait(false);}
    }

    private static async Task WriteAsync(StreamWriter writer,SemaphoreSlim writeLock,string message)
    {
        await writeLock.WaitAsync().ConfigureAwait(false);
        try{await writer.WriteLineAsync(message).ConfigureAwait(false);}
        catch(Exception error) when(error is IOException or ObjectDisposedException){}
        finally{writeLock.Release();}
    }

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        Task[] all;
        lock(gate)all=[..connections,..(accepting is null?Array.Empty<Task>():[accepting])];
        try{await Task.WhenAll(all).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}
        catch(Exception){}
        stopping.Dispose();
    }

    private static string Sanitize(string value)
    {
        var builder=new StringBuilder(value.Length);
        foreach(var c in value)builder.Append(char.IsLetterOrDigit(c)||c is '-' or '_'?c:'_');
        return builder.Length==0?"user":builder.ToString();
    }
}
