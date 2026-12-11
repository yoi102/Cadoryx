using System.Text;

namespace Cadoryx.ViewModels;

/// <summary>
/// Formats a dock panel's name on narrow side button strips: Chinese and Japanese stand upright one character under the other,
/// as written vertically; other names are turned a quarter to read top down.
/// </summary>
public static class SideLabelFormatter
{
    private static bool IsUpright(char c) => c is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';

    /// <summary>Whether the name is written upright (contains Chinese or Japanese characters).</summary>
    public static bool Upright(string? text) => text?.Any(IsUpright) == true;

    /// <summary>The name as the strip shows it: upright names one character (or one run of Latin letters) per line; others unchanged.</summary>
    public static string Text(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (!Upright(text)) return text;
        var lines = new List<string>();
        var latin = new StringBuilder();
        void Flush()
        {
            if (latin.Length > 0)
            {
                lines.Add(latin.ToString());
                latin.Clear();
            }
        }
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) { Flush(); continue; }
            // The long vowel mark of katakana is a vertical bar in vertical writing.
            if (IsUpright(c)) { Flush(); lines.Add(c == 'ー' ? "｜" : c.ToString()); }
            else latin.Append(c);
        }
        Flush();
        return string.Join("\n", lines);
    }
}
