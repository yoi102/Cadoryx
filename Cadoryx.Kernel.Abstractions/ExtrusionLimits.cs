using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

public sealed record ExactPlanarLimit(ExactTopologySelection Selection,GeometryAssetRef Geometry);
public interface IExtrusionLimitResolver
{
    Task<IReadOnlyList<ExactPlanarLimit>> EnumeratePlanarLimitsAsync(DocumentSnapshot document,IAssetStore assets,CancellationToken token=default);
}
