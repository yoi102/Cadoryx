using System.Security.AccessControl;
using System.Security.Principal;
using Cadoryx.NativeOcct.Exchange;
using Xunit;

namespace Cadoryx.Tests.Exchange;

/// <summary>
/// Audit of 2026-12-14: the narrow-path OCCT STL entry points get an ASCII copy of a Unicode path. When the user's temporary folder has
/// no ASCII name (a user name in Chinese, say) and no 8.3 short name, the copy went to C:\ProgramData\Cadoryx\Temp or
/// C:\Users\Public\CadoryxTemp, which every user of the computer can read. It now goes to a folder of this user's own, named after the
/// user's SID and closed to everyone else.
/// </summary>
public sealed class ExchangeStagingTests
{
    [Fact]
    public void TheLastResortFolderIsThisUsersAlone()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var files = new TestFiles();
        var root = files.PathFor("programdata"); Directory.CreateDirectory(root);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;

        var staged = ExchangePathStage.PerUserStagingDirectory(root);
        Assert.Equal(Path.Combine(root, "Cadoryx-Temp-" + user.Value), staged);
        var security = new DirectoryInfo(staged!).GetAccessControl();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(user, security.GetOwner(typeof(SecurityIdentifier)));
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
        Assert.NotEmpty(rules);
        foreach (var rule in rules) Assert.Equal(user, rule.IdentityReference);
        // The next file staged uses the same folder.
        Assert.Equal(staged, ExchangePathStage.PerUserStagingDirectory(root));
    }

    [Fact]
    public void AFolderOfThatNameOthersMayEnterIsNotUsed()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var files = new TestFiles();
        var root = files.PathFor("programdata");
        using var identity = WindowsIdentity.GetCurrent();
        // Made the ordinary way the folder takes its parent's rules, as one made by someone else in ProgramData would.
        Directory.CreateDirectory(Path.Combine(root, "Cadoryx-Temp-" + identity.User!.Value));
        Assert.Null(ExchangePathStage.PerUserStagingDirectory(root));
    }

    [Fact]
    public void AUnicodeOutputPathGetsTheWholeFile()
    {
        using var files = new TestFiles();
        var target = files.PathFor("模型-出力.stl");
        File.WriteAllText(target, "old");
        using (var stage = ExchangePathStage.ForOutput(target))
        {
            Assert.True(stage.NativePath.All(c => c <= 0x7f));
            Assert.NotEqual(target, stage.NativePath);
            File.WriteAllText(stage.NativePath, "solid new\nendsolid new\n");
            stage.Complete();
            Assert.False(File.Exists(stage.NativePath));
        }
        Assert.Equal("solid new\nendsolid new\n", File.ReadAllText(target));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(target)!));
    }
}
