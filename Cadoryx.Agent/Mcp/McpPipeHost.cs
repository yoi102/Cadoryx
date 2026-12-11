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
            while(!stopping.IsCancellationRequested)
            {
                await listening.WaitForConnectionAsync(stopping.Token).ConfigureAwait(false);
                // Open the next instance before serving this one, so the name is never free for another process.
                var connected=listening;
                NamedPipeServerStream next;
                try{next=Create(PipeOptions.None);}
                catch(Exception error) when(error is IOException or UnauthorizedAccessException)
                {
                    await connected.DisposeAsync().ConfigureAwait(false);
                    break;
                }
                listening=next;
                lock(gate){connections.RemoveAll(t=>t.IsCompleted);connections.Add(ServeAsync(connected));}
            }
        }
        catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException){}
        finally{await listening.DisposeAsync().ConfigureAwait(false);}
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        var server=createServer();
        using var writeLock=new SemaphoreSlim(1,1);
        using var connectionStop=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
        var pending=new List<Task>();
        try
        {
            using var reader=new StreamReader(pipe,new UTF8Encoding(false),false,4096,leaveOpen:true);
            var bounded=new BoundedLineReader(reader,MaxMessageChars);
            await using var writer=new StreamWriter(pipe,new UTF8Encoding(false),4096,leaveOpen:true){NewLine="\n",AutoFlush=true};
            try
            {
                while(!connectionStop.IsCancellationRequested)
                {
                    var (line,tooLarge)=await bounded.ReadLineAsync(connectionStop.Token).ConfigureAwait(false);
                    if(line is null&&!tooLarge)break;
                    if(tooLarge)
                    {
                        await WriteAsync(writer,writeLock,"{\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32600,\"message\":\"Message too large\"}}",connectionStop.Token).ConfigureAwait(false);
                        continue;
                    }
                    if(line!.Length==0)continue;
                    // Requests run concurrently so a cancellation notification can reach a long tool call.
                    pending.RemoveAll(t=>t.IsCompleted);
                    var requestLine=line;
                    pending.Add(Task.Run(async()=>
                    {
                        var reply=await server.HandleAsync(requestLine,connectionStop.Token).ConfigureAwait(false);
                        if(reply is not null)await WriteAsync(writer,writeLock,reply,connectionStop.Token).ConfigureAwait(false);
                    }));
                }
            }
            catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException){}
            finally
            {
                // Cancel in-flight tool calls when the client disconnects, then drain before disposing writer/pipe/writeLock.
                connectionStop.Cancel();
                try{await Task.WhenAll(pending).ConfigureAwait(false);}catch(Exception){}
            }
        }
        finally{await pipe.DisposeAsync().ConfigureAwait(false);}
    }

    private sealed class BoundedLineReader(StreamReader reader,int maxChars)
    {
        private readonly char[] chunk=new char[4096];
        private int offset,count;

        public async Task<(string? Line,bool TooLarge)> ReadLineAsync(CancellationToken cancellationToken)
        {
            var buffer=new StringBuilder(256);
            bool exceeded=false,sawAny=false;
            while(true)
            {
                if(offset==count)
                {
                    offset=0;
                    count=await reader.ReadAsync(chunk.AsMemory(),cancellationToken).ConfigureAwait(false);
                    if(count==0)return sawAny?(exceeded?(null,true):(buffer.ToString(),false)):(null,false);
                }
                int nl=Array.IndexOf(chunk,'\n',offset,count-offset);
                int end=nl>=0?nl:count;
                int len=end-offset;
                if(len>0||nl>=0)sawAny=true;
                if(!exceeded&&len>0)
                {
                    if(buffer.Length+len>maxChars){exceeded=true;buffer.Clear();}
                    else buffer.Append(chunk,offset,len);
                }
                if(nl>=0)
                {
                    offset=nl+1;
                    if(!exceeded&&buffer.Length>0&&buffer[^1]=='\r')buffer.Length--;
                    return exceeded?(null,true):(buffer.ToString(),false);
                }
                offset=count;
            }
        }
    }

    private static async Task WriteAsync(StreamWriter writer,SemaphoreSlim writeLock,string message,CancellationToken cancellationToken)
    {
        try
        {
            await writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try{await writer.WriteLineAsync(message.AsMemory(),cancellationToken).ConfigureAwait(false);}
            catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException){}
            finally{writeLock.Release();}
        }
        catch(Exception error) when(error is OperationCanceledException or ObjectDisposedException){}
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
