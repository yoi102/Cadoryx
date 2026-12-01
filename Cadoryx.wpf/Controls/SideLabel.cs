using System.Globalization;
using System.Text;
using System.Windows.Data;
using System.Windows.Media;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// A panel's name on the narrow side button strips (2026-12-01; they showed only icons, the name only on hover). Chinese and Japanese
/// stand upright one character under the other, as they are written vertically; other names are turned a quarter to read top down.
/// </summary>
public static class SideLabel
{
    private static bool IsUpright(char c)=>c is >= '⺀' and <= '鿿' or >= '豈' and <= '﫿' or >= '＀' and <= '￯';
    /// <summary>Whether the name is written upright (it has Chinese or Japanese characters).</summary>
    public static bool Upright(string? text)=>text?.Any(IsUpright)==true;
    /// <summary>The name as the strip shows it: upright names one character (or one run of Latin letters) per line; others unchanged.</summary>
    public static string Text(string? text)
    {
        if(string.IsNullOrWhiteSpace(text))return "";
        if(!Upright(text))return text;
        var lines=new List<string>();var latin=new StringBuilder();
        void Flush(){if(latin.Length>0){lines.Add(latin.ToString());latin.Clear();}}
        foreach(char c in text)
        {
            if(char.IsWhiteSpace(c)){Flush();continue;}
            // The long vowel mark of katakana is a vertical bar in vertical writing.
            if(IsUpright(c)){Flush();lines.Add(c=='ー'?"｜":c.ToString());}
            else latin.Append(c);
        }
        Flush();
        return string.Join("\n",lines);
    }
}

/// <summary>The side strip's label text (<see cref="SideLabel.Text"/>).</summary>
public sealed class SideLabelTextConverter:IValueConverter
{
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>SideLabel.Text(value as string);
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}

/// <summary>The side strip's label turn: none for upright names, a quarter turn for the others.</summary>
public sealed class SideLabelTurnConverter:IValueConverter
{
    private static readonly Transform Quarter=new RotateTransform(90);
    static SideLabelTurnConverter()=>Quarter.Freeze();
    public object Convert(object value,Type targetType,object parameter,CultureInfo culture)=>SideLabel.Upright(value as string)?Transform.Identity:Quarter;
    public object ConvertBack(object value,Type targetType,object parameter,CultureInfo culture)=>Binding.DoNothing;
}
