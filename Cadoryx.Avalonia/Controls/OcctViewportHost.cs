using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Rendering.Occt;

namespace Cadoryx.Ava.Controls;

public sealed record RadialPointerEventArgs(Avalonia.Point ScreenPoint, int Modifiers);

/// <summary>A key pressed in the native viewport: virtual key and modifiers (1 Shift, 2 Ctrl, 4 Alt).</summary>
public readonly record struct ViewportShortcut(int Key, int Modifiers);

/// <summary>Thin Avalonia <see cref="NativeControlHost"/> adapter over the shared Win32 <see cref="NativeViewportWindow"/> in <c>Cadoryx.Rendering.Occt</c>.</summary>
public sealed class OcctViewportHost : NativeControlHost
{
    private readonly NativeViewportWindow window;

    public OcctViewportHost(IAssetStore assets)
    {
        window = new NativeViewportWindow(
            assets,
            (action, background) => Dispatcher.UIThread.Post(action, background ? DispatcherPriority.Background : DispatcherPriority.Normal),
            () => IsVisible,
            () => TopLevel.GetTopLevel(this)?.RenderScaling ?? 0);
        window.Ready += (_, _) => Ready?.Invoke(this, EventArgs.Empty);
        window.Destroying += (_, _) => Destroying?.Invoke(this, EventArgs.Empty);
        window.Error += (_, ex) => Error?.Invoke(this, ex);
        window.ShortcutPressed += (_, s) => ShortcutPressed?.Invoke(this, new ViewportShortcut(s.Key, s.Modifiers));
        window.FocusLost += (_, _) => FocusLost?.Invoke(this, EventArgs.Empty);
        window.ContextMenuRequested += (_, p) => ContextMenuRequested?.Invoke(this, new Avalonia.Point(p.ScreenX, p.ScreenY));
        window.DoubleClicked += (_, p) => DoubleClicked?.Invoke(this, new Avalonia.Point(p.ClientX, p.ClientY));
        window.MiddleDoubleClicked += (_, _) => MiddleDoubleClicked?.Invoke(this, EventArgs.Empty);
        window.MenuDismissRequested += (_, _) => MenuDismissRequested?.Invoke(this, EventArgs.Empty);
        window.RadialStarted += (_, r) => RadialStarted?.Invoke(this, new RadialPointerEventArgs(new Avalonia.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialMoved += (_, r) => RadialMoved?.Invoke(this, new RadialPointerEventArgs(new Avalonia.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialModifiersChanged += (_, m) => RadialModifiersChanged?.Invoke(this, m);
        window.RadialCompleted += (_, r) => RadialCompleted?.Invoke(this, new RadialPointerEventArgs(new Avalonia.Point(r.ScreenX, r.ScreenY), r.Modifiers));
        window.RadialCancelled += (_, _) => RadialCancelled?.Invoke(this, EventArgs.Empty);
        window.RadialWheel += (_, delta) => RadialWheel?.Invoke(this, delta);
        window.FilesDropped += (_, files) => FilesDropped?.Invoke(this, files);
    }

    public bool RadialMenuEnabled { get => window.RadialMenuEnabled; set => window.RadialMenuEnabled = value; }
    internal bool IsRadialActive => window.IsRadialActive;
    internal bool HasInputMethod => window.HasInputMethod;
    internal nint WindowHandle => window.WindowHandle;
    public OcctViewport? Viewport => window.Viewport;
    public Func<bool>? IsMenuOpen { get => window.IsMenuOpen; set => window.IsMenuOpen = value; }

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
    public event EventHandler<Avalonia.Point>? ContextMenuRequested;
    public event EventHandler? MenuDismissRequested;
    public event EventHandler<Avalonia.Point>? DoubleClicked;
    public event EventHandler? MiddleDoubleClicked;
    public event EventHandler<string[]>? FilesDropped;

    internal static int LiveCount => NativeViewportWindow.LiveCount;
    private static bool suspendedAll;
    private static event Action? SuspensionChanged;
    private bool hiddenForDialog;

    /// <summary>
    /// Hides every native 3D view while a dialog of the main window is open, and shows them again when it has closed. The view's own
    /// window is hidden and the control with it: Avalonia keeps a native control in a holder window of its own (AvaloniaDumbWindow),
    /// which it hides only when the control is not visible. With the view's window alone hidden the holder stayed on screen with the
    /// last picture and covered the dialog, which the main window draws itself, so the user saw a dimmed window that took no input
    /// (2026-12-16). The WPF interface's dialogs are popup windows in front of the view.
    /// </summary>
    public static void SuspendAll(bool value)
    {
        NativeViewportWindow.SuspendAll(value);
        suspendedAll = value;
        SuspensionChanged?.Invoke();
    }

    // Only what was hidden for the dialog is shown after it: a view that is not visible for another reason stays so.
    private void ApplySuspension()
    {
        if (suspendedAll)
        {
            if (!IsVisible) return;
            hiddenForDialog = true;
            SetCurrentValue(IsVisibleProperty, false);
        }
        else if (hiddenForDialog)
        {
            hiddenForDialog = false;
            SetCurrentValue(IsVisibleProperty, true);
        }
    }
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

    internal (Avalonia.Point Requested, Avalonia.Point Actual, bool Succeeded, Avalonia.Rect Clip, bool ClipAvailable, uint Dpi, int ForegroundPid) LastRadialWarp
    {
        get
        {
            var info = window.LastRadialWarp;
            return (new Avalonia.Point(info.RequestedX, info.RequestedY),
                new Avalonia.Point(info.ActualX, info.ActualY),
                info.Succeeded,
                new Avalonia.Rect(info.ClipLeft, info.ClipTop, info.ClipWidth, info.ClipHeight),
                info.ClipAvailable, info.Dpi, info.ForegroundPid);
        }
    }

    internal Avalonia.Point WarpRadialCursor(Avalonia.Point screenPoint)
    {
        var (x, y) = window.WarpRadialCursor(screenPoint.X, screenPoint.Y);
        return new Avalonia.Point(x, y);
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) =>
        new PlatformHandle(window.Create(parent.Handle), "HWND");

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // A view that comes into a window while a dialog is open is hidden with the others, and one that was away when it closed is shown.
        SuspensionChanged += ApplySuspension;
        ApplySuspension();
        if (TopLevel.GetTopLevel(this) is { } top) top.ScalingChanged += OnScalingChanged;
        if (window.WindowHandle != 0)
            Dispatcher.UIThread.Post(() => { InvalidateMeasure(); InvalidateArrange(); window.EnsureVisible(); }, DispatcherPriority.Loaded);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        SuspensionChanged -= ApplySuspension;
        if (TopLevel.GetTopLevel(this) is { } top) top.ScalingChanged -= OnScalingChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScalingChanged(object? sender, EventArgs e)
    {
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 0;
        if (scale > 0) window.UpdateHandleScale(scale);
    }

    /// <summary>Destroys the native view immediately for deterministic teardown and graphics recovery.</summary>
    public void Dispose() => window.DestroyIfCreated();

    protected override void DestroyNativeControlCore(IPlatformHandle handle) => window.Destroy(handle.Handle);
}
