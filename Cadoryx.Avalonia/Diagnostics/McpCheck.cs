using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Cadoryx.Ava.Diagnostics;

/// <summary>
/// The self-check's "mcp" step: what an external agent (Claude Code, Codex ...) does with the published application. It starts
/// Cadoryx.Mcp.exe, the stdio bridge published with NativeAOT next to the application, as the command in the settings registers it, and
/// speaks MCP through it: refused while no window serves the pipe, then the main window's service (on a pipe of its own, never the user's,
/// and without the HTTP service) answers initialize, lists its tools and runs cad_status on the window's document; when the service stops,
/// the next request is answered with an error, and the bridge ends when its input is closed.
/// </summary>
internal static class McpCheck
{
    public static async Task<string> RunAsync()
    {
        var folder=AppContext.BaseDirectory;
        var bridge=Path.Combine(folder,"Cadoryx.Mcp.exe");
        if(!File.Exists(bridge))throw new InvalidOperationException("Cadoryx.Mcp.exe is not next to the application.");
        if(File.Exists(Path.Combine(folder,"Cadoryx.Mcp.dll")))throw new InvalidOperationException("Cadoryx.Mcp is published as a managed assembly, not with NativeAOT.");
        var notes=new List<string>();

        var collection=new ServiceCollection();
        Services.AppComposition.ConfigureServices(collection);
        var services=collection.BuildServiceProvider();
        var store=services.GetRequiredService<IApplicationSettingsStore>();
        var settings=store.Load();
        settings.General.EnableMcpServer=true;settings.General.EnableMcpHttp=false;
        store.Save(settings);
        var window=services.GetRequiredService<MainWindow>();
        var main=(MainWindowViewModel)window.DataContext!;
        var pipe="Cadoryx.Mcp.SelfCheck."+Guid.NewGuid().ToString("N");
        Process? process=null;
        try
        {
            window.OpensWithDocument=true;window.ShowActivated=false;
            window.Show();
            for(int i=0;i<800&&main.ActiveDocument is null;i++)await Task.Delay(25);
            var document=main.ActiveDocument??throw new InvalidOperationException("The main window made no document.");

            var start=new ProcessStartInfo(bridge)
            {
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true,
                StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,
            };
            start.ArgumentList.Add("--pipe");start.ArgumentList.Add(pipe);
            process=Process.Start(start)??throw new InvalidOperationException("Cadoryx.Mcp.exe did not start.");
            process.StandardInput.NewLine="\n";process.StandardInput.AutoFlush=true;
            var input=process.StandardInput;var replies=process.StandardOutput;

            // No window serves the pipe yet: the bridge answers for it.
            await input.WriteLineAsync(Initialize("1"));
            using(var refused=await ReadAsync(replies))
            {
                var error=Error(refused.RootElement,"1");
                if(!error.Contains("not running",StringComparison.Ordinal))throw new InvalidOperationException("Before the service started: "+error);
                notes.Add("refused while not served");
            }

            main.StartMcpService(pipe);
            if(main.McpPipeName!=pipe)throw new InvalidOperationException($"The main window serves the pipe {main.McpPipeName??"(none)"}, not {pipe}.");
            if(main.McpHttpUrl is not null)throw new InvalidOperationException("The HTTP service started though the settings turn it off.");

            await input.WriteLineAsync(Initialize("\"two\""));
            await input.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            await input.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/list\"}");
            await input.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"cad_status\",\"arguments\":{}}}");
            // The three replies, by their ids: the window may answer them in any order.
            var answers=new Dictionary<string,JsonDocument>();
            try
            {
                for(int i=0;i<3;i++)
                {
                    var reply=await ReadAsync(replies);
                    answers[reply.RootElement.TryGetProperty("id",out var id)?id.GetRawText():"?"+i]=reply;
                }
                JsonElement Answer(string id)=>answers.TryGetValue(id,out var reply)?reply.RootElement:
                    throw new InvalidOperationException($"No reply to {id}; the replies were to {string.Join(", ",answers.Keys)}.");
                var server=Result(Answer("\"two\""),"\"two\"").GetProperty("serverInfo").GetProperty("name").GetString();
                if(server!="cadoryx")throw new InvalidOperationException($"initialize named the server {server}.");
                var tools=Result(Answer("3"),"3").GetProperty("tools").EnumerateArray().Select(t=>t.GetProperty("name").GetString()).ToArray();
                foreach(var name in new[]{"cad_status","cad_workspace","cad_command","cad_inspect"})
                    if(!tools.Contains(name))throw new InvalidOperationException($"tools/list has no {name}: {string.Join(", ",tools)}");
                notes.Add($"{tools.Length} tools listed");
                var result=Result(Answer("4"),"4");
                if(result.GetProperty("isError").GetBoolean())throw new InvalidOperationException("cad_status failed: "+result.GetRawText());
                using var status=JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
                var root=status.RootElement;var snapshot=document.Session.Snapshot;
                if(!root.GetProperty("active").GetBoolean()||root.GetProperty("documentId").GetString()!=snapshot.Id.ToString()||
                   root.GetProperty("stateId").GetString()!=snapshot.StateId.ToString())
                    throw new InvalidOperationException("cad_status does not name the window's document: "+root.GetRawText());
                notes.Add($"cad_status named \"{root.GetProperty("name").GetString()}\" with its state and {root.GetProperty("commands").GetArrayLength()} commands");
            }
            finally{foreach(var reply in answers.Values)reply.Dispose();}

