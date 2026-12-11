using System.Text.Json;
using Cadoryx.AI.Contracts;
using Cadoryx.Db;

namespace Cadoryx.AI.LmStudio;

public sealed class JsonAiAssistantSettingsStore : IAiAssistantSettingsStore
{
    internal static JsonSerializerOptions SerializerOptions { get; } = CadJsonMetadata.UseReflection
        ? CadJsonMetadata.Reflection(new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            WriteIndented = true
        })
        : LmStudioSettingsJsonContext.Default.Options;

    private readonly string _filePath;

    public JsonAiAssistantSettingsStore()
        : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Cadoryx",
            "ai-assistant-settings.json"))
    {
    }

    public JsonAiAssistantSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = Path.GetFullPath(filePath);
    }

    public AiAssistantSettings Load()
    {
        try
        {
            if (File.Exists(_filePath))
            {
                var settings = JsonSerializer.Deserialize(
                    File.ReadAllText(_filePath),
                    SerializerOptions.TypeInfo<AiAssistantSettings>());
                if (settings is not null)
                {
                    settings.Normalize();
                    return settings;
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
        catch (JsonException)
        {
        }

        return new AiAssistantSettings();
    }

    public void Save(AiAssistantSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Normalize();
        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temp = _filePath + ".tmp." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(
                temp,
                JsonSerializer.Serialize(settings, SerializerOptions.TypeInfo<AiAssistantSettings>()));
            File.Move(temp, _filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
