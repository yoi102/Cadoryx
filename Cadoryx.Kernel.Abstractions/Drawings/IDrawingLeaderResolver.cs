using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Kernel.Abstractions.Drawings;

/// <summary>
/// 2026-12-10: how a click on a view finds where a leader ends: on an edge (or its vertex) near the line through the click
/// (<see cref="Line"/>, a click on a drawn line), on the face the line first meets (<see cref="Area"/>, a click within the view),
/// or on the face nearest the point of a section's cutting plane (<see cref="Cut"/>, a click on a section view's cut).
/// </summary>
public enum DrawingLeaderPickMode { Line,Area,Cut }

/// <summary>
/// 2026-12-10: where a leader ends on a body: the face or edge, the end of it or the fractions of its parameter ranges, the point
/// in the body's coordinates and its depth along the line it was picked with (larger is nearer the viewer).
/// </summary>
public sealed record DrawingLeaderPick(DrawingTopologyReference Target,DrawingLeaderEnd End,double U,double V,Vector3d Point,double Depth);

/// <summary>2026-12-10: the kernel's part of the leaders of sheet notes: finding their ends on the BRep and evaluating them again.</summary>
public interface IDrawingLeaderResolver
{
    /// <summary>
    /// The end of a leader on the body of <paramref name="source"/> along the line through <paramref name="origin"/> in
    /// <paramref name="direction"/> (towards the viewer), both in the body's coordinates, within <paramref name="reachMm"/> of it;
    /// null when nothing of the body is there.
    /// </summary>
    Task<DrawingLeaderPick?> PickDrawingLeaderEndAsync(DocumentSnapshot document,DrawingSource source,Vector3d origin,Vector3d direction,
        double reachMm,DrawingLeaderPickMode mode,IAssetStore assets,CancellationToken token=default);
    /// <summary>The point of <paramref name="end"/> at <paramref name="u"/>, <paramref name="v"/> on the current <paramref name="target"/>, in the body's coordinates.</summary>
    Task<Vector3d> EvaluateDrawingLeaderEndAsync(DocumentSnapshot document,DrawingTopologyReference target,DrawingLeaderEnd end,double u,double v,
        IAssetStore assets,CancellationToken token=default);
}
