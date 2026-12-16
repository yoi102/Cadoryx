using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Cadoryx.Lang.Strings;

namespace Cadoryx.Tests;

/// <summary>What is told in the status bar, for the tests that measure it in the two interfaces (2026-12-16).</summary>
internal static class StatusBarTexts
{
    private static readonly Regex Told=new(@"(?:ToolStatus|StatusText|PickHint|DrawingHint|ModelingHint|ShapeHint\(\)|\bhint)\s*=>?(?!=)(.*?);\s*?\n|(?:Pick\w*Async|ShowStatus|Tell|ShapePrompt|MarkupPrompt)\((.*?);\s*?\n",RegexOptions.Singleline),
        Key=new(@"Strings\.([A-Z]\w+)|""([A-Z]\w+)""");
    /// <summary>The resource keys of the texts, read from the code that tells them: the statements that set the status, and the hints of the picks and the tools.</summary>
    public static string[] Keys()
    {
        var root=Path.Combine(Path.GetDirectoryName(Here())!,"..");var keys=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var project in new[]{"Cadoryx.ViewModels","Cadoryx.wpf","Cadoryx.Avalonia"})
            foreach(var file in Directory.EnumerateFiles(Path.Combine(root,project),"*.cs",SearchOption.AllDirectories))
            {
                var folders=Path.GetRelativePath(root,file).Split(Path.DirectorySeparatorChar);
                if(folders.Contains("obj")||folders.Contains("bin"))continue;
                foreach(Match statement in Told.Matches(File.ReadAllText(file)))
                    foreach(Match key in Key.Matches(statement.Groups[1].Value+statement.Groups[2].Value))
                        if((key.Groups[1].Success?key.Groups[1]:key.Groups[2]).Value is var name&&Strings.ResourceManager.GetString(name,CultureInfo.InvariantCulture) is not null)keys.Add(name);
            }
        return [..keys];
    }
    private static string Here([CallerFilePath] string path="")=>path;
    /// <summary>The text of <paramref name="key"/> in the interface's language, a number in each place of a format.</summary>
    public static string Filled(string key)=>Regex.Replace(Strings.ResourceManager.GetString(key,Strings.Culture)!,@"\{\d+[^}]*\}","123.45");
}
