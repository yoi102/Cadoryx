namespace Cadoryx.Db;

/// <summary>
/// Validates file paths supplied by AI agents, MCP clients, and command-line authoring surfaces.
/// Rejects relative paths, UNC network shares (which can trigger NTLM/SMB egress), and Win32 device namespaces.
/// On Windows only a drive-rooted path (<c>X:\</c> or <c>X:/</c>) is local: a path that starts with a separator is a share
/// (<c>\\server</c>), a device (<c>\\.\</c>, <c>\\?\</c>) or the NT object namespace (<c>\??\UNC\server</c>, <c>\Device\Mup</c>), all of
/// which Win32 file APIs pass through. A segment named after a DOS device (<c>NUL</c>, <c>COM1.step</c>) opens that device instead of a file.
/// </summary>
public static class LocalPathGuard
{
    public const int MaximumPathLength = 4096;

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³"
    };

    public static bool IsUncOrDevicePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return true;
        if (!OperatingSystem.IsWindows()) return false;
        return path[0] is '\\' or '/' || HasDeviceSegment(path);
    }

    public static bool IsAllowedLocalAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > MaximumPathLength) return false;
        if (IsUncOrDevicePath(path)) return false;
        if (OperatingSystem.IsWindows() && !IsDriveRooted(path)) return false;
        return Path.IsPathFullyQualified(path);
    }

    public static string RequireLocalAbsolutePath(string? path, string resourceKey, string fallbackMessage)
    {
        if (!IsAllowedLocalAbsolutePath(path))
            throw CadMessage.Failure(resourceKey, fallbackMessage);
        return Path.GetFullPath(path!);
    }

    private static bool IsDriveRooted(string path) =>
        path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';

    private static bool HasDeviceSegment(string path)
    {
        foreach (var segment in path.Split('\\', '/'))
        {
            // Win32 ignores an extension and trailing spaces after a device name: "nul .step" is NUL.
            int dot = segment.IndexOf('.');
            if (DeviceNames.Contains((dot < 0 ? segment : segment[..dot]).TrimEnd(' '))) return true;
        }
        return false;
    }
}
