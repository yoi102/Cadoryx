using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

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
            // The written file reaches the disk before it takes the destination's name: a crash leaves the old file or the whole new one.
            if (string.Equals(Path.GetPathRoot(OriginalPath), Path.GetPathRoot(NativePath), StringComparison.OrdinalIgnoreCase))
            {
                FlushToDisk(NativePath);
                File.Move(NativePath, OriginalPath, true);
            }
            else
            {
                string targetDir=Path.GetDirectoryName(OriginalPath)!;
                string staged=Path.Combine(targetDir,$".{Path.GetFileName(OriginalPath)}.{Guid.NewGuid():N}.tmp");
                try
                {
                    File.Copy(NativePath, staged, true);
                    FlushToDisk(staged);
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

    private static void FlushToDisk(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        stream.Flush(true);
    }

    private static string TemporaryPath()
    {
        string? directory = ResolveAsciiTempDirectory();
        if (directory is null)
            throw new IOException("The system temporary directory is not representable by the native OCCT narrow-path API.");
        return Path.Combine(directory, $"cadoryx-exchange-{Guid.NewGuid():N}.tmp");
    }

    /// <summary>
    /// A folder only this user can use whose path the narrow (ANSI) OCCT entry points can open: the user's temporary folder, else its
    /// 8.3 short name, else a folder of this user's own directly under ProgramData. Before 2026-12-14 the last resort was the shared
    /// ProgramData\Cadoryx\Temp or C:\Users\Public\CadoryxTemp, where every user of the computer could read the staged models.
    /// </summary>
    private static string? ResolveAsciiTempDirectory()
    {
        string directory = Path.GetTempPath();
        if (IsAscii(directory)) return directory;
        if (OperatingSystem.IsWindows())
        {
            string? shortPath = TryGetShortPath(directory);
            if (!string.IsNullOrEmpty(shortPath) && IsAscii(shortPath)) return shortPath;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrEmpty(root)) return PerUserStagingDirectory(root);
        }
        return null;
    }

    /// <summary>
    /// A folder under <paramref name="root"/> (ProgramData, whose own rules let other users create folders there but not rename or
    /// delete this one) named after this user's SID, created with a protected access list that lets only this user in. A folder of
    /// that name that someone else owns, that lets anyone else in or that is a link elsewhere is not used (null).
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static string? PerUserStagingDirectory(string root)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } user) return null;
        string directory = Path.Combine(root, "Cadoryx-Temp-" + user.Value);
        if (!IsAscii(directory)) return null;
        var info = new DirectoryInfo(directory);
        try
        {
            if (!info.Exists)
            {
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                security.SetOwner(user);
                security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                info.Create(security);
                info.Refresh();
            }
            return IsPrivateTo(info, user) ? directory : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    [SupportedOSPlatform("windows")]
    private static bool IsPrivateTo(DirectoryInfo info, SecurityIdentifier user)
    {
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        var security = info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || owner != user) return false;
        if (!security.AreAccessRulesProtected) return false;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow) continue;
            // The system and the computer's administrators can open any folder anyway.
            if (rule.IdentityReference is not SecurityIdentifier sid ||
                (sid != user && !sid.IsWellKnown(WellKnownSidType.LocalSystemSid) && !sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)))
                return false;
        }
        return true;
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
