namespace Cadoryx.ViewModels;

/// <summary>
/// How the message and the key hints share the free width of the status bar (2026-12-16, finding of the review of 2026-12-15: a prompt ended in
/// "…" while the hints beside it had room). Beside a short message the hints start where they always did; a longer one takes what it needs,
/// and the hints give way, the least needed first, as those stand last.
/// </summary>
public static class StatusBarShare
{
    /// <summary>The message has this much at least, and this part of the width.</summary>
    public const double LeastMessage=120,MessagePart=0.4;
    /// <summary>The message keeps its width while it needs this much less: "Move along X: 12.5 mm" counts along without moving the hints.</summary>
    public const double Tolerance=40;

    /// <summary>The width of the message; the hints have the rest of <paramref name="free"/>.</summary>
    /// <param name="free">The width the two have together.</param>
    /// <param name="needed">The width in which the message can be read to its end.</param>
    /// <param name="last">The width the message had before in the same <paramref name="free"/> width, or 0.</param>
    public static double Message(double free,double needed,double last=0)
    {
        double wanted=Math.Min(free,Math.Max(Math.Max(LeastMessage,free*MessagePart),needed));
        return last>=wanted&&last<=Math.Min(free,wanted+Tolerance)?last:wanted;
    }
}
