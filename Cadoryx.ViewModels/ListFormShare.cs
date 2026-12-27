namespace Cadoryx.ViewModels;

/// <summary>
/// How a list and the form of its selected row share their place (2026-12-16, seen while the review of 2026-12-15 was worked off: beside the 3D
/// view the datum editor is half as wide as the main window; the form of a plane was cut off at its right edge there, and the list of axes
/// had no width at all). Side by side where there is room for both; otherwise the list stands above the form, with a part of the height that
/// does not depend on its rows, so that the form stays where it is while rows are added.
/// </summary>
public static class ListFormShare
{
    /// <summary>The free space between the two.</summary>
    public const double Gap=16;
    /// <summary>The part of the height a list above its form takes, and the least and the most of it.</summary>
    public const double ListPart=0.34,LeastList=120,MostList=220;

    /// <summary>Whether a list at least <paramref name="list"/> wide stands beside a form <paramref name="form"/> wide.</summary>
    public static bool Beside(double width,double list,double form)=>width>=list+Gap+form;
    /// <summary>How high the list above its form is; the form has the rest of <paramref name="height"/> below the gap.</summary>
    public static double ListHeight(double height)=>Math.Min(Math.Clamp(height*ListPart,LeastList,MostList),Math.Max(0,(height-Gap)/2));
}
