using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Kernel.Abstractions.Drawings;

public interface IDrawingPlanarSizeResolver
{
    Task<DrawingPlanarSizeEvidence> ResolveDrawingPlanarSizeAsync(DocumentSnapshot document,DrawingTopologyReference source,
        DrawingTopologyReference opposite,bool internalWidth,IAssetStore assets,CancellationToken token=default);
}
