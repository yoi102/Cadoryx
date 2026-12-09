using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>
/// The copies of a feature pattern as the kernel places them: the reference point of the seeds (for a fill of standard shapes, the grid's
/// origin) and every copy, those left out by hand included; each copy's place is its motion applied to the reference point.
/// </summary>
public sealed record FeaturePatternLayout(Vector3d Anchor,IReadOnlyList<PatternInstance> Instances);

/// <summary>
/// Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (2026-12-09): the copies of a feature pattern for its editor, which lists them to be left
/// out and finds the one clicked in the view. A fill's copies are those that fit its region, which only the kernel can tell.
/// </summary>
public interface IFeaturePatternResolver
{
    Task<FeaturePatternLayout> ResolveFeaturePatternAsync(FeaturePatternRecipe recipe,IAssetStore assets,CancellationToken token=default);
}
