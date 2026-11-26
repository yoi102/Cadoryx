using System.Globalization;
using System.Resources;

namespace Cadoryx.Lang.Errors;

/// <summary>
/// The texts of refusals and failures raised below the interface (document model, kernel, files, commands, interface services).
/// Each area keeps its own resource files (Errors{Area}.resx with .zh-CN and .ja-JP), and every key starts with its area and a dot
/// ("Db.", "Kernel.", "IO.", "Commands.", "Ui."), so the areas can be translated independently. The English file holds the format
/// that produced the English text the code still carries for logs, files and the command line.
/// </summary>
public static class ErrorTexts
{
    public static readonly IReadOnlyList<string> Areas=["Db","Kernel","IO","Commands","Ui"];
    private static readonly Dictionary<string,ResourceManager> Managers=Areas.ToDictionary(
        area=>area,area=>new ResourceManager("Cadoryx.Lang.Errors.Errors"+area,typeof(ErrorTexts).Assembly));

    /// <summary>The format for <paramref name="key"/> in <paramref name="culture"/>, or null when the key is not an error key.</summary>
    public static string? Format(string key,CultureInfo? culture)
    {
        int dot=key.IndexOf('.');
        if(dot<=0||!Managers.TryGetValue(key[..dot],out var manager))return null;
        return manager.GetString(key,culture);
    }

    /// <summary>The resource manager of one area, for consistency checks.</summary>
    public static ResourceManager Manager(string area)=>Managers[area];
}
