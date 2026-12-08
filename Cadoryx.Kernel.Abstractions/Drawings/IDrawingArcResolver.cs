using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Drawings;

/// <summary>
/// 2026-12-09: the angle a circular edge sweeps, read from the exact BRep (the edge's parameter range on its circle), for arc
/// length dimensions: the length is the radius times this angle, nothing measured on the drawn polyline.
/// </summary>
public interface IDrawingArcResolver
{
    /// <summary>The sweep of <paramref name="arc"/> (a circular edge datum on the current body) in radians; refused when the BRep has changed.</summary>
    Task<double> ResolveArcSweepAsync(DocumentSnapshot document,AssemblyDatumReference arc,IAssetStore assets,CancellationToken token=default);
}
