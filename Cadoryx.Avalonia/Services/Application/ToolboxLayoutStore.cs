using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cadoryx.Ava.Controls;

namespace Cadoryx.Ava.Services.Application;

/// <summary>
/// Keeps the user's arrangement of the side panels (Cadoryx.wpf/Services/Application/ToolboxLayoutPersistenceService.cs). The WPF interface
/// keeps AvalonDock's own layout file; this interface keeps its own (avalonia-toolbox-layout.json next to it): each panel's zone, whether it is
/// open, the hidden ones and the sizes.
/// </summary>
public sealed class ToolboxLayoutStore
{
    public const string FileName="avalonia-toolbox-layout.json";
    private readonly string path=Path.Combine(UserData.Roaming,FileName);
    public void Save(DockLayoutState state)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temporary=$"{path}.{Guid.NewGuid():N}.tmp";
            try{File.WriteAllText(temporary,JsonSerializer.Serialize(state,LayoutJson.Default.DockLayoutState));File.Move(temporary,path,overwrite:true);}
            finally{if(File.Exists(temporary))File.Delete(temporary);}
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){Debug.WriteLine($"Failed to save Cadoryx toolbox layout: {ex}");}
    }
    public DockLayoutState? Load()
    {
        try{return File.Exists(path)?JsonSerializer.Deserialize(File.ReadAllText(path),LayoutJson.Default.DockLayoutState):null;}
        catch(Exception ex) when(ex is JsonException or IOException or UnauthorizedAccessException){Debug.WriteLine($"Failed to read Cadoryx toolbox layout: {ex}");return null;}
    }
}

[JsonSourceGenerationOptions(WriteIndented=true)]
[JsonSerializable(typeof(DockLayoutState))]
internal sealed partial class LayoutJson : JsonSerializerContext;
