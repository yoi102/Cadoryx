using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Cadoryx.Db;

namespace Cadoryx.Agent.Codex;

internal interface ICodexAppServerTransport : IDisposable
{
    Task<string?> ReadLineAsync(CancellationToken cancellationToken);
    Task WriteLineAsync(string line, CancellationToken cancellationToken);
    string GetErrorSummary();
}

internal interface ICodexAppServerTransportFactory
{
    ICodexAppServerTransport Start(CodexAgentOptions options);
}

internal sealed class CodexAppServerTransportFactory : ICodexAppServerTransportFactory
{
    public ICodexAppServerTransport Start(CodexAgentOptions options) =>
        new ProcessCodexAppServerTransport(options);
}

internal sealed class ProcessCodexAppServerTransport : ICodexAppServerTransport
{
    private const int MaximumErrorLines = 20;

    private readonly Process _process;
    private readonly ProcessJobObject? _job;
    private readonly Task _errorPump;
    private readonly Queue<string> _errorLines = [];
    private readonly object _errorGate = new();

    public ProcessCodexAppServerTransport(CodexAgentOptions options)
    {
        var executable = ResolveExecutable(options.ExecutablePath);
        var startInfo = CreateStartInfo(executable, NormalizeServiceTier(options.ServiceTier));
        _process = Process.Start(startInfo) ??
                   throw new CadMessage("Ui.CodexStartFailed","Unable to start the Codex app-server process.").On(new InvalidOperationException("Unable to start the Codex app-server process."));
        if (OperatingSystem.IsWindows())
        {
            try
            {
                _job = new ProcessJobObject();
                _job.Assign(_process);
            }
            catch
            {
                _job?.Dispose();
                _job = null;
                try { if (!_process.HasExited) _process.Kill(entireProcessTree: true); } catch { }
                _process.Dispose();
                throw;
            }
        }
        _errorPump = PumpErrorsAsync(_process.StandardError);
    }

    public Task<string?> ReadLineAsync(CancellationToken cancellationToken) =>
        _process.StandardOutput.ReadLineAsync(cancellationToken).AsTask();

    public async Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        try
        {
            await _process.StandardInput.WriteLineAsync(
                line.AsMemory(),
                cancellationToken);
            await _process.StandardInput.FlushAsync(cancellationToken);
        }
        catch (IOException exception)
        {
            if (_process.HasExited)
                await _errorPump.WaitAsync(TimeSpan.FromSeconds(1), cancellationToken);

            var details = GetErrorSummary();
            var exitCode = _process.HasExited ? _process.ExitCode.ToString() : "running";
            var unwritable = $"Unable to write to Codex app-server (exit code: {exitCode}). " + details;
            throw new CadMessage("Ui.CodexWriteFailed", unwritable, exitCode, details).On(new InvalidOperationException(unwritable, exception));
        }
    }

    public string GetErrorSummary()
    {
        lock (_errorGate)
            return string.Join(Environment.NewLine, _errorLines);
    }

    public void Dispose()
    {
        try
        {
            try { _process.StandardInput.Close(); } catch (Exception ex) when (ex is InvalidOperationException or IOException or ObjectDisposedException) { }
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
            _errorPump.Wait(TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or IOException or ObjectDisposedException)
        {
        }
        finally
        {
            _job?.Dispose();
            _process.Dispose();
        }
    }

    private async Task PumpErrorsAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                lock (_errorGate)
                {
                    _errorLines.Enqueue(line);
                    while (_errorLines.Count > MaximumErrorLines)
                        _errorLines.Dequeue();
                }
            }
        }
        catch (ObjectDisposedException)
        {
        }
        catch (IOException)
        {
        }
    }

    internal static ProcessStartInfo CreateStartInfo(string executable, string serviceTier)
    {
        var utf8WithoutBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var useFastServiceTier = string.Equals(serviceTier, "fast", StringComparison.Ordinal);
        var startInfo = new ProcessStartInfo
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardInputEncoding = utf8WithoutBom,
            StandardOutputEncoding = utf8WithoutBom,
            StandardErrorEncoding = utf8WithoutBom
        };

        var extension = Path.GetExtension(executable);
        if (OperatingSystem.IsWindows() &&
            (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) ||
             extension.Equals(".bat", StringComparison.OrdinalIgnoreCase)))
        {
            if (executable.AsSpan().IndexOfAny("&|<>^%!\"\r\n") >= 0)
                throw new ArgumentException("Codex batch executable path contains unsafe command-shell characters.", nameof(executable));

            startInfo.FileName = Path.Combine(Environment.SystemDirectory, "cmd.exe");
            // cmd.exe does not understand the backslash-escaped quotes produced when a whole
            // batch command is placed in ArgumentList. Build its /s /c command line directly.
            var serviceTierArgument = useFastServiceTier
                ? " -c service_tier=\\\"fast\\\""
                : string.Empty;
            startInfo.Arguments =
                $"/d /s /c \"\"{executable}\"{serviceTierArgument} " +
                "app-server --listen stdio://\"";
            return startInfo;
        }

        startInfo.FileName = executable;
        if (useFastServiceTier)
        {
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add("service_tier=\"fast\"");
        }

        startInfo.ArgumentList.Add("app-server");
        startInfo.ArgumentList.Add("--listen");
        startInfo.ArgumentList.Add("stdio://");
        return startInfo;
    }

    private static string ResolveExecutable(string configuredPath)
    {
        var value = string.IsNullOrWhiteSpace(configuredPath) ? "codex" : configuredPath.Trim();
        if (Path.IsPathFullyQualified(value))
        {
            if (!File.Exists(value))
                throw new CadMessage("Ui.CodexExecutableMissing",$"Codex executable was not found: {value}",value).On(new FileNotFoundException($"Codex executable was not found: {value}", value));
            return value;
        }

        var path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        var extensions = OperatingSystem.IsWindows()
            ? new[] { ".exe", ".cmd", ".bat", string.Empty }
            : new[] { string.Empty };
        foreach (var rawDirectory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = rawDirectory.Trim().Trim('"');
            if (directory.Length == 0) continue;
            foreach (var extension in extensions)
            {
                string candidate;
                try { candidate = Path.Combine(directory, value + extension); }
                catch (ArgumentException) { continue; }
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
        }

        throw new CadMessage("Ui.CodexExecutableNotFound", $"Codex executable '{value}' was not found. Install Codex CLI or set its executable path.", value)
            .On(new FileNotFoundException($"Codex executable '{value}' was not found. Install Codex CLI or set its executable path."));
    }

    private static string NormalizeServiceTier(string value) =>
        string.Equals(value, "fast", StringComparison.OrdinalIgnoreCase) ? "fast" : "default";
}
