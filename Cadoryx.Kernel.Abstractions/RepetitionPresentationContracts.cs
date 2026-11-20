using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Abstractions;

public interface IRepetitionPresentationVerifier
{
    Task ConfirmRepetitionPresentationAsync(FeatureDefinition feature,IAssetStore assets,CancellationToken cancellationToken=default);
}
