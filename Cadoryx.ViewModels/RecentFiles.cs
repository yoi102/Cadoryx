using System.Collections.ObjectModel;
using System.Text.Json;

namespace Cadoryx.ViewModels;

/// <summary>One entry of File > Recent files.</summary>
public sealed record RecentFile(string Path)
{
    public string Name=>System.IO.Path.GetFileName(Path);
    /// <summary>The folder the file is in, for the start page.</summary>
    public string Folder=>System.IO.Path.GetDirectoryName(Path)??"";
}

/// <summary>
/// The most recently opened or saved files, newest first, as in other desktop CAD applications. Kept in memory until
/// <see cref="Load"/> gives it a file, so tests and diagnostic runs never touch the user's list.
/// </summary>
public sealed class RecentFiles
{
    public const int Limit=10;
    private string? storePath;
    public ObservableCollection<RecentFile> Items {get;}=[];

    public void Load(string path)
    {
        storePath=path;Items.Clear();
        try
        {
            if(!File.Exists(path))return;
            foreach(var file in JsonSerializer.Deserialize<string[]>(File.ReadAllText(path))??[])
                if(Items.Count<Limit&&IsUsable(file)&&!Contains(file))Items.Add(new(file));
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
    }

    public void Add(string path)
    {
        var full=System.IO.Path.GetFullPath(path);
        RemoveEntry(full);Items.Insert(0,new(full));
        while(Items.Count>Limit)Items.RemoveAt(Items.Count-1);
        Save();
    }
    public void Remove(string path){if(RemoveEntry(path))Save();}

    private bool Contains(string path)=>Items.Any(i=>string.Equals(i.Path,path,StringComparison.OrdinalIgnoreCase));
    private bool RemoveEntry(string path)
    {
        var existing=Items.FirstOrDefault(i=>string.Equals(i.Path,path,StringComparison.OrdinalIgnoreCase));
        return existing is not null&&Items.Remove(existing);
    }
    private static bool IsUsable(string? path)=>!string.IsNullOrWhiteSpace(path)&&System.IO.Path.IsPathFullyQualified(path);
    private void Save()
    {
        if(storePath is null)return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(storePath)!);
            var temp=storePath+".tmp";
            File.WriteAllText(temp,JsonSerializer.Serialize(Items.Select(i=>i.Path)));
            File.Move(temp,storePath,true);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
    }
}
