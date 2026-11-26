using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>A face of a body written exactly as one B-spline surface; <paramref name="Face"/> is its full topology index.</summary>
public sealed record SweepSupportFace(int Face,string Kind,SweepSupportSurface Surface);
/// <summary>Copies faces of a body as freeform sweep supports. A face that has no exact B-spline form (an approximated offset) is left out.</summary>
public interface ISweepSupportReader
{
    Task<IReadOnlyList<SweepSupportFace>> ReadSupportFacesAsync(GeometryAssetRef body,IAssetStore assets,CancellationToken token=default);
}
