using System.Collections;
using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace Cadoryx.Ava.Themes;

/// <summary>
/// The interface's font for its language. WPF takes the ideographs and the kana from a font of the element's Language, which the WPF interface
/// sets to the interface's language (Services/Application/InterfaceLanguage.cs): Latin letters in Segoe UI, Chinese in Microsoft YaHei UI,
/// Japanese in Yu Gothic UI. Avalonia's text has no language: a character the window's font lacks went to the system's fallback, which put a
/// Chinese line in Meiryo with one ideograph in the traditional Chinese Microsoft JhengHei UI, and the Japanese one in a Chinese font
/// (2026-12-08, the self-check's pictures). A list of fallback names in the FontFamily (e.g. "Segoe UI, Microsoft YaHei UI") is not used
/// for this in Avalonia 12. The font manager tries its <see cref="FontManagerOptions.FontFallbacks"/> first, so the application gives it
/// <see cref="Fallbacks"/> (<see cref="Options"/>), which follow the interface's language; in English it is empty, as before.
/// The top levels also take <see cref="Key"/> (Themes/Panels.axaml), whose names follow the language, so that open windows lay their text out
/// again when the language changes.
/// </summary>
internal static class UiFonts
{
    public const string Key="CadoryxUiFontFamily";
    /// <summary>The fonts the Japanese interface takes its kana and kanji from, the first installed one first.</summary>
    public static readonly string[] Japanese=["Yu Gothic UI","Meiryo UI","Meiryo","MS UI Gothic"];
    /// <summary>The fonts the Chinese interface takes its ideographs from.</summary>
    public static readonly string[] Chinese=["Microsoft YaHei UI","Microsoft YaHei","SimSun"];
    /// <summary>The fonts tried first for a character the window's font lacks, for the interface's language; changed by <see cref="Apply"/>.</summary>
    public static readonly LanguageFallbacks Fallbacks=new();

    /// <summary>The font manager's options of the application (Program.BuildAvaloniaApp): <see cref="Fallbacks"/>.</summary>
    public static FontManagerOptions Options()=>new(){FontFallbacks=Fallbacks};

    public static string[] FallbacksFor(CultureInfo culture)=>culture.TwoLetterISOLanguageName switch{"ja"=>Japanese,"zh"=>Chinese,_=>[]};

    public static FontFamily For(CultureInfo culture)=>FallbacksFor(culture) is {Length:>0} fonts?new FontFamily("Segoe UI, "+string.Join(", ",fonts)):FontFamily.Default;

    /// <summary>Gives the text the fonts of <paramref name="culture"/>. On the UI thread.</summary>
    public static void Apply(CultureInfo culture)
    {
        Fallbacks.Set(FallbacksFor(culture));
        if(Application.Current is {} application)application.Resources[Key]=For(culture);
    }

    /// <summary>The fallback fonts as the font manager reads them: the current list, replaced whole by <see cref="Set"/>.</summary>
    internal sealed class LanguageFallbacks:IReadOnlyList<FontFallback>
    {
        private volatile FontFallback[] items=[];
        public void Set(IEnumerable<string> names)=>items=[..names.Select(n=>new FontFallback{FontFamily=new FontFamily(n)})];
        public FontFallback this[int index]=>items[index];
        public int Count=>items.Length;
        public IEnumerator<FontFallback> GetEnumerator()=>((IEnumerable<FontFallback>)items).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator()=>GetEnumerator();
    }
}
