using Cadoryx.Db;

namespace Cadoryx.Rendering;

public enum DatumGlyphKind { Plane=0, Axis=1, Point=2 }
/// <summary>
/// How a datum is drawn: as it is, frozen (its source gone, grey), or as the datum tool's preview (orange, over the model). 2026-12-10 (Convert
/// to Sheet Metal): <see cref="Marked"/> (red) and <see cref="Fixed"/> (green), over the model as the preview is, mark the edges that become
/// rips and the outline of the fixed face while the tool runs; its bend edges are drawn as the preview.
/// </summary>
public enum DatumGlyphState { Current=0, Stale=1, Preview=2, Marked=3, Fixed=4 }
/// <summary>
/// A datum drawn in the view (2026-12-09, step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5): a plane as a square of <see cref="Size"/> in its
/// frame's XY plane round the frame's origin, an axis as a line of <see cref="Size"/> along the frame's Z through it, a point as a small mark
/// at it. In world coordinates, one glyph for each instance of the datum's part.
/// </summary>
public sealed record DatumGlyph(DatumGlyphKind Kind,RigidTransform3d Frame,double Size,DatumGlyphState State=DatumGlyphState.Current);
