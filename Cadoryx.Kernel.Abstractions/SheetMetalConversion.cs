using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// A face or an edge of a solid picked for a conversion to sheet metal (2026-12-10, step 4 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), pinned
/// to the exact result of the feature that made the body: <see cref="Face"/> for a planar face, <see cref="Edge"/> for a straight edge
/// between two planar faces; the other is null.
/// </summary>
public sealed record SheetMetalConversionPick(GeometryAssetRef Source,FeatureId Producer,SheetMetalConversionFace? Face,SheetMetalConversionBend? Edge);

/// <summary>A straight edge of the solid, in the coordinates of its part, with its exact topology index.</summary>
public sealed record SheetMetalConversionLine(int FullTopologyIndex,Vector3d Start,Vector3d End);

/// <summary>
/// What a conversion makes of its picks: how many walls, the bend edges, the edges between walls that become rips and the outline of the
/// fixed face, all in the coordinates of the part.
/// </summary>
public sealed record SheetMetalConversionLayout(int Walls,ImmutableArray<SheetMetalConversionLine> Bends,ImmutableArray<SheetMetalConversionLine> Rips,
    ImmutableArray<SheetMetalConversionLine> FixedOutline);

/// <summary>Converting a solid to sheet metal: the picks, what they make and finding them again on a changed solid.</summary>
public interface ISheetMetalConversionKernel
{
    /// <summary>
    /// The face or edge <paramref name="fullTopologyIndex"/> of a body picked in the main view, with where it is; refused with the reason when the
    /// body is not a feature's current result or the face is not planar, or the edge is not a straight edge between two planar faces.
    /// </summary>
    Task<SheetMetalConversionPick> ReadConversionPickAsync(DocumentSnapshot document,BodyId body,int fullTopologyIndex,string fingerprint,
        IAssetStore assets,CancellationToken token=default);
    /// <summary>The walls, bends and rips the conversion makes; refused with the reason when it cannot be made.</summary>
    Task<SheetMetalConversionLayout> LayOutConversionAsync(SheetMetalConversionRecipe recipe,IAssetStore assets,CancellationToken token=default);
    /// <summary>
    /// The conversion on the current result of its source feature <paramref name="source"/>: its fixed face and bend edges found again by where
    /// they were. Refused with the reason when one of them is gone or no longer unique.
    /// </summary>
    Task<SheetMetalConversionRecipe> FollowConversionAsync(SheetMetalConversionRecipe recipe,DocumentSnapshot document,FeatureId source,IAssetStore assets,
        CancellationToken token=default);
}
