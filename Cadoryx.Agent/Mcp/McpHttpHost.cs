using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Cadoryx.Agent.Mcp;

/// <summary>
/// Serves an <see cref="McpToolServer"/> over the MCP Streamable HTTP transport at <c>http://127.0.0.1:&lt;port&gt;/mcp</c>.
/// Only the loopback interface is bound; every request needs <c>Authorization: Bearer &lt;token&gt;</c>, and a browser
/// <c>Origin</c> other than localhost is refused (DNS-rebinding protection the MCP specification asks for).
/// POST carries one JSON-RPC message or batch and is answered with <c>application/json</c> (202 when nothing is answered);
/// the server opens no server-to-client stream, so GET is 405. A minimal HTTP/1.1 implementation on a socket keeps this
/// free of http.sys URL reservations (no administrator rights) and of an ASP.NET Core dependency.
/// </summary>
public sealed class McpHttpHost : IAsyncDisposable
{
    public const string Path="/mcp";
    private const int MaxHeaderBytes=64*1024,MaxBodyBytes=16*1024*1024;
    private readonly McpToolServer server;
    private readonly byte[] token;
    private readonly TcpListener listener;
    private readonly CancellationTokenSource stopping=new();
    private readonly List<Task> connections=[];
    private readonly Lock gate=new();
    private Task? accepting;

