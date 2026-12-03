using System.Runtime.InteropServices;
using Cadoryx.Db;
using Cadoryx.NativeOcct;
using Cadoryx.Rendering.Occt;
using Xunit;

namespace Cadoryx.Tests.Viewport;

/// <summary>
/// Builds the move/rotate gizmo and the simplified view cube in a real OCCT viewer bound to a hidden popup window
/// (never shown, no desktop input). Set CADORYX_GIZMO_SCREENSHOT to a .png path to keep a rendering for inspection.
/// </summary>
public sealed class TransformGizmoViewerTests
{
    [Fact]
    public void GizmoRendersHitsItsCenterAndFollowsItsAnchor()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateWindowExW(0, "STATIC", "Cadoryx gizmo test", 0x80000000, 0, 0, 480, 360, 0, 0, 0, 0);
        Assert.NotEqual(0, hwnd);
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            using var maker = new global::OCCT.BRepPrimAPI_MakeBox(40, 30, 20);
            using var box = maker.Shape();
            viewer.DisplayInMode(box, ViewerDisplayMode.Shaded);
            viewer.SetBackgroundGradient(new(0.32, 0.47, 0.66), new(0.80, 0.86, 0.93));
            viewer.SetProjection(ViewerProjection.Axonometric);
            viewer.FitAll();
            viewer.SetViewCubeVisible(true);
            using var gizmo = new ViewerTransformGizmo(viewer, new(20, 15, 10));
            viewer.Redraw();
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());

            gizmo.SetHovered(new(ViewerManipulatorMode.Rotation, 2));
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Rotation, 2), gizmo.Hovered);
            if (Environment.GetEnvironmentVariable("CADORYX_GIZMO_SCREENSHOT") is { Length: > 0 } path)
            { viewer.Redraw(); viewer.SaveScreenshot(path, overwrite: true); }

            var center = viewer.WorldToScreen(gizmo.Center);
            Assert.Equal(TransformGizmoPart.Free, gizmo.Hit(center.X, center.Y));
            Assert.Null(gizmo.Hit(center.X + 200, center.Y + 200));
            // The view is axonometric, so the Z axis points straight up on screen (foreshortened): walking up from the
            // center passes the ball, the Z shaft, the Z plane square, the Z arrow again, and then leaves the gizmo.
            var column = Enumerable.Range(0, 40).Select(i => gizmo.Hit(center.X, center.Y - i * 3)).ToArray();
            var sequence = column.Where((part, i) => i == 0 || part != column[i - 1]).ToArray();
            var z = new TransformGizmoPart(ViewerManipulatorMode.Translation, 2);
            Assert.Equal([TransformGizmoPart.Free, z, new TransformGizmoPart(ViewerManipulatorMode.TranslationPlane, 2), z, null], sequence);

            gizmo.SetCenter(new(0, 0, 0));
            viewer.Redraw();
            var moved = viewer.WorldToScreen(gizmo.Center);
            Assert.Equal(TransformGizmoPart.Free, gizmo.Hit(moved.X, moved.Y));
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    [Fact]
    public void ATurnedGizmoIsDrawnAndHitAlongItsOwnAxes()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateWindowExW(0, "STATIC", "Cadoryx gizmo frame test", 0x80000000, 0, 0, 480, 360, 0, 0, 0, 0);
        Assert.NotEqual(0, hwnd);
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            viewer.SetBackgroundGradient(new(0.1, 0.1, 0.1), new(0.1, 0.1, 0.1));
            viewer.SetProjection(ViewerProjection.Axonometric);
            using (var maker = new global::OCCT.BRepPrimAPI_MakeBox(40, 30, 20))
            using (var box = maker.Shape())
                viewer.DisplayInMode(box, ViewerDisplayMode.Wireframe);
            viewer.FitAll();
            var anchor = new ViewerXyz(20, 15, 10);
            var turned = GizmoFrame.From(Quaterniond.FromAxisAngle(Vector3d.UnitZ, Math.PI / 2));

            // Walk outward along the screen direction of world +Y and keep the last point still on a translation arrow.
            (int X, int Y, TransformGizmoPart? Part, (byte R, byte G, byte B) Color) Probe(ViewerTransformGizmo gizmo, string name)
            {
                viewer.Redraw();
                var c = viewer.WorldToScreen(anchor);
                var far = viewer.WorldToScreen(new(anchor.X, anchor.Y + 1000, anchor.Z));
                double dx = far.X - c.X, dy = far.Y - c.Y, length = Math.Sqrt(dx * dx + dy * dy);
                (int X, int Y) last = (c.X, c.Y);
                for (int step = 12; step < 140; step++)
                {
                    int x = (int)Math.Round(c.X + dx / length * step), y = (int)Math.Round(c.Y + dy / length * step);
                    if (gizmo.Hit(x, y) is { Mode: ViewerManipulatorMode.Translation }) last = (x, y);
                }
                // The cone runs from 72 to 92 of the 92-pixel arrow and is widest at its base; 83 % of the way out lies
                // inside it with a few pixels to spare (the tip itself is too thin to sample).
                int px = (int)Math.Round(c.X + (last.X - c.X) * 0.83), py = (int)Math.Round(c.Y + (last.Y - c.Y) * 0.83);
                string file = Path.Combine(Path.GetTempPath(), "cadoryx-gizmo-frame-" + name + "-" + Guid.NewGuid().ToString("N") + ".bmp");
                try { viewer.SaveScreenshot(file); return (px, py, gizmo.Hit(px, py), Pixel(file, px, py)); }
                finally { File.Delete(file); }
            }

            (int X, int Y, TransformGizmoPart? Part, (byte R, byte G, byte B) Color) straight, rotated;
            using (var gizmo = new ViewerTransformGizmo(viewer, anchor)) straight = Probe(gizmo, "straight");
            using (var gizmo = new ViewerTransformGizmo(viewer, anchor, turned))
            {
                Assert.Equal(turned, gizmo.Frame);
                rotated = Probe(gizmo, "turned");
            }
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation, 1), straight.Part);
            Assert.Equal(new TransformGizmoPart(ViewerManipulatorMode.Translation, 0), rotated.Part);
            // The Y arrow is green, the X arrow red: the turned gizmo draws its red X arrow where world +Y points.
            Assert.True(straight.Color.G > straight.Color.R + 30, $"straight {straight.Color}");
            Assert.True(rotated.Color.R > rotated.Color.G + 30, $"turned {rotated.Color}");
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    /// <summary>
    /// 2026-12-03 ("ViewCube 的光标碰到要对应位置高亮吧"): the face, edge or corner of the cube under the mouse was detected but
    /// never drawn. Its highlight went into the cube's own layer, which an immediate redraw did not draw, and drawn opaque it came
    /// before the cube's (never quite opaque) faces, which covered it. The top face under the mouse turns blue; nothing else does.
    /// </summary>
    [Fact]
    public void TheCubeFaceUnderTheMouseTurnsBlue()
    {
        _ = NativeRuntime.Info;
        nint hwnd = CreateWindowExW(0, "STATIC", "Cadoryx cube hover test", 0x80000000, 0, 0, 480, 360, 0, 0, 0, 0);
        Assert.NotEqual(0, hwnd);
        try
        {
            using var viewer = NativeViewer.Create(hwnd);
            viewer.SetBackgroundGradient(new(0.32, 0.47, 0.66), new(0.80, 0.86, 0.93));
            viewer.SetProjection(ViewerProjection.Axonometric);
            viewer.SetViewCubeVisible(true);
            viewer.Redraw();
            var top = new List<(int X, int Y)>();
            for (int x = 290; x < 480; x += 2)
                for (int y = 0; y < 190; y += 2)
                    if (viewer.HitViewCubeControl(x, y) is { Orientation: ViewerCubeOrientation.ZPositive }) top.Add((x, y));
            Assert.True(top.Count > 50, $"top face points {top.Count}");
            double cx = top.Average(p => p.X), cy = top.Average(p => p.Y);
            var middle = top.MinBy(p => Math.Pow(p.X - cx, 2) + Math.Pow(p.Y - cy, 2));

            // The share of the top face drawn blue (the label in its middle stays light).
            double Blue(string name)
            {
                string file = Path.Combine(Path.GetTempPath(), "cadoryx-cube-hover-" + name + "-" + Guid.NewGuid().ToString("N") + ".bmp");
                try
                {
                    viewer.Redraw(); viewer.SaveScreenshot(file);
                    return top.Count(p => Pixel(file, p.X, p.Y) is var c && c.B > 150 && c.B > c.R + 80) / (double)top.Count;
                }
                finally { File.Delete(file); }
            }
            viewer.MoveTo(-1, -1);
            double idle = Blue("idle");
            Assert.Equal(ViewerCubeOrientation.ZPositive, viewer.HitViewCubeControl(middle.X, middle.Y)?.Orientation);
            viewer.SetViewCubeHovered(true);
            viewer.ShowViewCubeHighlight();
            double hovered = Blue("hovered");
            Assert.True(idle < 0.05, $"blue before the hover {idle:P0}");
            Assert.True(hovered > 0.6, $"blue under the mouse {hovered:P0}");
            Assert.Equal(ViewerRenderingHealth.Healthy, viewer.GetRenderingHealth());
        }
        finally { DestroyWindow(hwnd); }
    }

    // Reads one pixel of an uncompressed 24- or 32-bit BMP (screen coordinates, origin top-left).
    private static (byte R, byte G, byte B) Pixel(string bmp, int x, int y)
    {
        var data = File.ReadAllBytes(bmp);
        int offset = BitConverter.ToInt32(data, 10), width = BitConverter.ToInt32(data, 18), height = BitConverter.ToInt32(data, 22);
        int bytes = BitConverter.ToInt16(data, 28) / 8, stride = (width * bytes + 3) & ~3;
        int row = height > 0 ? height - 1 - y : y;
        int at = offset + row * stride + x * bytes;
        return (data[at + 2], data[at + 1], data[at]);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
}
