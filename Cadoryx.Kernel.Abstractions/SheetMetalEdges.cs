using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// 2026-12-10 (step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a straight edge of a sheet-metal body an edge flange can stand on, in the
/// coordinates of its body: where a planar face of the sheet (outward normal <see cref="Normal"/>) meets a side face of its thickness.
/// <see cref="Start"/> and <see cref="End"/> are ordered so that the sheet lies on the left seen from <see cref="Normal"/>;
/// <see cref="Thickness"/> is the sheet's, measured from the body; <see cref="AdapterVersion"/> names the topology map
/// <see cref="FullTopologyIndex"/> belongs to, for the exact reference the edge is picked as.
/// </summary>
public sealed record SheetMetalEdge(int FullTopologyIndex,Vector3d Start,Vector3d End,Vector3d Normal,double Thickness,string AdapterVersion);

/// <summary>Reads the edges edge flanges stand on and finds them again on a rebuilt body.</summary>
public interface ISheetMetalEdgeReader
{
    /// <summary>The edge <paramref name="fullTopologyIndex"/> of <paramref name="geometry"/> (whose topology has <paramref name="fingerprint"/>),
    /// refused with the reason unless it is a straight edge between a face of a sheet of one thickness and a side face.</summary>
    Task<SheetMetalEdge> ReadSheetMetalEdgeAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,IAssetStore assets,
        CancellationToken token=default);
    /// <summary>
    /// The edges of <paramref name="recipe"/> on its <see cref="SheetMetalEdgeFlangeRecipe.Source"/>, a body rebuilt since they were picked:
    /// each is the one edge of the same face direction on the same line that overlaps it, or else the edge of the same index if it has the
    /// same face direction and direction. Null when an edge is not found so, and the feature cannot follow its body.
    /// </summary>
    Task<ImmutableArray<SheetMetalFlangeEdge>?> FollowSheetMetalEdgesAsync(SheetMetalEdgeFlangeRecipe recipe,IAssetStore assets,CancellationToken token=default);
}
