using Cadoryx.Db;
using OCCT;

namespace Cadoryx.Rendering.Occt;

/// <summary>
/// Draws the combined move/rotate gizmo of <see cref="TransformGizmoMath"/>: three axis arrows, three quarter arcs
/// with round knobs and a center ball, kept at a fixed screen size around an anchor point (2026-12-04: the small squares
/// where the arcs met the axes are gone, at the user's request).
/// The parts are display-only (no AIS selection), so they never reach model picking; hit testing is done in screen
/// space by <see cref="Hit"/>.
/// </summary>
public sealed class ViewerTransformGizmo : IDisposable
{
    // The red, green and blue of the axes in the corner and of the origin, as they show on screen (2026-12-03: written as
    // linear values they showed as pink, pale green and pale blue).
    private static readonly ViewerColor[] AxisColors = [ViewerColor.FromSrgb(0.95, 0.33, 0.36), ViewerColor.FromSrgb(0.20, 0.75, 0.45), ViewerColor.FromSrgb(0.25, 0.52, 0.98)];
    private static readonly ViewerColor CenterColor = ViewerColor.FromSrgb(0.86, 0.88, 0.92);
    private const double LineWidth = 4.0;

    private readonly NativeViewer viewer;
    private readonly List<(TransformGizmoPart Part, Handle_AIS_Shape Shape, ViewerColor Color)> parts = [];
    private TransformGizmoPart? hovered;
    private bool disposed;

    internal ViewerTransformGizmo(NativeViewer viewer, ViewerXyz center) : this(viewer, center, GizmoFrame.Identity) { }

    internal ViewerTransformGizmo(NativeViewer viewer, ViewerXyz center, GizmoFrame frame) : this(viewer, center, frame, 1) { }

    /// <param name="scale">Device pixels per device-independent pixel; the parts are drawn and hit at this size.</param>
    internal ViewerTransformGizmo(NativeViewer viewer, ViewerXyz center, GizmoFrame frame, double scale)
        : this(viewer, center, frame, scale, TransformGizmoParts.All) { }

    /// <param name="shown">The parts drawn and hit: all of them for a part, <see cref="TransformGizmoParts.SectionPlane"/> for a section plane.</param>
    internal ViewerTransformGizmo(NativeViewer viewer, ViewerXyz center, GizmoFrame frame, double scale, TransformGizmoParts shown)
    {
        if (!double.IsFinite(scale) || scale <= 0) throw new ArgumentOutOfRangeException(nameof(scale));
        this.viewer = viewer;
        Scale = scale;
        Center = center;
        Frame = frame;
        Parts = shown;
        try
        {
            for (int axis = 0; axis < 3; axis++)
            {
                if (shown.HasFlag(TransformGizmoMath.Arrow(axis))) Add(new(ViewerManipulatorMode.Translation, axis), BuildArrow(axis, scale), AxisColors[axis]);
                if (shown.HasFlag(TransformGizmoMath.Arc(axis))) Add(new(ViewerManipulatorMode.Rotation, axis), BuildArc(axis, scale), AxisColors[axis]);
            }
            if (shown.HasFlag(TransformGizmoParts.Center))
                Add(TransformGizmoPart.Free, BuildSphere(Vector3d.Zero, TransformGizmoMath.CenterRadius * scale), CenterColor);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>The parts this gizmo draws and can be grabbed by.</summary>
    public TransformGizmoParts Parts { get; }
    /// <summary>How many parts are drawn.</summary>
    public int PartCount => parts.Count;
    public ViewerXyz Center { get; private set; }
    /// <summary>Device pixels per device-independent pixel the gizmo is drawn at.</summary>
    public double Scale { get; }
    /// <summary>The gizmo's axes in world coordinates; the arrows and rings are drawn and hit along these.</summary>
    public GizmoFrame Frame { get; private set; }
    public TransformGizmoPart? Hovered => hovered;

    /// <summary>Moves the anchor; the parts keep their screen size.</summary>
    public void SetCenter(ViewerXyz center)
    {
        if (!center.IsFinite) throw new ArgumentOutOfRangeException(nameof(center));
        Ensure();
        // A rotation keeps the anchor; setting the same one again re-made every part's transform persistence on each step.
        if (center.X == Center.X && center.Y == Center.Y && center.Z == Center.Z) return;
        Center = center;
        foreach (var (_, shape, _) in parts) ApplyPersistence(shape);
    }

    /// <summary>Turns the gizmo to new axes; the parts keep their screen size and anchor.</summary>
    public void SetFrame(GizmoFrame frame)
    {
        Ensure();
        Frame = frame;
        foreach (var (_, shape, _) in parts) ApplyOrientation(shape);
    }

    /// <summary>The part under the screen point, if any.</summary>
    public TransformGizmoPart? Hit(int x, int y)
    {
        Ensure();
        var anchor = viewer.WorldToScreen(Center);
        var a = viewer.ScreenToWorld(anchor.X, anchor.Y);
        var b = viewer.ScreenToWorld(anchor.X + 100, anchor.Y);
        double worldPerPixel = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y) + (b.Z - a.Z) * (b.Z - a.Z)) / 100 * Scale;
        if (!double.IsFinite(worldPerPixel) || worldPerPixel <= 0) return null;
        (double X, double Y) Project(Vector3d local)
        {
            local = Frame.ToWorld(local);
            var screen = viewer.WorldToScreen(new(Center.X + local.X * worldPerPixel, Center.Y + local.Y * worldPerPixel, Center.Z + local.Z * worldPerPixel));
            return (screen.X, screen.Y);
        }
        return TransformGizmoMath.Hit(Project, (x, y), Scale, Parts);
    }

