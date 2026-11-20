using System.Runtime.InteropServices;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);
}
