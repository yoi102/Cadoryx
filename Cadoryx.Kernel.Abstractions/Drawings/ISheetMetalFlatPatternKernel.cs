using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Drawings;

/// <summary>
/// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): the developed blank of a sheet-metal body, for flat-pattern views and
/// the flat DXF, without changing the model's folded state. A body made by a sheet-metal feature is developed from its recipe; a body
/// unfolded by the surface Unfold operation from that development. The outline and inner contours are the exact curves of the
/// blank's top face, the bend lines the centre lines of its bend regions. A body that is not sheet metal, or whose blank cannot be
/// written exactly (a flange on a curved edge is only flattened approximately), is refused with the reason.
/// </summary>
public interface ISheetMetalFlatPatternKernel
{
    Task<SheetMetalFlatPattern> DevelopFlatPatternAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default);
    /// <summary>Builds a temporary 3D solid of the developed flat blank for non-destructive 3D Flatten/Fold viewport preview.</summary>
    Task<GeometryResult> DevelopFlatBodyAsync(DocumentSnapshot document,BodyId body,IAssetStore assets,CancellationToken token=default)=>
        throw new NotSupportedException("3D flat blank preview is unavailable in this kernel.");
}
