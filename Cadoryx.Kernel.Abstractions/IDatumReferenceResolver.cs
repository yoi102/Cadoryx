using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// 2026-12-09 (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): model vertices, edges and faces picked for datums built from references,
/// and the native answers for constructions on freeform or bounded model topology.
/// </summary>
public interface IDatumReferenceResolver
{
    /// <summary>
    /// The vertex, edge or face <paramref name="fullTopologyIndex"/> of a body picked in the main view, as evidence pinned to the exact
    /// result of the feature that made the body (<see cref="ExactDatumGeometry.Reference"/>); a body that is not a feature's current result is refused.
    /// </summary>
    Task<ExactDatumGeometry> ResolveDatumReferenceAsync(DocumentSnapshot document,OccurrencePath path,BodyId body,int fullTopologyIndex,
        string fingerprint,IAssetStore assets,CancellationToken token=default);
    /// <summary>Works out a construction that needs the native shape (see <see cref="DatumReferences.NeedsNative"/>), before Reverse.</summary>
    Task<DatumNativeEvaluation> EvaluateDatumConstructionAsync(DatumConstruction construction,IAssetStore assets,CancellationToken token=default);
    /// <summary>Checks a construction's kept native answer against its original assets.</summary>
    Task ConfirmDatumConstructionAsync(DatumConstruction construction,IAssetStore assets,CancellationToken token=default);
}