    public McpHttpHost(McpToolServer server,int port,string bearerToken)
    {
        this.server=server??throw new ArgumentNullException(nameof(server));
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
                lock(gate){connections.RemoveAll(t=>t.IsCompleted);connections.Add(ServeAsync(client));}
            }
        }
        catch(Exception error) when(error is OperationCanceledException or ObjectDisposedException or SocketException){}
    }

    private async Task ServeAsync(TcpClient client)
    {
        using(client)
        {
            try
            {
                var stream=client.GetStream();
                // Keep-alive: serve requests on this connection until the client closes it or asks to.
                while(!stopping.IsCancellationRequested)
                {
                    var request=await HttpRequest.ReadAsync(stream,stopping.Token).ConfigureAwait(false);
                    if(request is null)return;
                    var (status,body,extra)=await RespondAsync(request).ConfigureAwait(false);
                    bool close=request.WantsClose;
                    await WriteAsync(stream,status,body,extra,close).ConfigureAwait(false);
                    if(close)return;
                }
            }
            catch(HttpFormatException error)
            {
                try{await WriteAsync(client.GetStream(),error.Status,null,null,true).ConfigureAwait(false);}catch(Exception){}
            }
            catch(Exception error) when(error is OperationCanceledException or IOException or ObjectDisposedException or SocketException){}
        }
    }

    private async Task<(int Status,string? Body,string? Extra)> RespondAsync(HttpRequest request)
    {
        if(!string.Equals(request.Target.Split('?')[0],Path,StringComparison.Ordinal))return(404,null,null);
        if(request.Header("origin") is {} origin&&!IsLocalOrigin(origin))return(403,null,null);
        if(!Authorized(request.Header("authorization")))return(401,null,"WWW-Authenticate: Bearer realm=\"cadoryx\"\r\n");
        if(request.Header("mcp-protocol-version") is {} version&&!McpToolServer.SupportedProtocolVersions.Contains(version))return(400,null,null);
        switch(request.Method)
        {
            case "POST":
                if(request.Body is not {} body)return(411,null,null);
                if(request.Header("content-type") is not {} type||!type.StartsWith("application/json",StringComparison.OrdinalIgnoreCase))return(415,null,null);
                var reply=await server.HandleAsync(Encoding.UTF8.GetString(body),stopping.Token).ConfigureAwait(false);
                return reply is null?(202,null,null):(200,reply,null);
            case "DELETE":return(200,null,null);
            default:return(405,null,"Allow: POST, DELETE\r\n");
        }
    }

    private bool Authorized(string? header)
    {
        const string scheme="Bearer ";
        if(header is null||!header.StartsWith(scheme,StringComparison.OrdinalIgnoreCase))return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header[scheme.Length..].Trim()),token);
    }

    private static bool IsLocalOrigin(string origin)=>
        Uri.TryCreate(origin,UriKind.Absolute,out var uri)&&(uri.IsLoopback||uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase));

    private static async Task WriteAsync(NetworkStream stream,int status,string? body,string? extra,bool close)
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
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString())).ConfigureAwait(false);
        if(payload.Length>0)await stream.WriteAsync(payload).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
    }

    private static string Reason(int status)=>status switch
    {
        200=>"OK",202=>"Accepted",400=>"Bad Request",401=>"Unauthorized",403=>"Forbidden",404=>"Not Found",405=>"Method Not Allowed",
        411=>"Length Required",413=>"Payload Too Large",415=>"Unsupported Media Type",431=>"Request Header Fields Too Large",_=>"Error"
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
    }

    private sealed class HttpFormatException(int status):Exception("Malformed HTTP request."){public int Status {get;}=status;}

    private sealed class HttpRequest
    {
        public required string Method {get;init;}
        public required string Target {get;init;}
        public required Dictionary<string,string> Headers {get;init;}
        public byte[]? Body {get;init;}
        public bool WantsClose {get;init;}
        public string? Header(string name)=>Headers.TryGetValue(name,out var value)?value:null;

        /// <summary>Reads one request; null when the client closed the connection before sending one.</summary>
        public static async Task<HttpRequest?> ReadAsync(NetworkStream stream,CancellationToken cancellationToken)
        {
            var head=new List<byte>(1024);var one=new byte[1];
            while(true)
            {
                int read=await stream.ReadAsync(one,cancellationToken).ConfigureAwait(false);
                if(read==0){if(head.Count==0)return null;throw new HttpFormatException(400);}
                head.Add(one[0]);
                if(head.Count>MaxHeaderBytes)throw new HttpFormatException(431);
                int n=head.Count;
                if(n>=4&&head[n-4]=='\r'&&head[n-3]=='\n'&&head[n-2]=='\r'&&head[n-1]=='\n')break;
                if(n==2&&head[0]=='\r'&&head[1]=='\n')head.Clear(); // tolerate a blank line between requests
            }
            var lines=Encoding.ASCII.GetString(head.ToArray()).Split("\r\n");
            var start=lines[0].Split(' ');
            if(start.Length!=3||!start[2].StartsWith("HTTP/1.",StringComparison.Ordinal))throw new HttpFormatException(400);
            var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var line in lines.Skip(1).Where(l=>l.Length>0))
            {
                int colon=line.IndexOf(':');
                if(colon<=0)throw new HttpFormatException(400);
                var name=line[..colon].Trim();var value=line[(colon+1)..].Trim();
                headers[name]=headers.TryGetValue(name,out var existing)?existing+", "+value:value;
            }
            if(headers.ContainsKey("transfer-encoding"))throw new HttpFormatException(411); // chunked bodies are not accepted
            byte[]? body=null;
            if(headers.TryGetValue("content-length",out var lengthText))
            {
                if(!int.TryParse(lengthText,out var length)||length<0)throw new HttpFormatException(400);
                if(length>MaxBodyBytes)throw new HttpFormatException(413);
                body=new byte[length];
                await stream.ReadExactlyAsync(body,cancellationToken).ConfigureAwait(false);
            }
            bool close=headers.TryGetValue("connection",out var connection)&&connection.Contains("close",StringComparison.OrdinalIgnoreCase)||
                start[2]=="HTTP/1.0"&&!(connection?.Contains("keep-alive",StringComparison.OrdinalIgnoreCase)??false);
            return new HttpRequest{Method=start[0],Target=start[1],Headers=headers,Body=body,WantsClose=close};
        }
    }
}
