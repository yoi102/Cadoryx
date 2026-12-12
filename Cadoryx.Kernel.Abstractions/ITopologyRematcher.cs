using Cadoryx.Db;
using Cadoryx.Db.History;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// Unambiguous geometric/topological re-matcher for parametric rebuilds (Checkpoint F).
/// Re-matches a face or edge selection from an earlier solid revision onto an updated solid revision
/// only when a single unique candidate satisfies strict surface/curve type, normal/axis, adjacent face,
/// and relative bounding-box invariants; otherwise returns null so the caller honestly freezes stale state.
/// </summary>
public interface ITopologyRematcher
{
    Task<ExactTopologySelection?> RematchAsync(
        DocumentId documentId,
        FeatureId featureId,
        GeometryAssetRef oldSource,
        GeometryAssetRef newSource,
        ExactTopologySelection oldSelection,
        IAssetStore assets,
        CancellationToken token = default);
}
