using System.Text;
using Cadoryx.Db;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// Audit of 2026-12-14: settings, recent files and exports replace their file through a temporary file that is flushed to the disk
/// before the rename (CadDurableFile). What can be checked without pulling the power: the file is replaced whole, no temporary file is
/// left behind, writers never share a temporary name, and the callers use it.
/// </summary>
public sealed class CadDurableFileTests
{
    [Fact]
    public void TextReplacesTheFileWholeAndLeavesNothingElse()
    {
        using var files = new TestFiles();
        var path = files.PathFor("settings.json");
        File.WriteAllText(path, new string('x', 10_000));
        CadDurableFile.WriteAllText(path, "{\"a\":\"é\"}");
        Assert.Equal("{\"a\":\"é\"}", File.ReadAllText(path));
        // UTF-8 without a byte order mark, as File.WriteAllText wrote it before.
        Assert.Equal(Encoding.UTF8.GetBytes("{\"a\":\"é\"}"), File.ReadAllBytes(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void AFinishedFileReplacesTheDestination()
    {
        using var files = new TestFiles();
        var path = files.PathFor("model.step");
        var temp = CadDurableFile.TemporaryPathFor(path);
        Assert.Equal(Path.GetDirectoryName(path), Path.GetDirectoryName(temp));
        Assert.NotEqual(temp, CadDurableFile.TemporaryPathFor(path));
        File.WriteAllText(path, "old");
        File.WriteAllText(temp, "new");
        CadDurableFile.Replace(temp, path);
        Assert.Equal("new", File.ReadAllText(path));
        Assert.False(File.Exists(temp));
        // Without overwrite an existing destination is kept.
        File.WriteAllText(temp, "newer");
        Assert.Throws<IOException>(() => CadDurableFile.Replace(temp, path, overwrite: false));
        Assert.Equal("new", File.ReadAllText(path));
    }

    [Fact]
    public void AFailedWriteLeavesTheOldFileAndNoTemporaryFile()
    {
        using var files = new TestFiles();
        var path = files.PathFor("recent-files.json");
        File.WriteAllText(path, "[\"kept\"]");
        // The destination cannot be replaced while another program holds it open without sharing.
        // (Windows refuses the rename as access denied; the callers catch both.)
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Record.Exception(() => CadDurableFile.WriteAllText(path, "[]"));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.Equal("[\"kept\"]", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public void RecentFilesAreSavedThroughIt()
    {
        using var files = new TestFiles();
        var store = files.PathFor("recent-files.json");
        var recent = new RecentFiles(); recent.Load(store);
        var opened = files.PathFor("a.cadoryx");
        recent.Add(opened);
        Assert.Contains(opened.Replace("\\", "\\\\"), File.ReadAllText(store));
        // Before, the list was written to the one shared name "recent-files.json.tmp".
        Assert.Equal(new[] { store }, Directory.GetFiles(Path.GetDirectoryName(store)!));
    }
}
