using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Kernel.Abstractions.Drawings;

public interface IDrawingHoleResolver
{
    Task<DrawingHoleEvidence> ResolveDrawingHoleAsync(DocumentSnapshot document,DrawingTopologyReference shaft,
        IAssetStore assets,CancellationToken token=default);
}
