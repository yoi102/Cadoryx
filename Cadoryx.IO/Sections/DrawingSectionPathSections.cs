using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>
/// 2026-12-10: the stepped or aligned cutting line of a section (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), key 15 of
/// <see cref="PackDrawingView"/>: the kind, the parent's viewing direction and the corners in model coordinates (x, y, z each). A file that
/// carries one declares <see cref="DrawingSectionPathCapability.Name"/> and is written as <see cref="ExtendedModelingCapability.DrawingDataVersion"/>,
/// so an older reader refuses it instead of reading the section as a straight one.
/// </summary>
[MessagePackObject]
public sealed record PackSectionPath([property:Key(0)] int Kind,[property:Key(1)] double[] Direction,[property:Key(2)] double[] Points);

/// <summary>Reader capability for stepped and aligned sections.</summary>
public static class DrawingSectionPathCapability
{
    public const string Name="cadoryx.drawing-section-paths.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(s=>s.Views.Any(v=>v.SectionPath is not null));
}

internal static partial class MessagePackSections
{
    private static PackSectionPath? SectionPath(DrawingSectionPath? path)=>path is null?null:
        new((int)path.Kind,DrawingPoint(path.Direction),path.Points.SelectMany(DrawingPoint).ToArray());

    private static DrawingSectionPath? SectionPath(PackSectionPath? path)
    {
        if(path is null)return null;
        if(!Enum.IsDefined((DrawingSectionPathKind)path.Kind)||path.Direction is not {Length:3}||
           path.Points is null||path.Points.Length%3!=0||path.Points.Length/3 is <3 or >DrawingSectionPath.MaximumPoints)
            throw new CadMessage("IO.MalformedSectionPath","Malformed stepped or aligned cutting line.").Corrupt();
        return new((DrawingSectionPathKind)path.Kind,DrawingVector(path.Direction),
            [..Enumerable.Range(0,path.Points.Length/3).Select(i=>new Vector3d(path.Points[3*i],path.Points[3*i+1],path.Points[3*i+2]))]);
    }
}
