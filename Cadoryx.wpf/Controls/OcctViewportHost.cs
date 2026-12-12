using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering.Occt;

namespace Cadoryx.wpf.Controls;

public sealed record RadialPointerEventArgs(System.Windows.Point ScreenPoint, int Modifiers);

/// <summary>A key pressed in the native viewport: virtual key and modifiers (1 Shift, 2 Ctrl, 4 Alt).</summary>
public readonly record struct ViewportShortcut(int Key, int Modifiers);

/// <summary>Thin WPF <see cref="HwndHost"/> adapter over the shared Win32 <see cref="NativeViewportWindow"/> in <c>Cadoryx.Rendering.Occt</c>.</summary>
public sealed class OcctViewportHost : HwndHost
{
    private readonly NativeViewportWindow window;

    public OcctViewportHost(IAssetStore assets)
    {
        window = new NativeViewportWindow(
            assets,
            (action, background) => Dispatcher.BeginInvoke(background ? DispatcherPriority.Background : DispatcherPriority.Normal, action),
            () => IsVisible,
            () => System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX);
        window.Ready += (_, _) => Ready?.Invoke(this, EventArgs.Empty);
        window.Destroying += (_, _) => Destroying?.Invoke(this, EventArgs.Empty);
        window.Error += (_, ex) => Error?.Invoke(this, ex);
        window.ShortcutPressed += (_, s) => ShortcutPressed?.Invoke(this, new ViewportShortcut(s.Key, s.Modifiers));
        window.FocusLost += (_, _) => FocusLost?.Invoke(this, EventArgs.Empty);
        window.ContextMenuRequested += (_, p) => ContextMenuRequested?.Invoke(this, new System.Windows.Point(p.ScreenX, p.ScreenY));
        window.DoubleClicked += (_, p) => DoubleClicked?.Invoke(this, new System.Windows.Point(p.ClientX, p.ClientY));
        window.MiddleDoubleClicked += (_, _) => MiddleDoubleClicked?.Invoke(this, EventArgs.Empty);
        window.RadialStarted += (_, r) => RadialStarted?.Invoke(this, new RadialPointerEventArgs(new System.Windows.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialMoved += (_, r) => RadialMoved?.Invoke(this, new RadialPointerEventArgs(new System.Windows.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialModifiersChanged += (_, m) => RadialModifiersChanged?.Invoke(this, m);
        window.RadialCompleted += (_, r) => RadialCompleted?.Invoke(this, new RadialPointerEventArgs(new System.Windows.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialCancelled += (_, _) => RadialCancelled?.Invoke(this, EventArgs.Empty);
        window.RadialWheel += (_, delta) => RadialWheel?.Invoke(this, delta);
        window.FilesDropped += (_, files) => FilesDropped?.Invoke(this, files);
    }

    public bool RadialMenuEnabled { get => window.RadialMenuEnabled; set => window.RadialMenuEnabled = value; }
    internal bool IsRadialActive => window.IsRadialActive;
    internal bool HasInputMethod => window.HasInputMethod;
    public OcctViewport? Viewport => window.Viewport;

    public event EventHandler<RadialPointerEventArgs>? RadialStarted;
    public event EventHandler<RadialPointerEventArgs>? RadialMoved;
    public event EventHandler<int>? RadialModifiersChanged;
    public event EventHandler<RadialPointerEventArgs>? RadialCompleted;
    public event EventHandler? RadialCancelled;
    public event EventHandler<int>? RadialWheel;
    public event EventHandler? Ready;
    public event EventHandler? Destroying;
    public event EventHandler<Exception>? Error;
    public event EventHandler<ViewportShortcut>? ShortcutPressed;
    public event EventHandler? FocusLost;
    public event EventHandler<System.Windows.Point>? ContextMenuRequested;
    public event EventHandler<System.Windows.Point>? DoubleClicked;
    public event EventHandler? MiddleDoubleClicked;
    public event EventHandler<string[]>? FilesDropped;

    internal static int LiveCount => NativeViewportWindow.LiveCount;
    public static void SuspendAll(bool value) => NativeViewportWindow.SuspendAll(value);
    public void FocusView() => window.FocusView();

    internal static bool IsViewKey(int key, int modifiers) => NativeViewportWindow.IsViewKey(key, modifiers);
    internal static bool IsWindowKey(int key, int modifiers) => NativeViewportWindow.IsWindowKey(key, modifiers);
    internal static HashSet<(int Key, int Modifiers)> WindowKeys { get => NativeViewportWindow.WindowKeys; set => NativeViewportWindow.WindowKeys = value; }
    internal static bool IsPassedToWindow(int key, int modifiers) => NativeViewportWindow.IsPassedToWindow(key, modifiers);
    internal static bool ActsOnceWhileHeld(int key, int modifiers) => NativeViewportWindow.ActsOnceWhileHeld(key, modifiers);
    internal static bool IsWalkKey(int key, int modifiers) => NativeViewportWindow.IsWalkKey(key, modifiers);
    internal static bool IsViewTurnKey(int key, int modifiers) => NativeViewportWindow.IsViewTurnKey(key, modifiers);
    internal static bool IsTransformKey(int key, int modifiers) => NativeViewportWindow.IsTransformKey(key, modifiers);
    internal static bool IsSelectionHistoryKey(int key, int modifiers) => NativeViewportWindow.IsSelectionHistoryKey(key, modifiers);
    internal static bool IsVisibilityKey(int key, int modifiers) => NativeViewportWindow.IsVisibilityKey(key, modifiers);
    internal static bool IsRadialTrigger(int key, nint keyData) => NativeViewportWindow.IsRadialTrigger(key, keyData);
    internal bool HandleRadialKey(uint message, int key, nint keyData) => window.HandleRadialKey(message, key, keyData);
    internal void NotifyRadialKey(uint message, int key) => window.NotifyRadialKey(message, key);

    internal (System.Windows.Point Requested, System.Windows.Point Actual, bool Succeeded, System.Windows.Rect Clip, bool ClipAvailable, uint Dpi, int ForegroundPid) LastRadialWarp
    {
        get
        {
            var info = window.LastRadialWarp;
            return (new System.Windows.Point(info.RequestedX, info.RequestedY),
                new System.Windows.Point(info.ActualX, info.ActualY),
                info.Succeeded,
                new System.Windows.Rect(info.ClipLeft, info.ClipTop, info.ClipWidth, info.ClipHeight),
                info.ClipAvailable, info.Dpi, info.ForegroundPid);
        }
    }

    internal System.Windows.Point WarpRadialCursor(System.Windows.Point screenPoint)
    {
        var (x, y) = window.WarpRadialCursor(screenPoint.X, screenPoint.Y);
        return new System.Windows.Point(x, y);
    }

    protected override HandleRef BuildWindowCore(HandleRef parent) => new(this, window.Create(parent.Handle));

    protected override void OnDpiChanged(System.Windows.DpiScale oldDpi, System.Windows.DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        window.UpdateHandleScale(newDpi.DpiScaleX);
    }

    protected override void DestroyWindowCore(HandleRef handle) => window.Destroy(handle.Handle);
}
