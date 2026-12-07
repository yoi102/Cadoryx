using System.Net.Sockets;
using Cadoryx.Agent.Mcp;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.ViewModels;

/// <summary>
/// External agents (Claude Code, Claude Desktop, Codex ...) reach the open documents through MCP, over two transports:
/// stdio, where the Cadoryx.Mcp bridge forwards to a current-user-only named pipe served here, and Streamable HTTP on
/// 127.0.0.1 with a bearer token. Both run the AI assistant's CAD tools, with the same document/state checks, on the
/// UI thread. Application settings > General turns the service (and HTTP separately) on or off.
/// </summary>
public partial class MainWindowViewModel
{
    internal const string McpInstructions=
        "Cadoryx is a parametric 3D CAD application; these tools act on the documents open in the user's Cadoryx window, " +
        "and every edit is undoable there. Call cad_status (or cad_workspace) first: edits need the exact documentId and stateId " +
        "it returns, and a stale stateId is refused, so inspect again after each change. Lengths are millimetres, angles radians. " +
        "Report an edit as done only when its tool receipt says success.";
    private McpPipeHost? mcpPipe;
    private McpHttpHost? mcpHttp;
    private (int Port,string Token)? mcpHttpConfig;
    private CadAgentToolset? mcpTools;
    private bool mcpServiceAllowed;
    private string? mcpPipeName;

    /// <summary>The pipe while the stdio service runs; null when it is off or another Cadoryx window already serves it.</summary>
    public string? McpPipeName=>mcpPipe?.PipeName;
    /// <summary>The HTTP endpoint while it runs.</summary>
    public string? McpHttpUrl=>mcpHttp?.Url;

    /// <summary>
    /// Starts serving MCP as the settings allow. Call on the UI thread once the window is set up. <paramref name="pipeName"/> names the pipe
    /// instead of the user's own (<see cref="McpPipeHost.DefaultPipeName"/>), for a check that must not reach a Cadoryx window the user runs.
    /// </summary>
    public void StartMcpService(string? pipeName=null){mcpServiceAllowed=true;mcpPipeName=pipeName;UpdateMcpService();}

    public async Task StopMcpServiceAsync()
    {
        mcpServiceAllowed=false;
        var pipe=mcpPipe;var http=mcpHttp;
        mcpPipe=null;mcpHttp=null;mcpHttpConfig=null;
        OnPropertyChanged(nameof(McpPipeName));OnPropertyChanged(nameof(McpHttpUrl));
        if(pipe is not null)await pipe.DisposeAsync().ConfigureAwait(false);
        if(http is not null)await http.DisposeAsync().ConfigureAwait(false);
    }

    private McpToolServer CreateMcpServer()
    {
        var version=typeof(MainWindowViewModel).Assembly.GetName().Version?.ToString()??"0";
        return new McpToolServer(mcpTools!,()=>CadAgentToolset.AllDefinitions,"cadoryx",version,McpInstructions);
    }

    private void UpdateMcpService()
    {
        if(!mcpServiceAllowed)return;
        var general=_applicationSettings.General;
        if(general.EnableMcpServer&&mcpTools is null)
        {
            InitializeWorkspaceTools();
            // Created here, on the UI thread, so tool calls arriving on pipe and socket threads are posted back to it.
            mcpTools=AiAssistant.CreateExternalToolset();
        }

        if(general.EnableMcpServer&&mcpPipe is null)
        {
            var host=new McpPipeHost(CreateMcpServer,mcpPipeName);
            try{host.Start();mcpPipe=host;log.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.McpPipeStartedFormat,host.PipeName),CadMessageLevel.Information,"Mcp");}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {
                _=host.DisposeAsync().AsTask();
                log.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.McpPipeBusyFormat,CadMessageText.Of(ex)),CadMessageLevel.Warning,"Mcp");
            }
        }
        else if(!general.EnableMcpServer&&mcpPipe is {} pipe)
        {
            mcpPipe=null;_=pipe.DisposeAsync().AsTask();
            log.Add(Strings.McpPipeStopped,CadMessageLevel.Information,"Mcp");
        }

        (int,string)? wantedHttp=general.EnableMcpServer&&general.EnableMcpHttp?(general.McpHttpPort,general.McpHttpToken):null;
        if(wantedHttp!=mcpHttpConfig)
        {
            if(mcpHttp is {} old)
            {
                mcpHttp=null;_=old.DisposeAsync().AsTask();
                log.Add(Strings.McpHttpStopped,CadMessageLevel.Information,"Mcp");
            }
            mcpHttpConfig=wantedHttp;
            if(wantedHttp is (var port,var token))
            {
                PersistGeneratedMcpToken();
                var host=new McpHttpHost(CreateMcpServer(),port,token);
                try{host.Start();mcpHttp=host;log.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.McpHttpStartedFormat,host.Url),CadMessageLevel.Information,"Mcp");}
                catch(SocketException ex)
                {
                    _=host.DisposeAsync().AsTask();
                    log.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.McpHttpPortBusyFormat,port,CadMessageText.Of(ex)),
                        CadMessageLevel.Warning,"Mcp");
                }
            }
        }
        OnPropertyChanged(nameof(McpPipeName));OnPropertyChanged(nameof(McpHttpUrl));
    }

    // Normalize generates a token for settings that have none; save it so registered clients keep working after a restart.
    private void PersistGeneratedMcpToken()
    {
        try
        {
            if(_applicationSettingsStore.Load().General.McpHttpToken!=_applicationSettings.General.McpHttpToken)
                _applicationSettingsStore.Save(_applicationSettings);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {log.Add(string.Format(System.Globalization.CultureInfo.CurrentCulture,Strings.McpTokenNotSavedFormat,CadMessageText.Of(ex)),CadMessageLevel.Warning,"Mcp");}
    }
}
