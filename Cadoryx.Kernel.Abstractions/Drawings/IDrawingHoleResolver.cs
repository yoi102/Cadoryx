using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Drawings;

public interface IDrawingHoleResolver
{
    Task<DrawingHoleEvidence> ResolveDrawingHoleAsync(DocumentSnapshot document,DrawingTopologyReference shaft,
        IAssetStore assets,CancellationToken token=default);
}
