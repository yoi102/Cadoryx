using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

public interface IFaceEditResolver
{
    Task<Vector3d> InspectPlanarFaceAsync(DocumentSnapshot snapshot,ExactTopologySelection face,IAssetStore assets,CancellationToken token=default);
    Task ConfirmFaceEditRecipeAsync(GeometryRecipe recipe,IAssetStore assets,CancellationToken token=default);
}
