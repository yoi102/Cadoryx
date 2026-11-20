using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Drawings;

namespace Cadoryx.Kernel.Abstractions.Drawings;

public interface IDrawingSizeResolver
{
    Task<DrawingCylinderSizeEvidence> ResolveDrawingCylinderSizeAsync(DocumentSnapshot document,DrawingTopologyReference source,
        IAssetStore assets,CancellationToken token=default);
}