            // The window stops serving: the next request is answered with an error, not left waiting.
            await main.StopMcpServiceAsync();
            await Task.Delay(300);
            await input.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"cad_status\",\"arguments\":{}}}");
            using(var dropped=await ReadAsync(replies))notes.Add("after the service stopped: "+Error(dropped.RootElement,"5").Split('(')[0].Trim());

            input.Close();
            using(var exit=new CancellationTokenSource(TimeSpan.FromSeconds(15)))await process.WaitForExitAsync(exit.Token);
            if(process.ExitCode!=0)throw new InvalidOperationException($"Cadoryx.Mcp.exe ended with {process.ExitCode}: {await process.StandardError.ReadToEndAsync()}");
            notes.Add("the bridge ended with its input");
            return string.Join("; ",notes);
        }
        finally
        {
            if(process is {HasExited:false})process.Kill();
            process?.Dispose();
            await main.StopMcpServiceAsync();
            window.CloseAfterSmoke();
            await Task.Delay(200);
            await services.DisposeAsync();
        }
    }

    private static string Initialize(string id)=>
        $"{{\"jsonrpc\":\"2.0\",\"id\":{id},\"method\":\"initialize\",\"params\":{{\"protocolVersion\":\"2025-06-18\",\"capabilities\":{{}},\"clientInfo\":{{\"name\":\"self-check\",\"version\":\"1\"}}}}}}";
    private static async Task<JsonDocument> ReadAsync(StreamReader replies)
    {
        var line=await replies.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30))??throw new InvalidOperationException("Cadoryx.Mcp.exe closed its output.");
        return JsonDocument.Parse(line);
    }
    private static void Expect(JsonElement reply,string id)
    {
        if(!reply.TryGetProperty("id",out var actual)||actual.GetRawText()!=id)throw new InvalidOperationException($"A reply to {id} was expected: {reply.GetRawText()}");
    }
    private static JsonElement Result(JsonElement reply,string id)
    {
        Expect(reply,id);
        return reply.TryGetProperty("result",out var result)?result:throw new InvalidOperationException("An error came back: "+reply.GetRawText());
    }
    private static string Error(JsonElement reply,string id)
    {
        Expect(reply,id);
        if(!reply.TryGetProperty("error",out var error)||error.GetProperty("code").GetInt32()!=-32000)throw new InvalidOperationException("The bridge's error was expected: "+reply.GetRawText());
        return error.GetProperty("message").GetString()??"";
    }
}
