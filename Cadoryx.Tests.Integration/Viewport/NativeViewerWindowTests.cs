using System.Runtime.InteropServices;
using Cadoryx.NativeOcct;
using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// OCCT.Wrapper p63 W1/W2/W4: an existing HWND is wrapped by <c>Handle_WNT_Window.Create(nint)</c> and bound with
/// <c>V3d_View.SetWindow</c>; the window is external, so disposing the viewer must leave it alive. Uses a hidden
/// popup window only (never shown, no desktop input).
/// </summary>
public sealed class NativeViewerWindowTests
{
    [Fact]
    public void ViewerBindsExistingWindowAndLeavesItAliveAfterDispose()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using (var viewer = NativeViewer.Create(hwnd))
            {
                using var maker = new global::OCCT.BRepPrimAPI_MakeBox(10, 20, 30);
                using var box = maker.Shape();
                var presentation = viewer.DisplayInMode(box, ViewerDisplayMode.Shaded);
                // W4: SetAppearance copies the drawer fill aspect through the p63 copy constructor.
                viewer.Rendering.SetAppearance(presentation, new ViewerAppearanceProfile
                {
                    Front = new(new(0.8, 0.2, 0.1)), Back = new(new(0.1, 0.2, 0.8)), DistinguishSides = true
                });
                Assert.NotNull(viewer.Rendering.GetAppearance(presentation));
                viewer.FitAll();
                viewer.Redraw();
                Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
            }
            Assert.True(IsWindow(hwnd), "Disposing the viewer must not destroy the externally owned HWND.");
        }
        finally { DestroyWindow(hwnd); }
    }

    /// <summary>
    /// 2026-12-03 ("是没开抗锯齿吗？那么不清晰"): views were drawn without multisampling. The view is made with it, and the
    /// shading profile every viewport applies next does not take it away.
    /// </summary>
    [Fact]
    public void TheViewIsMultisampledFromTheStart()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            Assert.Equal(NativeViewer.DefaultMsaaSamples, viewer.Rendering.GetProfile().MsaaSamples);
            viewer.Rendering.SetProfile(new ViewerRenderProfile { Shading = ViewerShading.Phong });
            Assert.Equal(NativeViewer.DefaultMsaaSamples, viewer.Rendering.GetProfile().MsaaSamples);
            using var maker = new global::OCCT.BRepPrimAPI_MakeBox(10, 20, 30);
            using var box = maker.Shape();
            viewer.DisplayInMode(box, ViewerDisplayMode.Shaded);
            viewer.FitAll();
            viewer.Redraw();
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    /// <summary>
    /// 2026-12-04 ("X 线的模式、怎么会统一一个颜色了？不应该是原本的颜色吗"): X-ray drew every body in one blue. A see-through
    /// appearance that keeps colours leaves the body and a coloured face their own colours and gives only alpha and finish; going
    /// through a one-colour appearance (a selected body's orange) and back still finds the colours they had before any override.
    /// </summary>
    [Fact]
    public void ASeeThroughAppearanceKeepsTheBodyAndFaceColours()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var maker = new global::OCCT.BRepPrimAPI_MakeBox(10, 10, 10);
            using var box = maker.Shape();
            var presentation = viewer.DisplayInMode(box, ViewerDisplayMode.Shaded, new ViewerEdgeStyle(new(0.01, 0.02, 0.03), 1.0));
            presentation.SetColor(new(0.8, 0.2, 0.1));
            var faces = box.GetFaces();
            try { presentation.SetSubshapeColor(faces[0], new(0.1, 0.7, 0.2)); }
            finally { foreach (var face in faces) face.Dispose(); }

            static (double R, double G, double B, double Transparency) Fill(global::OCCT.Handle_Prs3d_Drawer drawer)
            {
                using var shading = drawer.ShadingAspect();
                using var fill = shading.Aspect();
                using var color = fill.InteriorColor();
                using var material = fill.FrontMaterial();
                return (color.Red(), color.Green(), color.Blue(), material.Transparency());
            }
            void Expect((double R, double G, double B) body, (double R, double G, double B) face, double transparency)
            {
                using (var root = presentation.Native.Attributes())
                {
                    var f = Fill(root);
                    Assert.Equal(body.R, f.R, 3); Assert.Equal(body.G, f.G, 3); Assert.Equal(body.B, f.B, 3); Assert.Equal(transparency, f.Transparency, 3);
                }
                int coloured = 0;
                using var map = presentation.Native.CustomAspectsMap();
                using var keys = map.KeysSnapshot();
                for (int i = 1; i <= keys.Length(); i++)
                {
                    using var key = keys.Value(i);
                    using var custom = map.Find(key);
                    if (!custom.HasOwnShadingAspect()) continue;
                    using var drawer = custom.Share().AsPrs3d_Drawer();
                    var f = Fill(drawer);
                    Assert.Equal(face.R, f.R, 3); Assert.Equal(face.G, f.G, 3); Assert.Equal(face.B, f.B, 3); Assert.Equal(transparency, f.Transparency, 3);
                    coloured++;
                }
                Assert.True(coloured > 0, "The coloured face must have a fill of its own.");
            }

            var glass = new ViewerReviewMaterial(new(1, 1, 1)) { Alpha = .6, Roughness = .75 };
            var keep = new ViewerAppearanceProfile
            {
                Front = glass, Back = glass, Culling = ViewerFaceCulling.DoubleSided, AlphaMode = ViewerAlphaMode.Blend, KeepColors = true
            };
            viewer.Rendering.SetAppearance(presentation, keep);
            viewer.Redraw();
            Expect((0.8, 0.2, 0.1), (0.1, 0.7, 0.2), 0.4);

            var orange = new ViewerReviewMaterial(new(1, .3, .03)) { Alpha = .82, Roughness = .75 };
            viewer.Rendering.SetAppearance(presentation, keep with { Front = orange, Back = orange, KeepColors = false });
            Expect((1, .3, .03), (1, .3, .03), 0.18);
            viewer.Rendering.SetAppearance(presentation, keep);
            Expect((0.8, 0.2, 0.1), (0.1, 0.7, 0.2), 0.4);
            viewer.Rendering.ResetAppearance(presentation);
            Expect((0.8, 0.2, 0.1), (0.1, 0.7, 0.2), 0);
            Assert.Throws<ArgumentException>(() => viewer.Rendering.SetAppearance(presentation, keep with { DistinguishSides = true }));
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    /// <summary>
    /// 2026-12-03 ("加上边线"): shaded bodies draw their edges as thin dark lines, without the seam of a round face.
    /// Colouring the body or one of its faces coloured the edges with it (OCCT sets a drawer's face boundary colour
    /// along with its face colour), so they showed in the body's colour.
    /// </summary>
    [Fact]
    public void ShadedEdgesKeepTheirOwnColourWhenTheBodyOrAFaceIsColoured()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var maker = new global::OCCT.BRepPrimAPI_MakeCylinder(5, 10);
            using var cylinder = maker.Shape();
            var edges = new ViewerEdgeStyle(new(0.01, 0.02, 0.03), 1.0);
            var presentation = viewer.DisplayInMode(cylinder, ViewerDisplayMode.Shaded, edges);
            var plain = viewer.DisplayInMode(cylinder, ViewerDisplayMode.Shaded);
            presentation.SetColor(new(0.8, 0.5, 0.2));
            var faces = cylinder.GetFaces();
            try { presentation.SetSubshapeColor(faces[0], new(0.1, 0.9, 0.1)); }
            finally { foreach (var face in faces) face.Dispose(); }
            viewer.FitAll();
            viewer.Redraw();

            static void IsEdgeColour(global::OCCT.Handle_Prs3d_LineAspect aspect)
            {
                using var line = aspect.Aspect();
                using var color = line.Color();
                Assert.Equal(0.01, color.Red(), 3); Assert.Equal(0.02, color.Green(), 3); Assert.Equal(0.03, color.Blue(), 3);
            }
            // The outline of the round side ("再看看有什么不足的地方", same day): the fill draws its silhouette in the edges' colour.
            static bool HasOutline(global::OCCT.Handle_Prs3d_Drawer drawer)
            {
                using var shading = drawer.ShadingAspect();
                using var fill = shading.Aspect();
                if (!fill.ToDrawSilhouette()) return false;
                using var color = fill.EdgeColor();
                Assert.Equal(0.01, color.Red(), 3); Assert.Equal(0.02, color.Green(), 3); Assert.Equal(0.03, color.Blue(), 3);
                Assert.Equal(1.0, fill.EdgeWidth(), 3);
                return true;
            }
            using (var drawer = presentation.Native.Attributes())
            {
                Assert.True(drawer.FaceBoundaryDraw());
                Assert.Equal(global::OCCT.GeomAbs_Shape.GeomAbs_G1, drawer.FaceBoundaryUpperContinuity());
                using var aspect = drawer.FaceBoundaryAspect();
                IsEdgeColour(aspect);
                using var line = aspect.Aspect();
                Assert.Equal(1.0, line.Width(), 3);
                Assert.True(drawer.HasOwnShadingAspect());
                Assert.True(HasOutline(drawer), "Colouring the body must keep the outline of its round faces.");
            }
            int custom = 0;
            using (var map = presentation.Native.CustomAspectsMap())
            using (var keys = map.KeysSnapshot())
                for (int i = 1; i <= keys.Length(); i++)
                {
                    using var key = keys.Value(i);
                    using var drawer = map.Find(key);
                    if (!drawer.HasOwnFaceBoundaryAspect()) continue;
                    using var aspect = drawer.FaceBoundaryAspect();
                    IsEdgeColour(aspect);
                    using (var shared = drawer.Share().AsPrs3d_Drawer()) Assert.True(HasOutline(shared), "A coloured face keeps its outline.");
                    custom++;
                }
            Assert.True(custom > 0, "The coloured face must have a drawer of its own whose edges were coloured with it.");
            using (var drawer = plain.Native.Attributes()) { Assert.False(drawer.FaceBoundaryDraw()); Assert.False(HasOutline(drawer)); }
            // The outline went on a copy: the context's default fill, which every other object shares, has none.
            using (var defaults = viewer.Context.DefaultDrawer()) Assert.False(HasOutline(defaults));
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    [Fact]
    public void WheelZoomKeepsThePointUnderTheCursorInPlace()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var maker = new global::OCCT.BRepPrimAPI_MakeBox(10, 20, 30);
            using var box = maker.Shape();
            viewer.DisplayInMode(box, ViewerDisplayMode.Shaded);
            viewer.FitAll();
            var corner = new ViewerXyz(0, 0, 0); var far = new ViewerXyz(10, 20, 30);
            var cursor = viewer.WorldToScreen(corner); var before = viewer.WorldToScreen(far);
            Assert.True(Math.Abs(cursor.X - 160) > 20 || Math.Abs(cursor.Y - 120) > 20, "The test point must be away from the view centre.");

            viewer.Input.MouseWheel(120, cursor.X, cursor.Y);
            var held = viewer.WorldToScreen(corner); var moved = viewer.WorldToScreen(far);
            Assert.InRange(held.X, cursor.X - 1, cursor.X + 1);
            Assert.InRange(held.Y, cursor.Y - 1, cursor.Y + 1);
            // It did zoom in: the other corner moved away from the cursor.
            Assert.True(Math.Abs(moved.X - cursor.X) + Math.Abs(moved.Y - cursor.Y) > Math.Abs(before.X - cursor.X) + Math.Abs(before.Y - cursor.Y));

            viewer.Input.MouseWheel(-120, cursor.X, cursor.Y);
            held = viewer.WorldToScreen(corner);
            Assert.InRange(held.X, cursor.X - 1, cursor.X + 1);
            Assert.InRange(held.Y, cursor.Y - 1, cursor.Y + 1);
        }
        finally { DestroyWindow(hwnd); }
    }

    [Fact]
    public void OrbitTurnsAboutTheModelPointUnderTheCursor()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var maker = new global::OCCT.BRepPrimAPI_MakeBox(10, 20, 30);
            using var box = maker.Shape();
            viewer.DisplayInMode(box, ViewerDisplayMode.Shaded);
            viewer.FitAll();
            var cursor = viewer.WorldToScreen(new ViewerXyz(5, 10, 15));
            var pivot = viewer.PointUnderCursor(cursor.X, cursor.Y);
            Assert.NotNull(pivot);
            var before = viewer.GetCamera();

            viewer.Input.PointerPressed(ViewerPointerButton.Right, cursor.X, cursor.Y);
            viewer.Input.PointerMoved(cursor.X + 60, cursor.Y - 30, ViewerPointerButtons.Right);
            Assert.NotEqual(before, viewer.GetCamera());
            var held = viewer.WorldToScreen(pivot!.Value);
            Assert.InRange(held.X, cursor.X - 1, cursor.X + 1);
            Assert.InRange(held.Y, cursor.Y - 1, cursor.Y + 1);
            viewer.Input.PointerReleased(ViewerPointerButton.Right, cursor.X + 60, cursor.Y - 30);

            // Over empty space the orbit still works, about the view's own centre.
            Assert.Null(viewer.PointUnderCursor(2, 2));
            viewer.Input.PointerPressed(ViewerPointerButton.Right, 2, 2);
            viewer.Input.PointerMoved(40, 20, ViewerPointerButtons.Right);
            viewer.Input.PointerReleased(ViewerPointerButton.Right, 40, 20);
        }
        finally { DestroyWindow(hwnd); }
    }

    [Fact]
    public void RectangleSelectionIsWindowLeftToRightAndCrossingRightToLeft()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var leftMaker = new global::OCCT.BRepPrimAPI_MakeBox(10, 10, 10);
            using var left = leftMaker.Shape();
            using var rightCorner = new global::OCCT.gp_Pnt(30, 0, 0);
            using var rightMaker = new global::OCCT.BRepPrimAPI_MakeBox(rightCorner, 10, 10, 10);
            using var right = rightMaker.Shape();
            var a = viewer.DisplayInMode(left, ViewerDisplayMode.Shaded); var b = viewer.DisplayInMode(right, ViewerDisplayMode.Shaded);
            viewer.SetProjection(ViewerProjection.Front);
            viewer.FitAll();
            ViewerPixelPoint[] Corners(double x0) => [.. from x in new[] { x0, x0 + 10 } from y in new[] { 0.0, 10 } from z in new[] { 0.0, 10 }
                                                       select viewer.WorldToScreen(new ViewerXyz(x, y, z))];
            var l = Corners(0); var r = Corners(30);
            int top = l.Concat(r).Min(p => p.Y) - 4, bottom = l.Concat(r).Max(p => p.Y) + 4;
            int start = l.Min(p => p.X) - 4, middle = (r.Min(p => p.X) + r.Max(p => p.X)) / 2;

            Assert.Equal([a], viewer.SelectRectangle(start, top, middle, bottom));
            viewer.ClearSelection();
            var crossing = viewer.SelectRectangle(middle, top, start, bottom);
            Assert.Equal(2, crossing.Count);
            Assert.Contains(a, crossing); Assert.Contains(b, crossing);
            // The crossing mode ends with the gesture.
            viewer.ClearSelection();
            Assert.Equal([a], viewer.SelectRectangle(start, top, middle, bottom));
        }
        finally { DestroyWindow(hwnd); }
    }

    [Fact]
    public void ViewerRejectsDestroyedWindow()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateHiddenWindow();
        Assert.True(DestroyWindow(hwnd));
        Assert.False(IsWindow(hwnd));
        Assert.ThrowsAny<Exception>(() => NativeViewer.Create(hwnd).Dispose());
    }

    private const uint WsPopup = 0x80000000;

    private static nint CreateHiddenWindow()
    {
        nint hwnd = CreateWindowExW(0, "STATIC", "Cadoryx viewer test", WsPopup, 0, 0, 320, 240, 0, 0, 0, 0);
        Assert.NotEqual(0, hwnd);
        return hwnd;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hwnd);
}
