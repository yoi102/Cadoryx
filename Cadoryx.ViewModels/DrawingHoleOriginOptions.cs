using Cadoryx.Commands.Drawings;
using Cadoryx.Db.Assemblies;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>One choice of where automatic dimensions measure hole positions from; no origin: from the faces picked on the sheet.</summary>
public sealed record DrawingHoleOriginOption(DrawingHoleOrigin? Origin,string Name);

/// <summary>The hole position choices of the drawing window's automatic dimensioning, and what a choice asks for.</summary>
public static class DrawingHoleOriginOptions
{
    /// <summary>Left/bottom faces (the default), right/top faces, the nearest faces, or the faces picked on the sheet.</summary>
    public static IReadOnlyList<DrawingHoleOriginOption> All=>
    [
        new(DrawingHoleOrigin.LowFaces,Strings.DrawingHoleOriginLow),
        new(DrawingHoleOrigin.HighFaces,Strings.DrawingHoleOriginHigh),
        new(DrawingHoleOrigin.NearestFaces,Strings.DrawingHoleOriginNearest),
        new(null,Strings.DrawingHoleOriginPicked)
    ];

    /// <summary>
    /// The origin and reference faces to dimension with. The picked-faces choice uses the first and second picks (whichever are
    /// set); with none picked it gives a message asking for a pick instead. Other choices ignore the picks; no choice is the default.
    /// </summary>
    public static (DrawingHoleOrigin Origin,IReadOnlyList<AssemblyDatumReference> References,string? Problem) Resolve(
        DrawingHoleOriginOption? choice,AssemblyDatumReference? first,AssemblyDatumReference? second)
    {
        if(choice is not {Origin:null})return(choice?.Origin??DrawingHoleOrigin.LowFaces,[],null);
        var picked=new[]{first,second}.OfType<AssemblyDatumReference>().ToArray();
        return picked.Length==0?(DrawingHoleOrigin.LowFaces,[],Strings.AutoDimensionPickReference):(DrawingHoleOrigin.LowFaces,picked,null);
    }
}
