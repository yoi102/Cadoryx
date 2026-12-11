namespace Cadoryx.Db;

/// <summary>
/// Validates file paths supplied by AI agents, MCP clients, and command-line authoring surfaces.
/// Rejects relative paths, UNC network shares (which can trigger NTLM/SMB egress), and Win32 device namespaces.
/// </summary>
public static class LocalPathGuard
{
    public const int MaximumPathLength = 4096;

    public static bool IsUncOrDevicePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ||
               path.StartsWith("//", StringComparison.Ordinal);
    }

    public static bool IsAllowedLocalAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaximumPathLength) return false;
        if (IsUncOrDevicePath(path)) return false;
        return Path.IsPathFullyQualified(path);
    }

    public static string RequireLocalAbsolutePath(string? path, string resourceKey, string fallbackMessage)
    {
        if (!IsAllowedLocalAbsolutePath(path))
            throw CadMessage.Failure(resourceKey, fallbackMessage);
        return Path.GetFullPath(path!);
    }
}
