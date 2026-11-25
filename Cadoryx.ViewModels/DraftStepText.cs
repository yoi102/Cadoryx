using System.Collections.Immutable;
using System.Globalization;
using Cadoryx.Db.Features;

namespace Cadoryx.ViewModels;

/// <summary>Draft steps as text: "height:angle; height:angle", millimetres and degrees.</summary>
public static class DraftStepText
{
    public static string Format(ImmutableArray<DraftStep> steps)=>string.Join("; ",steps.Select(s=>string.Format(CultureInfo.CurrentCulture,"{0:0.######}:{1:0.######}",s.Height,s.AngleRadians*180/Math.PI)));
    public static ImmutableArray<DraftStep> Parse(string text)=>text.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(part=>
    {
        var pair=part.Split(':');if(pair.Length!=2)throw new FormatException(part);
        return new DraftStep(Number(pair[0]),Number(pair[1])*Math.PI/180);
    }).ToImmutableArray();
    private static double Number(string text)=>double.TryParse(text,NumberStyles.Float,CultureInfo.CurrentCulture,out var v)&&double.IsFinite(v)||
        double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&double.IsFinite(v)?v:throw new FormatException(text);
}
