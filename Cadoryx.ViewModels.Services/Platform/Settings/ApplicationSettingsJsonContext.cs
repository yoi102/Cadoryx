using System.Text.Json.Serialization;

namespace Cadoryx.ViewModels.Services.Platform.Settings;

/// <summary>
/// Source-generated metadata of the application settings file, with the settings of the WPF store's options
/// (new JsonSerializerOptions { WriteIndented = true }: indented, property names as declared, enums as numbers), so that an interface
/// published without reflection-based JSON (NativeAOT) reads and writes the same file with the same text.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(CadoryxApplicationSettings))]
public sealed partial class ApplicationSettingsJsonContext : JsonSerializerContext;
