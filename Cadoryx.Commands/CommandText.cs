using Cadoryx.Lang.Strings;

namespace Cadoryx.Commands;

/// <summary>
/// The name a command has in the list of steps to undo, in the user's language (2026-12-06: "Edit sketch", "Solve assembly
/// relations" and the other names of the sketch, assembly and settings commands showed in English in the Chinese history).
/// </summary>
internal static class CommandText
{
    public static string Of(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
}
