using OCCT;

namespace Cadoryx.Rendering.Occt;

public sealed partial class NativeViewer
{
    private Handle_AIS_ViewCube? viewCube;
    private Handle_AIS_Shape? viewCubeLeftArrow, viewCubeRightArrow;
    private double viewCubeIdleTransparency = 0.3;
    private bool viewCubeHovered;

    private static V3d_TypeOfOrientation ToOrientation(ViewerProjection projection) => projection switch
    {
        ViewerProjection.Front => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Front,
        ViewerProjection.Back => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Back,
        ViewerProjection.Top => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Top,
        ViewerProjection.Bottom => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Bottom,
        ViewerProjection.Left => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Left,
        ViewerProjection.Right => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Right,
        ViewerProjection.Axonometric => V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_AxoRight,
        _ => throw new ArgumentOutOfRangeException(nameof(projection), "The viewer projection is outside the supported range.")
    };

    public void SetProjection(ViewerProjection projection)
    {
        var orientation = ToOrientation(projection);
        EnsureThread();
        view.SetProj(orientation);
        SyncViewCubeRollArrows();
    }

    public ViewerCameraState GetProjectionTargetCamera(ViewerProjection projection)
    {
        var orientation = ToOrientation(projection);
        EnsureThread();
        return TargetCameraWithoutDisplayChange(orientation);
    }

    public void SetCubeOrientation(ViewerCubeOrientation orientation)
    {
        if (!Enum.IsDefined(orientation)) throw new ArgumentOutOfRangeException(nameof(orientation));
        EnsureThread();
        view.SetProj((V3d_TypeOfOrientation)(int)orientation);
        SyncViewCubeRollArrows();
    }

    public ViewerCameraState GetCubeTargetCamera(ViewerCubeOrientation orientation)
    {
        if (!Enum.IsDefined(orientation)) throw new ArgumentOutOfRangeException(nameof(orientation));
        EnsureThread();
        return TargetCameraWithoutDisplayChange((V3d_TypeOfOrientation)(int)orientation);
    }

    /// <summary>Works on a detached camera copy; Handle_V3d_View::SetProj would touch the displayed view.</summary>
    private ViewerCameraState TargetCameraWithoutDisplayChange(V3d_TypeOfOrientation orientation)
    {
        using var axis = V3d.GetProjAxis(orientation);
        double ax = axis.X(), ay = axis.Y(), az = axis.Z();
        (double X, double Y, double Z) referenceUp = az > 0.999 ? (0, 1, 0) : az < -0.999 ? (0, -1, 0) : (0, 0, 1);
        double dot = referenceUp.X * ax + referenceUp.Y * ay + referenceUp.Z * az;
        using var current = view.Camera();
        using var preview = Handle_Graphic3d_Camera.Create(current);
        using var direction = new gp_Dir(-ax, -ay, -az);
        preview.SetDirection(direction);
        using var up = new gp_Dir(referenceUp.X - ax * dot, referenceUp.Y - ay * dot, referenceUp.Z - az * dot);
        preview.SetUp(up);
        using var eye = preview.Eye();
        using var center = preview.Center();
        using var actualUp = preview.Up();
        return new(new(eye.X(), eye.Y(), eye.Z()), new(center.X(), center.Y(), center.Z()),
            new(actualUp.X(), actualUp.Y(), actualUp.Z()), new(ax, ay, az));
    }

    public void SetViewCubeVisible(bool visible)
    {
        EnsureThread();
        if (visible)
        {
            if (viewCube is null)
            {
                viewCube = MakeViewCube();
                viewCubeLeftArrow = MakeViewCubeRollArrow(true);
                viewCubeRightArrow = MakeViewCubeRollArrow(false);
                ApplyViewCubeHover();
            }
            viewCubeLeftArrow ??= MakeViewCubeRollArrow(true);
            viewCubeRightArrow ??= MakeViewCubeRollArrow(false);
            using (var cube = viewCube.Share()) context.Display(cube.AsAIS_InteractiveObject(), false);
            SyncViewCubeRollArrows();
        }
        else if (viewCube is not null)
        {
            using (var cube = viewCube.Share()) context.Remove(cube.AsAIS_InteractiveObject(), false);
            foreach (var arrow in Arrows()) { using var item = arrow.Share(); context.Remove(item.AsAIS_InteractiveObject(), false); }
        }
        view.Redraw();
    }

