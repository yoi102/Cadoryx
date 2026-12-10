using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Drawings;

/// <summary>
/// 2026-12-10: a stepped or aligned section (see <see cref="DrawingSectionPaths"/>): the material each cutting segment cuts in its own
/// band, moved (stepped) or turned (aligned) onto the plane at <paramref name="offsetMm"/> along <paramref name="normal"/> (the plane of the
/// first segment), its outline where the joined cut ends and its hatching, projected towards the viewer along the normal. Refused, with the
/// reason, when a cutting segment misses every part.
/// </summary>
public interface ISectionPathDrawingKernel
{
    Task<DrawingProjectionResult> ProjectSectionPathAsync(IReadOnlyList<GeometryInstance> instances,DrawingSectionPath path,Vector3d normal,
        double offsetMm,IAssetStore assets,CancellationToken token=default,IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null);
}
