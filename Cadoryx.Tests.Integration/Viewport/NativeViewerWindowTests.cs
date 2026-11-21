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