    /// <summary>Brightens the hovered part; null clears the hover.</summary>
    public void SetHovered(TransformGizmoPart? part)
    {
        Ensure();
        if (hovered == part) return;
        hovered = part;
        foreach (var (candidate, shape, color) in parts)
        {
            var shown = candidate == part ? new ViewerColor(Lighten(color.Red), Lighten(color.Green), Lighten(color.Blue)) : color;
            using var native = shown.ToNative();
            using var item = shape.Share();
            viewer.Context.SetColor(item.AsAIS_InteractiveObject(), native, false);
        }
        static double Lighten(double channel) => channel + (1 - channel) * 0.45;
    }

    private void Add(TransformGizmoPart part, TopoDS_Shape geometry, ViewerColor color)
    {
        Handle_AIS_Shape? shape = null;
        try
        {
            shape = Handle_AIS_Shape.Create(geometry);
            shape.SetWidth(LineWidth * Scale);
            using (var native = color.ToNative()) shape.SetColor(native);
            ApplyPersistence(shape);
            shape.SetZLayer(NativeViewer.ZLayerTopmost);
            using var item = shape.Share();
            // Display mode 1 = shaded; selection mode -1 keeps the gizmo out of AIS detection entirely.
            viewer.Context.Display(item.AsAIS_InteractiveObject(), 1, -1, false);
            parts.Add((part, shape, color));
            ApplyOrientation(shape);
        }
        catch { shape?.Dispose(); throw; }
        finally { geometry.Dispose(); }
    }

    private void ApplyPersistence(Handle_AIS_Shape shape)
    {
        using var anchor = new gp_Pnt(Center.X, Center.Y, Center.Z);
        using var persistence = Handle_Graphic3d_TransformPers.Create(Graphic3d_TransModeFlags.Graphic3d_TMF_ZoomPers, anchor);
        shape.SetTransformPersistence(persistence);
    }

    // The parts are built on the world axes around the origin; a rotation-only local transformation turns them to the
    // frame before the zoom persistence places them at the anchor.
    private void ApplyOrientation(Handle_AIS_Shape shape)
    {
        using var trsf = new gp_Trsf();
        trsf.SetValues(Frame.X.X, Frame.Y.X, Frame.Z.X, 0, Frame.X.Y, Frame.Y.Y, Frame.Z.Y, 0, Frame.X.Z, Frame.Y.Z, Frame.Z.Z, 0);
        using var location = new TopLoc_Location(trsf);
        using var item = shape.Share();
        viewer.Context.SetLocation(item.AsAIS_InteractiveObject(), location);
    }

    private static gp_Pnt Point(Vector3d v) => new(v.X, v.Y, v.Z);
    private static gp_Dir Direction(Vector3d v) => new(v.X, v.Y, v.Z);

    private static TopoDS_Shape BuildArrow(int axis, double scale)
    {
        var direction = TransformGizmoMath.Axis(axis);
        using var builder = new TopoDS_Builder();
        using var compound = new TopoDS_Compound();
        builder.MakeCompound(compound);
        var root = new TopoDS_Shape(compound);
        using (var from = Point(direction * ((TransformGizmoMath.CenterRadius + 1) * scale)))
        using (var to = Point(direction * (TransformGizmoMath.ShaftLength * scale)))
        using (var shaft = new BRepBuilderAPI_MakeEdge(from, to))
        using (var edge = shaft.Edge())
            builder.Add(root, edge);
        using (var origin = Point(direction * (TransformGizmoMath.ShaftLength * scale)))
        using (var dir = Direction(direction))
        using (var frame = new gp_Ax2(origin, dir))
        using (var cone = new BRepPrimAPI_MakeCone(frame, TransformGizmoMath.ConeRadius * scale, 0, (TransformGizmoMath.ArrowLength - TransformGizmoMath.ShaftLength) * scale))
        using (var solid = cone.Shape())
            builder.Add(root, solid);
        return root;
    }

    private static TopoDS_Shape BuildArc(int axis, double scale)
    {
        var (from, _) = TransformGizmoMath.ArcAxes(axis);
        using var builder = new TopoDS_Builder();
        using var compound = new TopoDS_Compound();
        builder.MakeCompound(compound);
        var root = new TopoDS_Shape(compound);
        using (var origin = new gp_Pnt(0, 0, 0))
        using (var normal = Direction(TransformGizmoMath.Axis(axis)))
        using (var start = Direction(TransformGizmoMath.Axis(from)))
        using (var frame = new gp_Ax2(origin, normal, start))
        using (var circle = new gp_Circ(frame, TransformGizmoMath.ArcRadius * scale))
        using (var arc = new BRepBuilderAPI_MakeEdge(circle, 0, Math.PI / 2))
        using (var edge = arc.Edge())
            builder.Add(root, edge);
        using (var knob = BuildSphere(TransformGizmoMath.KnobCenter(axis) * scale, TransformGizmoMath.KnobRadius * scale))
            builder.Add(root, knob);
        return root;
    }

    private static TopoDS_Shape BuildSphere(Vector3d center, double radius)
    {
        using var point = Point(center);
        using var sphere = new BRepPrimAPI_MakeSphere(point, radius);
        return sphere.Shape();
    }

    private void Ensure() { viewer.EnsureThread(); ObjectDisposedException.ThrowIf(disposed, this); }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var (_, shape, _) in parts)
        {
            try
            {
                if (!viewer.IsDisposed)
                {
                    using var item = shape.Share();
                    viewer.Context.Remove(item.AsAIS_InteractiveObject(), false);
                }
            }
            finally { shape.Dispose(); }
        }
        parts.Clear();
    }
}
