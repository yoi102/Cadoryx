using System.Runtime.InteropServices;

namespace Cadoryx.NativeOcct.Exchange;

/// <summary>Preserves Unicode paths around the native STL narrow-path entry points.</summary>
internal sealed partial class ExchangePathStage : IDisposable
{
    private readonly bool output;
    private bool completed;

    private ExchangePathStage(string originalPath, string nativePath, bool output)
        => (OriginalPath, NativePath, this.output) = (originalPath, nativePath, output);

    internal string OriginalPath { get; }
    internal string NativePath { get; }

    internal static ExchangePathStage ForInput(string fullPath)
    {
        if (IsAscii(fullPath)) return new(fullPath, fullPath, false);
        string nativePath = TemporaryPath();
        try
        {
            File.Copy(fullPath, nativePath, true);
            return new(fullPath, nativePath, false);
        }
        catch { TryDelete(nativePath); throw; }
    }

    internal static ExchangePathStage ForOutput(string fullPath)
        => new(fullPath, IsAscii(fullPath) ? fullPath : TemporaryPath(), true);

    internal void Complete()
    {
        if (!output || completed) return;
        if (!string.Equals(OriginalPath, NativePath, StringComparison.Ordinal))
        {
            if (string.Equals(Path.GetPathRoot(OriginalPath), Path.GetPathRoot(NativePath), StringComparison.OrdinalIgnoreCase))
                File.Move(NativePath, OriginalPath, true);
            else
            {
                string targetDir=Path.GetDirectoryName(OriginalPath)!;
                string staged=Path.Combine(targetDir,$".{Path.GetFileName(OriginalPath)}.{Guid.NewGuid():N}.tmp");
                try
                {
                    File.Copy(NativePath, staged, true);
                    File.Move(staged, OriginalPath, true);
                }
                catch { TryDelete(staged); throw; }
                TryDelete(NativePath);
            }
        }
        completed = true;
    }

    public void Dispose()
    {
        if (!string.Equals(OriginalPath, NativePath, StringComparison.Ordinal)) TryDelete(NativePath);
    }

    private static string TemporaryPath()
    {
        string? directory = ResolveAsciiTempDirectory();
        if (directory is null)
            throw new IOException("The system temporary directory is not representable by the native OCCT narrow-path API.");
        return Path.Combine(directory, $"cadoryx-exchange-{Guid.NewGuid():N}.tmp");
    }

    private static string? ResolveAsciiTempDirectory()
    {
        string directory = Path.GetTempPath();
        if (IsAscii(directory)) return directory;
        if (OperatingSystem.IsWindows())
        {
            string? shortPath = TryGetShortPath(directory);
            if (!string.IsNullOrEmpty(shortPath) && IsAscii(shortPath)) return shortPath;
            foreach (var candidate in new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Cadoryx", "Temp"),
                Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Users", "Public", "CadoryxTemp")
            })
            {
                if (!IsAscii(candidate)) continue;
                try { Directory.CreateDirectory(candidate); return candidate; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        return null;
    }

    private static string? TryGetShortPath(string path)
    {
        var buffer = new char[Math.Max(260, path.Length + 64)];
        uint length = GetShortPathNameW(path, buffer, (uint)buffer.Length);
        if (length == 0 || length >= buffer.Length) return null;
        return new string(buffer, 0, (int)length);
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetShortPathNameW(string lpszLongPath, [Out] char[] lpszShortPath, uint cchBuffer);

    private static bool IsAscii(string value) => value.All(character => character <= 0x7f);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
