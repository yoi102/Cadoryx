using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Cadoryx.Agent.Mcp;

/// <summary>
/// Serves <see cref="McpToolServer"/> instances over the MCP Streamable HTTP transport at <c>http://127.0.0.1:&lt;port&gt;/mcp</c>.
/// Only the loopback interface is bound; every request needs a valid local <c>Host</c> header, <c>Authorization: Bearer &lt;token&gt;</c>,
/// and any browser <c>Origin</c> must use http/https on localhost/loopback (DNS-rebinding protection).
/// POST carries one JSON-RPC message or batch and is answered with <c>application/json</c> (202 when nothing is answered);
/// the server opens no server-to-client stream, so GET is 405. An <c>initialize</c> request opens a session (<c>Mcp-Session-Id</c>)
/// with its own <see cref="McpToolServer"/>; later requests carrying that header reach the same server on any connection, which is
/// how a <c>notifications/cancelled</c> sent while a call keeps its own connection busy reaches that call. Requests without a session
/// share one server. DELETE ends a session. A minimal HTTP/1.1 implementation on a socket keeps this
/// free of http.sys URL reservations (no administrator rights) and of an ASP.NET Core dependency.
/// </summary>
public sealed class McpHttpHost : IAsyncDisposable
{
    public const string Path="/mcp";
    private const int MaxHeaderBytes=64*1024,MaxBodyBytes=16*1024*1024,MaxConcurrentConnections=32;
    private static readonly TimeSpan RequestReadTimeout=TimeSpan.FromSeconds(30),ResponseWriteTimeout=TimeSpan.FromSeconds(30);
    private readonly Func<McpToolServer> createServer;
    private readonly byte[] token;
    private readonly TcpListener listener;
    private readonly SemaphoreSlim connectionSlots=new(MaxConcurrentConnections,MaxConcurrentConnections);
    private readonly CancellationTokenSource stopping=new();
    private readonly List<Task> connections=[];
    private readonly Lock gate=new();
    private const string SessionHeader="mcp-session-id";
    private const int MaxSessions=64;
    private readonly ConcurrentDictionary<string,McpToolServer> sessions=new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> sessionOrder=new();
    private McpToolServer? shared;
    private Task? accepting;

    public McpHttpHost(McpToolServer server,int port,string bearerToken)
        : this(()=>server??throw new ArgumentNullException(nameof(server)),port,bearerToken)
    {
        ArgumentNullException.ThrowIfNull(server);
    }

    public McpHttpHost(Func<McpToolServer> createServer,int port,string bearerToken)
    {
        this.createServer=createServer??throw new ArgumentNullException(nameof(createServer));
        if(string.IsNullOrWhiteSpace(bearerToken))throw new ArgumentException("An access token is required.",nameof(bearerToken));
        token=Encoding.UTF8.GetBytes(bearerToken);
        listener=new TcpListener(IPAddress.Loopback,port);
    }

    /// <summary>The bound port (useful when started on port 0).</summary>
    public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
    public string Url=>$"http://127.0.0.1:{Port}{Path}";

