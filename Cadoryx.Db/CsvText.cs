namespace Cadoryx.Db;

/// <summary>
/// One cell of a CSV file (RFC 4180) that a spreadsheet opens as text (2026-12-14): a value that starts with <c>=</c>, <c>+</c>, <c>-</c> or
/// <c>@</c> (also after leading spaces), or with a tab or a carriage return, would run as a formula, so it gets a leading apostrophe, the
/// usual neutralisation (OWASP "CSV injection"). The BOM of the delivery and of the BOM panel, and the family BOM of the configurations,
/// all write their cells through here.
/// </summary>
public static class CsvText
{
    /// <summary>Whether a spreadsheet would read <paramref name="text"/> as a formula.</summary>
    public static bool IsFormula(string text)
    {
        var trimmed=text.TrimStart();
        return trimmed.Length>0&&"=+-@".Contains(trimmed[0])||text.StartsWith('\t')||text.StartsWith('\r');
    }
    /// <summary>
    /// <paramref name="text"/> as a cell: neutralised when it would be a formula, then in double quotes (inner quotes doubled) when
    /// <paramref name="quote"/> asks for it or when it holds a comma, a quote or a line break.
    /// </summary>
    public static string Cell(string? text,bool quote=false)
    {
        text??="";
        if(IsFormula(text))text="'"+text;
        return quote||text.IndexOfAny([',','"','\n','\r'])>=0?"\""+text.Replace("\"","\"\"")+"\"":text;
    }
}