    public void SetViewCubeAppearance(ViewerCubeAppearance appearance)
    {
        ArgumentNullException.ThrowIfNull(appearance);
        foreach (var value in new[] { appearance.Front, appearance.Back, appearance.Left, appearance.Right, appearance.Top, appearance.Bottom, appearance.FontFamily })
            if (string.IsNullOrEmpty(value) || System.Text.Encoding.UTF8.GetByteCount(value) > 64)
                throw new ArgumentException("View cube text must contain 1..64 UTF-8 bytes.", nameof(appearance));
        if (!double.IsFinite(appearance.FontHeight) || appearance.FontHeight is < 8 or > 30
            || !double.IsFinite(appearance.IdleTransparency) || appearance.IdleTransparency is < 0 or > 0.9)
            throw new ArgumentOutOfRangeException(nameof(appearance), "View cube font height or idle transparency is invalid.");
        EnsureThread();
        viewCube ??= MakeViewCube();
        void Side(V3d_TypeOfOrientation side, string text) { using var label = new TCollection_AsciiString(text); viewCube.SetBoxSideLabel(side, label); }
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Front, appearance.Front);
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Back, appearance.Back);
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Left, appearance.Left);
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Right, appearance.Right);
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Top, appearance.Top);
        Side(V3d_TypeOfOrientation.V3d_TypeOfOrientation_Zup_Bottom, appearance.Bottom);
        using (var font = new TCollection_AsciiString(appearance.FontFamily)) viewCube.SetFont(font);
        viewCube.SetFontHeight(appearance.FontHeight);
        viewCubeIdleTransparency = appearance.IdleTransparency;
        viewCubeLeftArrow ??= MakeViewCubeRollArrow(true);
        viewCubeRightArrow ??= MakeViewCubeRollArrow(false);
        ApplyViewCubeHover();
    }

    public void SetViewCubeHovered(bool hovered)
    {
        EnsureThread();
        if (viewCubeHovered == hovered) return;
        viewCubeHovered = hovered;
        ApplyViewCubeHover();
    }

    public ViewerCubeOrientation? HitViewCube(int x, int y) => HitViewCubeControl(x, y)?.Orientation;

    /// <summary>Detects cube faces/edges/corners and the two roll arrows only in the cube corner of the window.</summary>
    public ViewerCubeHit? HitViewCubeControl(int x, int y)
    {
        EnsureThread();
        if (viewCube is null) return null;
        using (var cube = viewCube.Share()) if (!context.IsDisplayed(cube.AsAIS_InteractiveObject())) return null;
        int width = 0, height = 0;
        window.Size(ref width, ref height);
        // Keep ordinary model clicks out of AIS detection; the cube occupies only this corner.
        if (x < Math.Max(0, width - 190) || x >= width || y < 0 || y >= Math.Min(height, 190)) return null;
        context.MoveTo(x, y, view, false);
        if (!context.HasDetected()) return null;
        using var owner = context.DetectedOwner();
        var cubeOwner = Handle_AIS_ViewCubeOwner.DownCast(owner);
        if (!cubeOwner.IsNull())
        {
            using var selectable = cubeOwner.Selectable();
            using var cubeSelectable = viewCube.Share();
            if (selectable.IsSameHandle(cubeSelectable.AsSelectMgr_SelectableObject()))
            {
                int action = (int)cubeOwner.MainOrientation();
                return action is >= 0 and <= 25 ? new ViewerCubeHit((ViewerCubeOrientation)action, ViewerCubeTurn.None) : null;
            }
        }
        using var detected = context.DetectedInteractive();
        if (viewCubeLeftArrow is not null) { using var left = viewCubeLeftArrow.Share(); if (detected.IsSameHandle(left.AsAIS_InteractiveObject())) return new(null, ViewerCubeTurn.Left); }
        if (viewCubeRightArrow is not null) { using var right = viewCubeRightArrow.Share(); if (detected.IsSameHandle(right.AsAIS_InteractiveObject())) return new(null, ViewerCubeTurn.Right); }
        return null;
    }

    private IEnumerable<Handle_AIS_Shape> Arrows()
    {
        if (viewCubeLeftArrow is not null) yield return viewCubeLeftArrow;
        if (viewCubeRightArrow is not null) yield return viewCubeRightArrow;
    }

    private static Handle_AIS_ViewCube MakeViewCube()
    {
        var cube = Handle_AIS_ViewCube.Create();
        try
        {
            cube.SetAutoStartAnimation(false);
            cube.SetSize(44.0);
            cube.SetDrawAxes(false);
            // Flat, quiet cube: one face color, thin edge/corner bands instead of wide chamfers.
            // Edges and corners stay drawn and selectable so the 20 oblique orientations remain clickable;
            // the minimum sizes keep those bands wide enough to hit.
            cube.SetBoxFacetExtension(3.0);
            cube.SetBoxEdgeGap(0.0);
            cube.SetBoxEdgeMinSize(3.0);
            cube.SetBoxCornerMinSize(3.0);
            cube.SetRoundRadius(0.06);
            using (var face = new Quantity_Color(0.76, 0.80, 0.86, Quantity_TypeOfColor.Quantity_TOC_RGB)) cube.SetBoxColor(face);
            using (var inner = new Quantity_Color(0.58, 0.62, 0.69, Quantity_TypeOfColor.Quantity_TOC_RGB)) cube.SetInnerColor(inner);
            using var offset = new NCollection_Vec2_int_(82, 82);
            using var persistence = Handle_Graphic3d_TransformPers.Create(Graphic3d_TransModeFlags.Graphic3d_TMF_TriedronPers,
                Aspect_TypeOfTriedronPosition.Aspect_TOTP_RIGHT_UPPER, offset);
            cube.SetTransformPersistence(persistence);
            return cube;
        }
        catch { cube?.Dispose(); throw; }
    }

    private static Handle_AIS_Shape MakeViewCubeRollArrow(bool left)
    {
        const double radius = 20.0;
        double cx = left ? 12.0 : 35.0, cy = left ? 30.0 : 10.0;
        double start = (left ? 30.0 : 65.0) * Math.PI / 180.0, sweep = (left ? 45.0 : -45.0) * Math.PI / 180.0;
        (double X, double Y) Point(double angle) => (cx + radius * Math.Cos(angle), cy + radius * Math.Sin(angle));
        using var builder = new TopoDS_Builder();
        using var compound = new TopoDS_Compound();
        builder.MakeCompound(compound);
        using var root = new TopoDS_Shape(compound);
        void Edge((double X, double Y) a, (double X, double Y) b)
        {
            using var from = new gp_Pnt(a.X, a.Y, 0); using var to = new gp_Pnt(b.X, b.Y, 0);
            using var maker = new BRepBuilderAPI_MakeEdge(from, to);
            using var edge = maker.Edge();
            builder.Add(root, edge);
        }
        for (int index = 0; index < 22; index++)
            Edge(Point(start + sweep * index / 22.0), Point(start + sweep * (index + 1) / 22.0));
        double end = start + sweep;
        var tip = Point(end);
        double sign = left ? 1.0 : -1.0;
        double tx = -Math.Sin(end) * sign, ty = Math.Cos(end) * sign;
        double nx = -ty, ny = tx;
        Edge(tip, (tip.X - 8.0 * tx + 4.0 * nx, tip.Y - 8.0 * ty + 4.0 * ny));
        Edge(tip, (tip.X - 8.0 * tx - 4.0 * nx, tip.Y - 8.0 * ty - 4.0 * ny));
        var arrow = Handle_AIS_Shape.Create(root);
        try
        {
            using var offset = new NCollection_Vec2_int_(82, 82);
            using var persistence = Handle_Graphic3d_TransformPers.Create(Graphic3d_TransModeFlags.Graphic3d_TMF_2d,
                Aspect_TypeOfTriedronPosition.Aspect_TOTP_RIGHT_UPPER, offset);
            arrow.SetTransformPersistence(persistence);
            arrow.SetZLayer(ZLayerTopOsd);
            using (var color = new Quantity_Color(0.96, 0.97, 1.0, Quantity_TypeOfColor.Quantity_TOC_RGB)) arrow.SetColor(color);
            arrow.SetWidth(3.0);
            using var hover = Handle_Prs3d_Drawer.Create();
            hover.SetMethod(Aspect_TypeOfHighlightMethod.Aspect_TOHM_COLOR);
            using (var color = new Quantity_Color(1.0, 0.72, 0.12, Quantity_TypeOfColor.Quantity_TOC_RGB)) hover.SetColor(color);
            hover.SetZLayer(ZLayerTopOsd);
            arrow.SetDynamicHilightAttributes(hover);
            return arrow;
        }
        catch { arrow?.Dispose(); throw; }
    }

    private void ApplyViewCubeHover()
    {
        if (viewCube is null) return;
        double transparency = viewCubeHovered ? 0.0 : viewCubeIdleTransparency;
        viewCube.SetBoxTransparency(transparency);
        using (var text = viewCubeHovered ? new Quantity_Color(0.10, 0.16, 0.24, Quantity_TypeOfColor.Quantity_TOC_RGB)
                   : new Quantity_Color(0.30, 0.35, 0.42, Quantity_TypeOfColor.Quantity_TOC_RGB))
            viewCube.SetTextColor(text);
        foreach (var arrow in Arrows())
        {
            using var color = viewCubeHovered ? new Quantity_Color(0.96, 0.97, 1.0, Quantity_TypeOfColor.Quantity_TOC_RGB)
                : new Quantity_Color(0.63, 0.68, 0.75, Quantity_TypeOfColor.Quantity_TOC_RGB);
            arrow.SetColor(color);
            arrow.SetTransparency(transparency);
        }
        using var cube = viewCube.Share();
        if (!context.IsDisplayed(cube.AsAIS_InteractiveObject())) return;
        context.Redisplay(cube.AsAIS_InteractiveObject(), false);
        foreach (var arrow in Arrows())
        {
            using var item = arrow.Share();
            if (context.IsDisplayed(item.AsAIS_InteractiveObject())) context.Redisplay(item.AsAIS_InteractiveObject(), false);
        }
        view.Redraw();
    }

    private void SyncViewCubeRollArrows()
    {
        if (viewCube is null) return;
        using (var cube = viewCube.Share()) if (!context.IsDisplayed(cube.AsAIS_InteractiveObject())) return;
        double x = 0, y = 0, z = 0;
        view.Proj(ref x, ref y, ref z);
        double length = Math.Sqrt(x * x + y * y + z * z);
        bool onFace = length > 0 && Math.Max(Math.Abs(x), Math.Max(Math.Abs(y), Math.Abs(z))) / length >= 0.9995;
        foreach (var arrow in Arrows())
        {
            var item = arrow;
            bool displayed = context.IsDisplayed(item.AsAIS_InteractiveObject());
            if (onFace && !displayed) context.Display(item.AsAIS_InteractiveObject(), false);
            else if (!onFace && displayed) context.Remove(item.AsAIS_InteractiveObject(), false);
        }
    }

    internal void SyncCubeAfterCameraChange() => SyncViewCubeRollArrows();

    private void ReleaseViewCube()
    {
        viewCube?.Dispose(); viewCube = null;
        viewCubeLeftArrow?.Dispose(); viewCubeLeftArrow = null;
        viewCubeRightArrow?.Dispose(); viewCubeRightArrow = null;
    }
}
