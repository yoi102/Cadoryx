namespace Cadoryx.Db.Drawings;

/// <summary>
/// Shared captions drawn directly onto drawing pages in the sheet's caption language (English, Chinese, Japanese).
/// </summary>
public static class DrawingCaptions
{
    /// <summary>Stale marker drawn next to out-of-date views, dimensions, annotations and tables.</summary>
    public static string StaleTag(TechnicalDrawingSheet sheet) =>
        StaleTag(sheet.Template?.Language ?? DrawingCaptionLanguage.English);

    public static string StaleTag(DrawingCaptionLanguage language) => language switch
    {
        DrawingCaptionLanguage.Chinese => "[过期]",
        DrawingCaptionLanguage.Japanese => "[期限切れ]",
        _ => "[STALE]"
    };
}
