using System.Collections.Immutable;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Occt.Workers;

/// <summary>
/// Native exchange parsing (STEP/IGES/STL) is uninterruptible in-process. Runs parsing inside an owned
/// worker process attached to a kill-on-close Job Object, with a scrubbed environment, bounded output
/// reads, and a hard timeout budget. Shared by both the WPF and Avalonia interfaces (NativeAOT-safe).
/// </summary>
public sealed class IsolatedExchangeImporter : IExchangeImportService
{
    public static readonly string WorkRoot = Path.Combine(Path.GetTempPath(), "Cadoryx", "ImportJobs");
    private const long MaxDiagnosticsBytes = 16L * 1024 * 1024;
    private const long MaxMetadataBytes = 64L * 1024;

    private readonly IDocumentStorage storage;
    private readonly string executable;
    private readonly TimeSpan budget;

    public event Action<Process, string>? WorkerStarted;
    public event Action<ImportPipelineTiming>? ImportTimed;

    public IsolatedExchangeImporter(IDocumentStorage storage, string executable, TimeSpan? budget = null)
    {
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.executable = Path.GetFullPath(executable);
        this.budget = budget ?? TimeSpan.FromMinutes(15);
        if (this.budget < TimeSpan.FromSeconds(5) || this.budget > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(budget));
    }

