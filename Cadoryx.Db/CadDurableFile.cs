using System.Text;

namespace Cadoryx.Db;

/// <summary>
/// Replaces a file so that a power cut or a crash leaves either the old file or the whole new one (audit of 2026-12-14: settings, recent
/// files and exports were written to a temporary file and renamed over the old one without being flushed, so the rename could reach the
/// disk before the data and leave an empty or torn file). The new contents are written next to the destination, flushed to the disk,
/// and only then renamed over it; a temporary file left by a failure is removed.
/// </summary>
public static class CadDurableFile
{
    /// <summary>Replaces <paramref name="path"/> with <paramref name="contents"/> (UTF-8 without a byte order mark).</summary>
    public static void WriteAllText(string path,string contents)=>WriteAllBytes(path,new UTF8Encoding(false).GetBytes(contents));

    /// <summary>Replaces <paramref name="path"/> with <paramref name="contents"/>.</summary>
    public static void WriteAllBytes(string path,ReadOnlySpan<byte> contents)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full=Path.GetFullPath(path);
        var temp=TemporaryPathFor(full);
        try
        {
            using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.None))
            {stream.Write(contents);stream.Flush(true);}
            File.Move(temp,full,true);
        }
        finally{DeleteQuietly(temp);}
    }

    /// <summary>
    /// Renames a finished temporary file over <paramref name="destination"/> after flushing it to the disk: for files another writer
    /// produced (a kernel export, a PDF or a picture written by a library).
    /// </summary>
    public static void Replace(string temporary,string destination,bool overwrite=true)
    {
        FlushToDisk(temporary);
        File.Move(temporary,destination,overwrite);
    }

    /// <summary>Flushes what was written to <paramref name="path"/>, by whichever handle, from the system cache to the disk.</summary>
    public static void FlushToDisk(string path)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.Read);
        stream.Flush(true);
    }

    /// <summary>A file name beside <paramref name="fullPath"/> that no other writer uses.</summary>
    public static string TemporaryPathFor(string fullPath)=>
        Path.Combine(Path.GetDirectoryName(fullPath)??".","."+Path.GetFileName(fullPath)+"."+Guid.NewGuid().ToString("N")+".tmp");

    private static void DeleteQuietly(string path)
    {
        try{if(File.Exists(path))File.Delete(path);}
        catch(IOException){}
        catch(UnauthorizedAccessException){}
    }
}
