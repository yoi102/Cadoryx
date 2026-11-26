using System.Text;

namespace Cadoryx.ViewModels;

/// <summary>
/// Coordinate lists typed as text (outlines, paths, cam tables). A Chinese or Japanese input method writes full-width
/// punctuation, digits and spaces; they are read as the ASCII characters they stand for before the text is parsed.
/// </summary>
public static class CoordinateText
{
    public static string Normalize(string text)
    {
        var result=new StringBuilder(text.Length);
        foreach(char c in text)
            result.Append(c switch
            {
                '；'=>';','，'=>',','、'=>',','．'=>'.','。'=>'.','－'=>'-','−'=>'-','＋'=>'+','：'=>':','｜'=>'|','　'=>' ',
                >='０' and <='９'=>(char)('0'+(c-'０')),
                _=>c
            });
        return result.ToString();
    }
}