    /// <summary>Binds the port; throws <see cref="SocketException"/> when it is in use.</summary>
    public void Start()
    {
        if(accepting is not null)throw new InvalidOperationException("The MCP HTTP host is already started.");
        listener.Server.ExclusiveAddressUse=true;
        listener.Start();
        accepting=Task.Run(AcceptAsync);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while(true)
            {
                var client=await listener.AcceptTcpClientAsync(stopping.Token).ConfigureAwait(false);
                if(!connectionSlots.Wait(0))
                {
                    _ = RejectBusyAsync(client);
                    continue;
                }
                lock(gate){connections.RemoveAll(t=>t.IsCompleted);connections.Add(ServeAsync(client));}
            }
        }
        catch(Exception error) when(error is OperationCanceledException or ObjectDisposedException or SocketException){}
    }

    private async Task RejectBusyAsync(TcpClient client)
    {
        using(client)
        {
            try
            {
                using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await WriteAsync(client.GetStream(),503,null,null,true,timeout.Token).ConfigureAwait(false);
            }
            catch(Exception){}
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            using(client)
            {
                try
                {
                    var stream=client.GetStream();
                    var reader=new BufferedHttpReader(stream);
                    // Keep-alive: serve requests on this connection until the client closes it or asks to.
                    while(!stopping.IsCancellationRequested)
                    {
                        using var readTimeout=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                        readTimeout.CancelAfter(RequestReadTimeout);
                        var request=await reader.ReadRequestAsync(readTimeout.Token).ConfigureAwait(false);
                        if(request is null)return;
                        var (status,body,extra)=await RespondAsync(request).ConfigureAwait(false);
                        bool close=request.WantsClose;
                        using var writeTimeout=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                        writeTimeout.CancelAfter(ResponseWriteTimeout);
                        await WriteAsync(stream,status,body,extra,close,writeTimeout.Token).ConfigureAwait(false);
                        if(close)return;
                    }
                }
                catch(HttpFormatException error)
                {
                    try
                    {
                        using var writeTimeout=CancellationTokenSource.CreateLinkedTokenSource(stopping.Token);
                        writeTimeout.CancelAfter(TimeSpan.FromSeconds(5));
                        await WriteAsync(client.GetStream(),error.Status,null,null,true,writeTimeout.Token).ConfigureAwait(false);
                    }
                    catch(Exception){}
                }
                catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException or SocketException){}
            }
        }
        finally{connectionSlots.Release();}
    }

    private async Task<(int Status,string? Body,string? Extra)> RespondAsync(HttpRequest request)
    {
        if(request.Header("host") is not {} host||host.Length==0)return(400,null,null);
        if(!IsAllowedHost(host))return(403,null,null);
        if(!string.Equals(request.Target.Split('?')[0],Path,StringComparison.Ordinal))return(404,null,null);
        if(request.Header("origin") is {} origin&&!IsLocalOrigin(origin))return(403,null,null);
        if(!Authorized(request.Header("authorization")))return(401,null,"WWW-Authenticate: Bearer realm=\"cadoryx\"\r\n");
        if(request.Header("mcp-protocol-version") is {} version&&!McpToolServer.SupportedProtocolVersions.Contains(version))return(400,null,null);
        switch(request.Method)
        {
            case "POST":
                if(request.Body is not {} body)return(411,null,null);
                if(!IsJsonContentType(request.Header("content-type")))return(415,null,null);
                var message=Encoding.UTF8.GetString(body);
                McpToolServer server;string? issued=null;
                if(request.Header(SessionHeader) is {} session)
                {
                    // An unknown or ended session is answered 404, which tells the client to initialize again.
                    if(!sessions.TryGetValue(session,out server!))return(404,null,null);
                }
                else if(McpToolServer.IsInitializeRequest(message))(issued,server)=OpenSession();
                else server=Shared();
                var reply=await server.HandleAsync(message,stopping.Token).ConfigureAwait(false);
                var sessionHeader=issued is null?null:$"Mcp-Session-Id: {issued}\r\n";
                return reply is null?(202,null,sessionHeader):(200,reply,sessionHeader);
            case "DELETE":
                if(request.Header(SessionHeader) is {} ended&&!sessions.TryRemove(ended,out _))return(404,null,null);
                return(200,null,null);
            default:return(405,null,"Allow: POST, DELETE\r\n");
        }
    }

    /// <summary>A new session with its own server, so a client's request ids (and their cancellation) are its own.</summary>
    private (string Id,McpToolServer Server) OpenSession()
    {
        var id=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));var server=createServer();
        sessions[id]=server;sessionOrder.Enqueue(id);
        // The oldest sessions are forgotten first; their clients are answered 404 and initialize again.
        while(sessions.Count>MaxSessions&&sessionOrder.TryDequeue(out var oldest))sessions.TryRemove(oldest,out _);
        return(id,server);
    }

    /// <summary>The server for clients that keep no session: one for the host, so a cancellation sent on another connection reaches its call.</summary>
    private McpToolServer Shared()
    {
        lock(gate)return shared??=createServer();
    }

    private bool IsAllowedHost(string host)
    {
        int port=Port;
        return host.Equals($"127.0.0.1:{port}",StringComparison.OrdinalIgnoreCase)||
               host.Equals($"localhost:{port}",StringComparison.OrdinalIgnoreCase)||
               host.Equals($"[::1]:{port}",StringComparison.OrdinalIgnoreCase)||
               (port==80&&(host.Equals("127.0.0.1",StringComparison.OrdinalIgnoreCase)||host.Equals("localhost",StringComparison.OrdinalIgnoreCase)));
    }

    private static bool IsJsonContentType(string? header)
    {
        if(string.IsNullOrWhiteSpace(header))return false;
        var trimmed=header.AsSpan().Trim();
        int semi=trimmed.IndexOf(';');
        var mediaType=semi>=0?trimmed[..semi].Trim():trimmed;
        return mediaType.Equals("application/json",StringComparison.OrdinalIgnoreCase);
    }

    private bool Authorized(string? header)
    {
        const string scheme="Bearer ";
        if(header is null||!header.StartsWith(scheme,StringComparison.OrdinalIgnoreCase))return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[scheme.Length..].Trim()),token);
    }

    private static bool IsLocalOrigin(string origin)=>
        Uri.TryCreate(origin,UriKind.Absolute,out var uri)&&
        (uri.Scheme.Equals("http",StringComparison.OrdinalIgnoreCase)||uri.Scheme.Equals("https",StringComparison.OrdinalIgnoreCase))&&
        (uri.IsLoopback||uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase));

    private static async Task WriteAsync(NetworkStream stream,int status,string? body,string? extra,bool close,CancellationToken cancellationToken)
    {
        var payload=body is null?[]:Encoding.UTF8.GetBytes(body);
        var head=new StringBuilder();
        head.Append("HTTP/1.1 ").Append(status).Append(' ').Append(Reason(status)).Append("\r\n");
        if(body is not null)head.Append("Content-Type: application/json; charset=utf-8\r\n");
        head.Append("Content-Length: ").Append(payload.Length).Append("\r\n");
        head.Append("Cache-Control: no-store\r\n");
        if(extra is not null)head.Append(extra);
        if(close)head.Append("Connection: close\r\n");
        head.Append("\r\n");
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()),cancellationToken).ConfigureAwait(false);
        if(payload.Length>0)await stream.WriteAsync(payload,cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string Reason(int status)=>status switch
    {
        200=>"OK",202=>"Accepted",400=>"Bad Request",401=>"Unauthorized",403=>"Forbidden",404=>"Not Found",405=>"Method Not Allowed",
        411=>"Length Required",413=>"Payload Too Large",415=>"Unsupported Media Type",431=>"Request Header Fields Too Large",
        503=>"Service Unavailable",_=>"Error"
    };

    public async ValueTask DisposeAsync()
    {
        stopping.Cancel();
        listener.Stop();
        Task[] all;
        lock(gate)all=[..connections,..(accepting is null?Array.Empty<Task>():[accepting])];
        try{await Task.WhenAll(all).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);}
        catch(Exception){}
        stopping.Dispose();
        connectionSlots.Dispose();
    }

    private sealed class HttpFormatException(int status):Exception("Malformed HTTP request."){public int Status {get;}=status;}

    private sealed class BufferedHttpReader(NetworkStream stream)
    {
        private readonly byte[] buffer=new byte[4096];
        private int offset,count;

        private async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
        {
            offset=0;
            count=await stream.ReadAsync(buffer,cancellationToken).ConfigureAwait(false);
            return count>0;
        }

        private async Task ReadExactAsync(byte[] destination,CancellationToken cancellationToken)
        {
            int written=0;
            while(written<destination.Length)
            {
                if(offset==count&&!await FillAsync(cancellationToken).ConfigureAwait(false))
                    throw new HttpFormatException(400);
                int copy=Math.Min(destination.Length-written,count-offset);
                Buffer.BlockCopy(buffer,offset,destination,written,copy);
                offset+=copy;written+=copy;
            }
        }

        public async Task<HttpRequest?> ReadRequestAsync(CancellationToken cancellationToken)
        {
            var head=new List<byte>(1024);
            while(true)
            {
                if(offset==count&&!await FillAsync(cancellationToken).ConfigureAwait(false))
                {
                    if(head.Count==0)return null;
                    throw new HttpFormatException(400);
                }
                while(offset<count)
                {
                    head.Add(buffer[offset++]);
                    if(head.Count>MaxHeaderBytes)throw new HttpFormatException(431);
                    int n=head.Count;
                    if(n>=4&&head[n-4]=='\r'&&head[n-3]=='\n'&&head[n-2]=='\r'&&head[n-1]=='\n')goto HeadersDone;
                    if(n==2&&head[0]=='\r'&&head[1]=='\n')head.Clear(); // tolerate a blank line between requests
                }
            }
            HeadersDone:
            var lines=Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
            var start=lines[0].Split(' ');
            if(start.Length!=3||!start[2].StartsWith("HTTP/1.",StringComparison.Ordinal))throw new HttpFormatException(400);
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var line in lines.Skip(1).Where(l=>l.Length>0))
            {
                int colon=line.IndexOf(':');
                if(colon<=0)throw new HttpFormatException(400);
                var name=line[..colon].Trim();var value=line[(colon+1)..].Trim();
                if(name.Equals("host",StringComparison.OrdinalIgnoreCase)&&headers.ContainsKey("host"))throw new HttpFormatException(400);
                if(name.Equals("content-length",StringComparison.OrdinalIgnoreCase)&&headers.ContainsKey("content-length"))throw new HttpFormatException(400);
                headers[name]=headers.TryGetValue(name,out var existing)?existing+", "+value:value;
            }
            if(headers.ContainsKey("transfer-encoding"))throw new HttpFormatException(411); // chunked bodies are not accepted
            byte[]? body=null;
            if(headers.TryGetValue("content-length",out var lengthText))
            {
                if(!int.TryParse(lengthText,NumberStyles.None,CultureInfo.InvariantCulture,out var length)||length<0)throw new HttpFormatException(400);
                if(length>MaxBodyBytes)throw new HttpFormatException(413);
                body=new byte[length];
                await ReadExactAsync(body,cancellationToken).ConfigureAwait(false);
            }
            bool close=headers.TryGetValue("connection",out var connection)&&connection.Contains("close",StringComparison.OrdinalIgnoreCase)||
                start[2]=="HTTP/1.0"&&!(connection?.Contains("keep-alive",StringComparison.OrdinalIgnoreCase)??false);
            return new HttpRequest{Method=start[0],Target=start[1],Headers=headers,Body=body,WantsClose=close};
        }
    }

    private sealed class HttpRequest
    {
        public required string Method {get;init;}
        public required string Target {get;init;}
        public required Dictionary<string,string> Headers {get;init;}
        public byte[]? Body {get;init;}
        public bool WantsClose {get;init;}
        public string? Header(string name)=>Headers.TryGetValue(name,out var value)?value:null;
    }
}
