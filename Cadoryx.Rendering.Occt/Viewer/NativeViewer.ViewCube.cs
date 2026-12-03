using OCCT;

namespace Cadoryx.Rendering.Occt;

public sealed partial class NativeViewer
{
    private Handle_AIS_ViewCube? viewCube;
    private Handle_AIS_Shape? viewCubeLeftArrow, viewCubeRightArrow;
    private double viewCubeIdleTransparency = 0.08;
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
        // Leaving the cube takes its part's highlight away too (the detection above the model may not run again).
        if (!hovered) context.ClearDetected(false);
        ApplyViewCubeHover();
    }

    /// <summary>
    /// Draws the highlight of the cube part under the mouse. <see cref="HitViewCubeControl"/> detects it without drawing,
    /// and nothing drew it afterwards, so the cube never showed which face, edge or corner a click would take (2026-12-02).
    /// </summary>
    public void ShowViewCubeHighlight() { EnsureThread(); view.RedrawImmediate(); }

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

    // 2026-12-02 ("ViewCube的太丑了"): the cube was 44 px of flat grey with grey labels (one face's label could not be read),
    // and the roll arrows were short broken strokes; it became larger, evenly lit and rounded, with smooth roll arrows.
    // 2026-12-03 ("样式年轻一点", then a picture of the cube wanted): its colours had been given as linear RGB, which OCCT
    // shows lighter, so it looked washed out. Now, as in the picture: dark slate faces lit from the upper left by a light of
    // the cube's own (the top lightest, the right darkest, whatever the scene's lights are), thin light outlines along the
    // edges (still the bands that turn the view to an edge or corner), light labels, the part under the mouse in blue, and
    // red, green and blue axes from the cube's lower corner with their letters.
    private const double CubeSize = 54.0;
    private const int CubeOffset = 92;
    private static Quantity_Color Rgb(double r, double g, double b) => new(r, g, b, Quantity_TypeOfColor.Quantity_TOC_sRGB);
    private static Quantity_Color CubeFace() => Rgb(0.278, 0.337, 0.424);      // #47566C, the top face fully lit
    private static Quantity_Color CubeOutline() => Rgb(0.471, 0.553, 0.659);   // #788DA8
    private static Quantity_Color CubeLabel() => Rgb(0.863, 0.910, 0.980);     // #DCE8FA
    private static Quantity_Color CubeHover() => Rgb(0.212, 0.498, 0.933);     // #367FEE
    private int viewCubeLayer = int.MinValue;

    // A layer of the cube's own, drawn over the model, with its own light: an even ambient part and a key light from the
    // upper left, fixed to the camera, so that the three faces in view read as top (light), front and right (dark).
    private int ViewCubeLayer()
    {
        if (viewCubeLayer != int.MinValue) return viewCubeLayer;
        using var settings = new Graphic3d_ZLayerSettings();
        // An immediate layer, as OCCT's own top layers are: the highlight of the part under the mouse is drawn into it and is
        // shown by an immediate redraw only. In an ordinary layer it never appeared (2026-12-03, "光标碰到要对应位置高亮").
        settings.SetImmediate(true);
        settings.SetEnableDepthTest(true);
        settings.SetEnableDepthWrite(true);
        settings.SetClearDepth(true);
        using var lights = Handle_Graphic3d_LightSet.Create();
        using (var ambient = Handle_Graphic3d_CLight.Create(Graphic3d_TypeOfLightSource.Graphic3d_TypeOfLightSource_Ambient))
        {
            ambient.SetIntensity(1.0f);
            lights.Add(ambient);
        }
        using (var key = Handle_Graphic3d_CLight.Create(Graphic3d_TypeOfLightSource.Graphic3d_TypeOfLightSource_Directional))
        {
            key.SetHeadlight(true);
            using (var direction = new gp_Dir(0.45, -0.75, -0.48)) key.SetDirection(direction);
            key.SetIntensity(1.0f);
            lights.Add(key);
        }
        settings.SetLights(lights);
        int id = ZLayerDefault;
        v3d.InsertLayerAfter(ref id, settings, ZLayerTopmost);
        viewCubeLayer = id;
        return id;
    }

    private Handle_AIS_ViewCube MakeViewCube()
    {
        var cube = Handle_AIS_ViewCube.Create();
        try
        {
            cube.SetAutoStartAnimation(false);
            cube.SetSize(CubeSize);
            // Narrow bands: they draw the outlines, and are still each an oblique view to click.
            cube.SetBoxFacetExtension(3.0);
            cube.SetBoxEdgeGap(0.0);
            cube.SetBoxEdgeMinSize(3.5);
            cube.SetBoxCornerMinSize(3.5);
            cube.SetRoundRadius(0.08);
            using (var face = CubeFace()) cube.SetBoxColor(face);
            using (var inner = Rgb(0.10, 0.12, 0.16)) cube.SetInnerColor(inner);
            static void Flat(Handle_Prs3d_ShadingAspect aspect, Quantity_Color color)
            {
                aspect.SetColor(color);
                using var fill = aspect.Aspect();
                fill.SetShadingModel(Graphic3d_TypeOfShadingModel.Graphic3d_TypeOfShadingModel_Unlit);
            }
            // The faces take the layer's light: 39 % of their colour from the ambient part and up to 69 % from the key
            // light, so the top face (lit at 0.89) shows the colour itself, the front about 60 % and the right 40 % of it.
            using (var sides = cube.BoxSideStyle())
            using (var color = CubeFace())
            using (var material = new Graphic3d_MaterialAspect())
            using (var ambient = new Quantity_Color(color.Red() * 0.39, color.Green() * 0.39, color.Blue() * 0.39, Quantity_TypeOfColor.Quantity_TOC_RGB))
            using (var diffuse = new Quantity_Color(color.Red() * 0.685, color.Green() * 0.685, color.Blue() * 0.685, Quantity_TypeOfColor.Quantity_TOC_RGB))
            using (var black = new Quantity_Color(0, 0, 0, Quantity_TypeOfColor.Quantity_TOC_RGB))
            {
                material.SetMaterialType(Graphic3d_TypeOfMaterial.Graphic3d_MATERIAL_PHYSIC);
                material.SetAmbientColor(ambient);
                material.SetDiffuseColor(diffuse);
                material.SetSpecularColor(black);
                material.SetEmissiveColor(black);
                sides.SetMaterial(material);
                using var fill = sides.Aspect();
                fill.SetShadingModel(Graphic3d_TypeOfShadingModel.Graphic3d_TypeOfShadingModel_Phong);
            }
            using (var edges = cube.BoxEdgeStyle()) using (var color = CubeOutline()) Flat(edges, color);
            using (var corners = cube.BoxCornerStyle()) using (var color = CubeOutline()) Flat(corners, color);
            using (var drawer = cube.Attributes())
            using (var text = drawer.TextAspect())
            using (var aspect = text.Aspect())
                aspect.SetTextFontAspect(Font_FontAspect.Font_FontAspect_Bold);
            // Thin axes without heads from the cube's lower corner, along its edges and a little past them, with their
            // letters; its own datum aspect, since without one the cube borrows the context's grey axes and yellow letters.
            cube.SetDrawAxes(true);
            cube.SetAxesPadding(2.0);
            cube.SetAxesRadius(0.9);
            cube.SetAxesConeRadius(0.9);
            cube.SetAxesSphereRadius(1.6);
            using (var drawer = cube.Attributes())
            using (var datum = Handle_Prs3d_DatumAspect.Create())
            {
                drawer.SetDatumAspect(datum);
                void Axis(Prs3d_DatumParts part, Quantity_Color color)
                {
                    using (var shading = datum.ShadingAspect(part)) Flat(shading, color);
                    using var label = datum.TextAspect(part);
                    label.SetColor(color);
                    label.SetHeight(12);
                    label.SetFont("Segoe UI");
                    using var labelAspect = label.Aspect();
                    labelAspect.SetTextFontAspect(Font_FontAspect.Font_FontAspect_Bold);
                }
                using (var red = Rgb(1.0, 0.424, 0.463)) Axis(Prs3d_DatumParts.Prs3d_DatumParts_XAxis, red);        // #FF6C76
                using (var green = Rgb(0.282, 0.839, 0.627)) Axis(Prs3d_DatumParts.Prs3d_DatumParts_YAxis, green);  // #48D6A0
                using (var blue = Rgb(0.404, 0.651, 1.0)) Axis(Prs3d_DatumParts.Prs3d_DatumParts_ZAxis, blue);      // #67A6FF
                using (var origin = datum.ShadingAspect(Prs3d_DatumParts.Prs3d_DatumParts_Origin))
                using (var color = CubeOutline()) Flat(origin, color);
            }
            cube.SynchronizeAspects();
            // The cube draws its highlight with the style's shading aspect, so the style must have one (without it the
            // first hover crashed in AIS_ViewCube).
            using (var hover = Handle_Prs3d_Drawer.Create())
            using (var shading = Handle_Prs3d_ShadingAspect.Create())
            using (var color = CubeHover())
            {
                hover.SetMethod(Aspect_TypeOfHighlightMethod.Aspect_TOHM_COLOR);
                hover.SetColor(color);
                Flat(shading, color);
                // A little see-through: drawn opaque, it came before the cube's faces (never quite opaque, so drawn after
                // everything opaque) and they covered it; see-through, it is drawn over them and their labels still show.
                shading.SetTransparency(0.3);
                hover.SetShadingAspect(shading);
                // In the cube's own layer, so the cube's depth hides the parts of an edge or corner behind it.
                hover.SetZLayer(ViewCubeLayer());
                cube.SetDynamicHilightAttributes(hover);
            }
            cube.SetZLayer(ViewCubeLayer());
            using var offset = new NCollection_Vec2_int_(CubeOffset, CubeOffset);
            using var persistence = Handle_Graphic3d_TransformPers.Create(Graphic3d_TransModeFlags.Graphic3d_TMF_TriedronPers,
                Aspect_TypeOfTriedronPosition.Aspect_TOTP_RIGHT_UPPER, offset);
            cube.SetTransformPersistence(persistence);
            return cube;
        }
        catch { cube?.Dispose(); throw; }
    }

    // A smooth arc round the cube's upper right corner (centered on the cube, outside it), with its head at the far end:
    // the left one turns the view counterclockwise from above the corner, the right one clockwise from beside it.
    private static Handle_AIS_Shape MakeViewCubeRollArrow(bool left)
    {
        double radius = CubeSize * 0.92;
        double from = (left ? 52.0 : 38.0) * Math.PI / 180.0, to = (left ? 86.0 : 4.0) * Math.PI / 180.0;
        using var builder = new TopoDS_Builder();
        using var compound = new TopoDS_Compound();
        builder.MakeCompound(compound);
        using var root = new TopoDS_Shape(compound);
        using (var origin = new gp_Pnt(0, 0, 0))
        using (var normal = new gp_Dir(0, 0, 1))
        using (var start = new gp_Dir(1, 0, 0))
        using (var frame = new gp_Ax2(origin, normal, start))
        using (var circle = new gp_Circ(frame, radius))
        using (var arc = new BRepBuilderAPI_MakeEdge(circle, Math.Min(from, to), Math.Max(from, to)))
        using (var edge = arc.Edge())
            builder.Add(root, edge);
        (double X, double Y) Point(double angle) => (radius * Math.Cos(angle), radius * Math.Sin(angle));
        var tip = Point(to);
        // The head points along the arc's direction of travel at its end.
        double sign = to > from ? 1.0 : -1.0;
        double tx = -Math.Sin(to) * sign, ty = Math.Cos(to) * sign, nx = -ty, ny = tx;
        void Edge((double X, double Y) a, (double X, double Y) b)
        {
            using var p = new gp_Pnt(a.X, a.Y, 0); using var q = new gp_Pnt(b.X, b.Y, 0);
            using var maker = new BRepBuilderAPI_MakeEdge(p, q);
            using var edge = maker.Edge();
            builder.Add(root, edge);
        }
        Edge(tip, (tip.X - 9.0 * tx + 5.0 * nx, tip.Y - 9.0 * ty + 5.0 * ny));
        Edge(tip, (tip.X - 9.0 * tx - 5.0 * nx, tip.Y - 9.0 * ty - 5.0 * ny));
        var arrow = Handle_AIS_Shape.Create(root);
        try
        {
            using var offset = new NCollection_Vec2_int_(CubeOffset, CubeOffset);
            using var persistence = Handle_Graphic3d_TransformPers.Create(Graphic3d_TransModeFlags.Graphic3d_TMF_2d,
                Aspect_TypeOfTriedronPosition.Aspect_TOTP_RIGHT_UPPER, offset);
            arrow.SetTransformPersistence(persistence);
            arrow.SetZLayer(ZLayerTopOsd);
            using (var color = Rgb(0.95, 0.96, 1.0)) arrow.SetColor(color);
            arrow.SetWidth(3.0);
            using var hover = Handle_Prs3d_Drawer.Create();
            hover.SetMethod(Aspect_TypeOfHighlightMethod.Aspect_TOHM_COLOR);
            using (var color = CubeHover()) hover.SetColor(color);
            hover.SetZLayer(ZLayerTopOsd);
            arrow.SetDynamicHilightAttributes(hover);
            return arrow;
        }
        catch { arrow?.Dispose(); throw; }
    }

    private void ApplyViewCubeHover()
    {
        if (viewCube is null) return;
        // Never quite opaque: drawn opaque, the faces covered part of their own labels.
        double transparency = viewCubeHovered ? 0.02 : Math.Max(0.02, viewCubeIdleTransparency);
        // These setters update the cube in place. Displaying it anew (as before) also took away OCCT's highlight of the
        // face, edge or corner under the mouse, so the first part pointed at never lit up.
        viewCube.SetBoxTransparency(transparency);
        // Light labels on the dark faces, hovered or not; the cube only turns more opaque.
        using (var text = CubeLabel())
            viewCube.SetTextColor(text);
        foreach (var arrow in Arrows())
        {
            using var color = viewCubeHovered ? Rgb(1.0, 1.0, 1.0) : Rgb(0.95, 0.96, 1.0);
            arrow.SetColor(color);
            arrow.SetTransparency(transparency);
        }
        using var cube = viewCube.Share();
        if (!context.IsDisplayed(cube.AsAIS_InteractiveObject())) return;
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