    public async Task<LoadedDocument> ImportAsync(string path, IAssetStore assets, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = Path.GetFullPath(path);
        var directory = Path.Combine(WorkRoot, "import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var process = new Process();
        ProcessJobObject? job = null;
        bool started = false, assigned = false;
        Task drain = Task.CompletedTask;
        var elapsed = Stopwatch.StartNew();
        try
        {
            job = new ProcessJobObject();
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = directory,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("--import-worker");
            start.ArgumentList.Add(source);
            start.ArgumentList.Add(directory);
            start.Environment["PATH"] = Environment.GetFolderPath(Environment.SpecialFolder.System) + ";" +
                                        Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (string name in start.Environment.Keys
                .Where(k => k.StartsWith("CSF_", StringComparison.OrdinalIgnoreCase) ||
                            k.StartsWith("OCCT", StringComparison.OrdinalIgnoreCase) ||
                            k.Equals("CASROOT", StringComparison.OrdinalIgnoreCase))
                .ToArray())
            {
                start.Environment.Remove(name);
            }
            process.StartInfo = start;
            cancellationToken.ThrowIfCancellationRequested();
            if (!process.Start())
                throw new CadMessage("Ui.ExchangeReaderStartFailed", "Could not start exchange reader.")
                    .On(new IOException("Could not start exchange reader."));
            started = true;
            double launchMs = elapsed.Elapsed.TotalMilliseconds;
            job.Assign(process);
            assigned = true;
            var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
            var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
            drain = Task.WhenAll(stdout, stderr);
            WorkerStarted?.Invoke(process, directory);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(budget);
            try
            {
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new CadMessage("Ui.ExchangeReaderExited", $"Exchange reader timed out after {budget.TotalSeconds:0} seconds.", -1)
                    .On(new IOException($"Exchange reader timed out after {budget.TotalSeconds:0} seconds."));
            }
            await drain.ConfigureAwait(false);
            double workerExitMs = elapsed.Elapsed.TotalMilliseconds;
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                var error = Path.Combine(directory, "error.txt");
                throw File.Exists(error)
                    ? new IOException(await ReadBoundedTextAsync(error, MaxMetadataBytes, cancellationToken).ConfigureAwait(false))
                    : new CadMessage("Ui.ExchangeReaderExited", $"Exchange reader exited ({process.ExitCode}).", process.ExitCode)
                        .On(new IOException($"Exchange reader exited ({process.ExitCode})."));
            }
            var diagnosticsText = await ReadBoundedTextAsync(Path.Combine(directory, "diagnostics.json"), MaxDiagnosticsBytes, cancellationToken).ConfigureAwait(false);
            var diagnostics = JsonSerializer.Deserialize(diagnosticsText, KernelOcctJson.Default.TypeInfo<ImmutableArray<CadDiagnostic>>());
            using var loaded = await storage.LoadAsync(Path.Combine(directory, "result.cadoryx"), assets, cancellationToken).ConfigureAwait(false);
            double parentLoadMs = elapsed.Elapsed.TotalMilliseconds - workerExitMs;
            var leases = new List<IAssetLease>();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var id in loaded.Snapshot.ReferencedAssets()) leases.Add(assets.Acquire(id));
                var result = new LoadedDocument(loaded.Snapshot, leases, loaded.Diagnostics.AddRange(diagnostics));
                if (ImportTimed is not null)
                {
                    var timingText = await ReadBoundedTextAsync(Path.Combine(directory, "timing.json"), MaxMetadataBytes, cancellationToken).ConfigureAwait(false);
                    var workerTiming = JsonSerializer.Deserialize(timingText, KernelOcctJson.Default.TypeInfo<ImportWorkerTiming>());
                    ImportTimed(new(launchMs, workerExitMs, parentLoadMs, elapsed.Elapsed.TotalMilliseconds,
                        new FileInfo(Path.Combine(directory, "result.cadoryx")).Length, workerTiming));
                }
                leases.Clear();
                return result;
            }
            finally { foreach (var lease in leases) lease.Dispose(); }
        }
        finally
        {
            // Closing the job kills its reader even inside native ReadFile; never kill the CAD process.
            job?.Dispose();
            if (started)
            {
                try { if (!assigned && !process.HasExited) process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (Win32Exception) { }
                try
                {
                    using var exitWait = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await process.WaitForExitAsync(exitWait.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                try { await drain.ConfigureAwait(false); }
                catch (Exception) { }
            }
            Cleanup(directory);
        }
    }

    public static async Task<int> RunWorkerAsync(string source, string directory, IDocumentStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        // No WPF/Avalonia application, recovery loop, or user settings are initialized in this mode.
        try
        {
            directory = Path.GetFullPath(directory);
            RequireDirectory(directory);
            // Isolate native scratch files only after validating against the inherited temporary root.
            Environment.SetEnvironmentVariable("TEMP", directory);
            Environment.SetEnvironmentVariable("TMP", directory);
            var elapsed = Stopwatch.StartNew();
            var assets = new MemoryAssetStore();
            var kernel = new OcctGeometryKernel();
            await File.WriteAllTextAsync(Path.Combine(directory, "reader.started"), Environment.ProcessId.ToString());
            using var loaded = await kernel.ImportAsync(source, assets);
            double importMs = elapsed.Elapsed.TotalMilliseconds;
            await storage.SaveAsync(loaded.Snapshot, assets, Path.Combine(directory, "result.cadoryx"));
            double saveMs = elapsed.Elapsed.TotalMilliseconds - importMs;
            await File.WriteAllTextAsync(Path.Combine(directory, "diagnostics.json"),
                JsonSerializer.Serialize(loaded.Diagnostics, KernelOcctJson.Default.TypeInfo<ImmutableArray<CadDiagnostic>>()));
            await File.WriteAllTextAsync(Path.Combine(directory, "timing.json"),
                JsonSerializer.Serialize(new ImportWorkerTiming(importMs, saveMs, elapsed.Elapsed.TotalMilliseconds),
                    KernelOcctJson.Default.TypeInfo<ImportWorkerTiming>()));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                var full = Path.GetFullPath(directory);
                if (IsOwnedDirectory(full))
                    await File.WriteAllTextAsync(Path.Combine(full, "error.txt"), ex.Message[..Math.Min(ex.Message.Length, 8192)]);
            }
            catch (Exception) { }
            return 1;
        }
    }

    private static bool IsOwnedDirectory(string full)
    {
        var root = Path.GetFullPath(WorkRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var name = Path.GetFileName(full);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
               string.Equals(Path.GetDirectoryName(full), Path.GetFullPath(WorkRoot), StringComparison.OrdinalIgnoreCase) &&
               name.StartsWith("import-", StringComparison.Ordinal) &&
               Guid.TryParseExact(name["import-".Length..], "N", out _);
    }

    private static void RequireDirectory(string full)
    {
        if (!IsOwnedDirectory(full))
            throw new InvalidDataException("Import worker job must stay in its owned temporary directory.");
    }

    private static async Task<string> ReadBoundedTextAsync(string path, long limit, CancellationToken token)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > limit)
            throw new InvalidDataException($"Import worker file '{Path.GetFileName(path)}' is missing or exceeds its size budget.");
        return await File.ReadAllTextAsync(path, token).ConfigureAwait(false);
    }

    private static void Cleanup(string directory)
    {
        var full = Path.GetFullPath(directory);
        if (!IsOwnedDirectory(full)) return;
        try
        {
            // This private job directory also owns TEMP for the worker's native intermediate files.
            // Reject links rather than following them during recursive cleanup.
            var pending = new Stack<string>();
            pending.Push(full);
            while (pending.Count > 0)
            {
                var folder = pending.Pop();
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
                foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.ReparsePoint) != 0) return;
                    if ((attributes & FileAttributes.Directory) != 0) pending.Push(entry);
                }
            }
            Directory.Delete(full, true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed record ImportWorkerTiming(double KernelImportMs, double TemporarySaveMs, double TotalMs);
public sealed record ImportPipelineTiming(double LaunchMs, double WorkerExitMs, double ParentLoadMs, double TotalMs,
    long TemporaryBytes, ImportWorkerTiming? Worker);
