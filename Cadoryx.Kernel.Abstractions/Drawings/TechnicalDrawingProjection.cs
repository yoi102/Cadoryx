using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;

namespace Cadoryx.Kernel.Abstractions.Drawings;

public sealed record DrawingProjectionResult(ImmutableArray<DrawingStroke> Strokes,
    Point2d Minimum,Point2d Maximum);

/// <summary>Explicit source-aligned line family; spacing is in projected model millimeters.</summary>
public sealed record SectionHatchPattern(double AngleDegrees,double SpacingMm,bool Enabled=true);

/// <summary>True BRep hidden-line projection. Consumers retain only 2D drawing data.</summary>
public interface ITechnicalDrawingKernel
{
    /// <param name="sectionHatchSpacingMm">Spacing in projected model millimeters; callers convert the desired paper spacing by the view scale.</param>
    Task<DrawingProjectionResult> ProjectAsync(IReadOnlyList<GeometryInstance> instances,
        DrawingViewKind kind,Vector3d? sectionNormal,double sectionOffsetMm,
        IAssetStore assets,CancellationToken token=default,double sectionHatchSpacingMm=2.5,
        IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null);
}

/// <summary>Owned independent native computation. Must never call the invoking
/// kernel's serial queue; cancellation must stop the owned native operation.</summary>
public interface INativeDrawingExecutor:ITechnicalDrawingKernel{}

/// <summary>
/// Broken-out section: a projection along <paramref name="direction"/> with the material inside the circle
/// (<paramref name="center"/>, <paramref name="radius"/>, in the projected plane) removed on the viewer's side of the plane
/// at <paramref name="depthMm"/> along the direction, and the cut face hatched. With <paramref name="boundary"/> (a closed polygon in the projected
/// plane) the material inside that outline is removed instead of the circle.
/// </summary>
public interface IBrokenOutDrawingKernel
{
    Task<DrawingProjectionResult> ProjectBrokenOutAsync(IReadOnlyList<GeometryInstance> instances,Vector3d direction,double depthMm,
        Point2d center,double radius,IAssetStore assets,CancellationToken token=default,IReadOnlyList<SectionHatchPattern>? sectionHatchPatterns=null,
        IReadOnlyList<Point2d>? boundary=null);
}
