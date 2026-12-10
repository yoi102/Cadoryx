using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// A planar face of a sheet-metal body a forming tool is placed on (2026-12-10, docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 4), in the
/// coordinates of its body: the face's plane with its origin where the body's origin projects onto it, its Z axis the face's outward
/// normal and its X axis the body's X axis laid onto the plane (its Y axis when X is nearly normal to the face), and the sheet thickness
/// measured from the face to the skin opposite it.
/// </summary>
public sealed record SheetMetalFormFace(RigidTransform3d Plane,double ThicknessMm);

/// <summary>Reads the face a forming tool is placed on.</summary>
public interface ISheetMetalFormFaceReader
{
    /// <summary>
    /// The face <paramref name="fullTopologyIndex"/> of <paramref name="geometry"/>, which must be planar with the sheet's other skin
    /// parallel to it. Refused with the reason otherwise.
    /// </summary>
    Task<SheetMetalFormFace> ReadFormFaceAsync(GeometryAssetRef geometry,int fullTopologyIndex,string fingerprint,IAssetStore assets,CancellationToken token=default);
    /// <summary>
    /// Whether the source of <paramref name="recipe"/> still has a planar face in the recipe's plane, facing the same way, that holds
    /// every point of the form: the face it was placed on, found again after the model changed. A recompute leaves the form stale when not.
    /// </summary>
    Task<bool> HasFormFaceAsync(Cadoryx.Db.Features.SheetMetalFormRecipe recipe,IAssetStore assets,CancellationToken token=default);
}
