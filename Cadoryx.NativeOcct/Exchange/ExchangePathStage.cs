namespace Cadoryx.NativeOcct.Exchange;

/// <summary>Preserves Unicode paths around the native STL narrow-path entry points.</summary>
internal sealed class ExchangePathStage : IDisposable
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
                File.Copy(NativePath, OriginalPath, true);
                File.Delete(NativePath);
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
        string directory = Path.GetTempPath();
        if (!IsAscii(directory))
            throw new IOException("The system temporary directory is not representable by the native OCCT narrow-path API.");
        return Path.Combine(directory, $"cadoryx-exchange-{Guid.NewGuid():N}.tmp");
    }

    private static bool IsAscii(string value) => value.All(character => character <= 0x7f);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch { }
    }
}
