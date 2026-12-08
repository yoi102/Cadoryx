using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// P10 (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md): the feature that made a face of a body, so that double-clicking the face edits that
/// feature as in other CAD programs, and not only the last feature of the body.
/// </summary>
public interface IFaceOriginResolver
{
    /// <summary>
    /// The face of the body nearest to the point (in the body's own coordinates), followed back through the features that led to the body:
    /// the first of them, oldest first, whose result has a face through the same point facing the same way. Null when the point is on no face
    /// of the body.
    /// </summary>
    Task<FeatureId?> FindFaceOriginAsync(DocumentSnapshot document,BodyId body,Vector3d localPoint,IAssetStore assets,CancellationToken token=default);
}
