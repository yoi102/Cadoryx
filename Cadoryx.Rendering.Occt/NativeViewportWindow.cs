using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Rendering.Occt;

/// <summary>Telemetry for a cursor warp performed while opening or recentering the radial menu.</summary>
public readonly record struct NativeRadialWarpInfo(
    double RequestedX, double RequestedY,
    double ActualX, double ActualY,
    bool Succeeded,
    double ClipLeft, double ClipTop, double ClipWidth, double ClipHeight,
    bool ClipAvailable, uint Dpi, int ForegroundPid);

/// <summary>
/// Shared Win32 child window and OCCT viewport message/input pump used by both WPF (<c>HwndHost</c>)
/// and Avalonia (<c>NativeControlHost</c>). Uses an <see cref="UnmanagedCallersOnlyAttribute"/> window procedure
/// so it works identically under JIT and NativeAOT.
/// </summary>
public sealed class NativeViewportWindow
{
    private static readonly Dictionary<nint, NativeViewportWindow> Hosts = [];
    private static readonly string ClassName = "Cadoryx.Viewport." + Environment.ProcessId;
    private static readonly ushort Atom = Register();
    private static bool suspended;

    private readonly IAssetStore assets;
    private readonly Action<Action, bool> post;
    private readonly Func<bool> isVisible;
    private readonly Func<double> getScale;

    private nint hwnd;
    private bool contextClick;
    private bool doubleClick;
    private int doubleClickX, doubleClickY;
    private bool middleDouble;
    private int middleDoubleX, middleDoubleY;
    private bool mouseTracking;
    private int contextX, contextY;
    private long inputSequence;
    private bool radialActive;
    private bool radialKeyHeld;
    private int radialModifiers;
    private long lastAltMessageTick;
    private int swallowedButtons;

    public NativeViewportWindow(
        IAssetStore assets,
        Action<Action, bool> post,
        Func<bool> isVisible,
        Func<double> getScale)
    {
        this.assets = assets;
        this.post = post;
        this.isVisible = isVisible;
        this.getScale = getScale;
    }

    public bool RadialMenuEnabled { get; set; }
    public bool IsRadialActive => radialActive;
    public nint WindowHandle => hwnd;
    public OcctViewport? Viewport { get; private set; }
    public Func<bool>? IsMenuOpen { get; set; }
    public NativeRadialWarpInfo LastRadialWarp { get; private set; }

    public event EventHandler? Ready;
    public event EventHandler? Destroying;
    public event EventHandler<Exception>? Error;
    public event EventHandler<(int Key, int Modifiers)>? ShortcutPressed;
    public event EventHandler? FocusLost;
    public event EventHandler<(int ScreenX, int ScreenY)>? ContextMenuRequested;
    public event EventHandler<(int ClientX, int ClientY)>? DoubleClicked;
    public event EventHandler? MiddleDoubleClicked;
    public event EventHandler? MenuDismissRequested;
    public event EventHandler<(int ScreenX, int ScreenY, int Modifiers)>? RadialStarted;
    public event EventHandler<(int ScreenX, int ScreenY, int Modifiers)>? RadialMoved;
    public event EventHandler<int>? RadialModifiersChanged;
    public event EventHandler<(int ScreenX, int ScreenY, int Modifiers)>? RadialCompleted;
    public event EventHandler? RadialCancelled;
    public event EventHandler<int>? RadialWheel;
    public event EventHandler<string[]>? FilesDropped;

    public static int LiveCount => Hosts.Count;

    public static HashSet<(int Key, int Modifiers)> WindowKeys { get; set; } = [];

    public static void SuspendAll(bool value)
    {
        suspended = value;
        foreach (var (h, host) in Hosts)
        {
            if (value) host.CancelCapture();
            Native.ShowWindow(h, value ? 0 : 5);
        }
    }

    /// <summary>Ensures the native child window is shown after a visual-tree reparent/culture rebuild when not suspended.</summary>
    public void EnsureVisible()
    {
        if (hwnd != 0 && !suspended && isVisible())
            Native.ShowWindow(hwnd, 5);
    }

    public bool HasInputMethod
    {
        get
        {
            if (hwnd == 0) return false;
            var context = Native.ImmGetContext(hwnd);
            if (context == 0) return false;
            Native.ImmReleaseContext(hwnd, context);
            return true;
        }
    }

    public void FocusView()
    {
        if (hwnd != 0 && Native.GetFocus() != hwnd)
            Native.SetFocus(hwnd);
    }

    public void UpdateHandleScale(double scale)
    {
        try
        {
            if (Viewport is { } viewport)
                viewport.HandleScale = scale;
        }
        catch (Exception error)
        {
            Error?.Invoke(this, error);
        }
    }

    public nint Create(nint parentHandle)
    {
        _ = Atom;
        hwnd = Native.CreateWindowEx(
            0, ClassName, "",
            0x40000000 | 0x10000000 | 0x04000000 | 0x02000000,
            0, 0, 1, 1, parentHandle, 0, Native.GetModuleHandle(null), 0);
        if (hwnd == 0)
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        Hosts.Add(hwnd, this);
        // Detach IME so single-letter and digit keys arrive as plain key messages under CJK IMEs.
        Native.ImmAssociateContext(hwnd, 0);
        // Accept Explorer file drops directly onto the 3D viewport HWND (otherwise Win32 airspace swallows MainWindow.AllowDrop).
        Native.DragAcceptFiles(hwnd, true);
        try
        {
            Viewport = new OcctViewport(hwnd, assets);
            Viewport.HandleScale = ResolveScale();
            Viewport.Resize();
        }
        catch
        {
            Hosts.Remove(hwnd);
            Native.DestroyWindow(hwnd);
            hwnd = 0;
            throw;
        }
        if (suspended)
            Native.ShowWindow(hwnd, 0);
        post(() =>
        {
            if (Viewport is not null)
                Ready?.Invoke(this, EventArgs.Empty);
        }, false);
        return hwnd;
    }

    public void Destroy(nint handle)
    {
        if (handle == 0 || (handle != hwnd && !Hosts.ContainsKey(handle)))
            return;
        Exception? failure = null;
        void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception error)
            {
                if (failure is null) failure = error;
                else if (!ReferenceEquals(failure, error))
                {
                    const string key = "Cadoryx.ViewportHost.CleanupFailures";
                    if (failure.Data[key] is not List<Exception> additional)
                    {
                        additional = [];
                        failure.Data[key] = additional;
                    }
                    additional.Add(error);
                }
            }
        }
        Cleanup(() => Destroying?.Invoke(this, EventArgs.Empty));
        contextClick = false;
        inputSequence++;
        Cleanup(CancelRadial);
        radialKeyHeld = false;
        var closing = Viewport;
        Viewport = null;
        Cleanup(() => { if (Native.GetCapture() == handle) Native.ReleaseCapture(); });
        Cleanup(() => closing?.Dispose());
        Hosts.Remove(handle);
        Cleanup(() => { Native.DestroyWindow(handle); });
        if (hwnd == handle) hwnd = 0;
        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public void DestroyIfCreated()
    {
        if (hwnd != 0)
            Destroy(hwnd);
    }

    public static bool IsViewKey(int key, int modifiers) =>
        modifiers == 0 && key is (>= 0x60 and <= 0x69) or 0x6E or 0x6B or 0x6D or 0x24 or (>= 0x31 and <= 0x34) or 0x43 or 0x4C
        || IsVisibilityKey(key, modifiers)
        || IsTransformKey(key, modifiers)
        || IsViewTurnKey(key, modifiers)
        || IsWalkKey(key, modifiers);

    public static bool IsWindowKey(int key, int modifiers) =>
        modifiers == 0 && key is 0x72 or 0x7A || modifiers == 4 && key == 0x7A;

    public static bool IsPassedToWindow(int key, int modifiers) =>
        IsWindowKey(key, modifiers) || WindowKeys.Contains((key, modifiers));

    public static bool ActsOnceWhileHeld(int key, int modifiers) =>
        IsWindowKey(key, modifiers) || key is >= 0x70 and <= 0x7B && WindowKeys.Contains((key, modifiers));

    public static bool IsWalkKey(int key, int modifiers) => modifiers == 1 && key == 0x46;

    public static bool IsViewTurnKey(int key, int modifiers) =>
        modifiers == 1 && key is 0x25 or 0x27 or 0x23 || modifiers == 0 && key == 0x23;

    public static bool IsTransformKey(int key, int modifiers) =>
        modifiers == 0 && key is 0x47 or 0x52 or 0x58 or 0x59 or 0x5A or 0x43 or (>= 0x30 and <= 0x39) or 0xBD or 0xBE or 0x08
        || modifiers == 1 && key is 0x58 or 0x59 or 0x5A or 0x44;

    public static bool IsSelectionHistoryKey(int key, int modifiers) =>
        modifiers == 4 && key is 0x25 or 0x27;

    public static bool IsVisibilityKey(int key, int modifiers) =>
        key == 0x48 && modifiers is 0 or 1 or 4;

    public static bool IsRadialTrigger(int key, nint keyData)
    {
        int scanCode = (int)(((long)keyData >> 16) & 0xFF);
        return scanCode == 0x29 || scanCode == 0 && key == 0xC0;
    }

    public bool HandleRadialKey(uint message, int key, nint keyData)
    {
        if (!IsRadialTrigger(key, keyData)) return false;
        if (message is 0x101 or 0x105 or 0x291)
        {
            if (!radialKeyHeld) return false;
            radialKeyHeld = false;
            var complete = radialActive;
            radialActive = false;
            if (complete) RadialCompleted?.Invoke(this, RadialPoint(contextX, contextY, radialModifiers));
            if (Native.GetCapture() == hwnd) Native.ReleaseCapture();
            return true;
        }
        if (message is not (0x100 or 0x104 or 0x290)) return false;
        if (radialKeyHeld)
        {
            if (radialActive || (((long)keyData >> 30) & 1) != 0) return true;
            radialKeyHeld = false;
        }
        if (!RadialMenuEnabled || suspended || hwnd == 0 || Viewport is not { } viewport || viewport.HasPointerCapture ||
            Native.GetKeyState(0x11) < 0 || Native.GetKeyState(0x10) < 0 || Native.GetKeyState(0x12) < 0)
            return false;
        if (!Native.GetClientRect(hwnd, out var bounds) || bounds.Right <= 0 || bounds.Bottom <= 0) return false;
        radialKeyHeld = true;
        radialActive = true;
        radialModifiers = 0;
        contextClick = false;
        inputSequence++;
        contextX = bounds.Right / 2;
        contextY = bounds.Bottom / 2;
        if (Native.GetFocus() != hwnd) Native.SetFocus(hwnd);
        if (Native.GetCapture() != hwnd) Native.SetCapture(hwnd);
        RadialStarted?.Invoke(this, RadialPoint(contextX, contextY, 0));
        return true;
    }

    public (double X, double Y) WarpRadialCursor(double screenX, double screenY)
    {
        if (!radialActive || hwnd == 0) return (screenX, screenY);
        var point = new Point { x = (int)Math.Round(screenX), y = (int)Math.Round(screenY) };
        bool clipAvailable = Native.GetClipCursor(out var clip);
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out int foregroundPid);
        bool succeeded = Native.SetCursorPos(point.x, point.y);
        if (!Native.GetCursorPos(out var actual)) actual = point;
        point = actual;
        LastRadialWarp = new NativeRadialWarpInfo(
            screenX, screenY, actual.x, actual.y, succeeded,
            clip.Left, clip.Top, Math.Max(0, clip.Right - clip.Left), Math.Max(0, clip.Bottom - clip.Top),
            clipAvailable, Native.GetDpiForWindow(hwnd), foregroundPid);
        Native.ScreenToClient(hwnd, ref point);
        contextX = point.x;
        contextY = point.y;
        return (actual.x, actual.y);
    }

    public void NotifyRadialKey(uint message, int key)
    {
        if (!radialActive) return;
        if (key is 0x12 or 0xA4 or 0xA5) lastAltMessageTick = Environment.TickCount64;
        int previous = radialModifiers;
        UpdateRadialModifier(message, key);
        if (radialModifiers != previous) RadialModifiersChanged?.Invoke(this, radialModifiers);
    }

    private double ResolveScale()
    {
        var scale = getScale();
        if (scale > 0) return scale;
        return hwnd != 0 && Native.GetDpiForWindow(hwnd) is > 0 and var dpi ? dpi / 96.0 : 1.0;
    }

    private void CancelCapture()
    {
        contextClick = false;
        inputSequence++;
        CancelRadial();
        Viewport?.CancelInput();
        if (Native.GetCapture() == hwnd) Native.ReleaseCapture();
    }

    private void CancelRadial()
    {
        if (!radialActive) return;
        radialActive = false;
        RadialCancelled?.Invoke(this, EventArgs.Empty);
    }

    private (int ScreenX, int ScreenY, int Modifiers) RadialPoint(int x, int y, int modifiers)
    {
        var point = new Point { x = x, y = y };
        Native.ClientToScreen(hwnd, ref point);
        return (point.x, point.y, modifiers);
    }

    private static bool IsModifierKey(int key) => key is 0x10 or 0x11 or 0x12 or >= 0xA0 and <= 0xA5 or 0x5B or 0x5C;

    private static bool RepeatsWhileHeld(int key) => key is 0x62 or 0x64 or 0x66 or 0x68 or 0x6B or 0x6D or 0x08;

    private void UpdateRadialModifier(uint message, int key)
    {
        int bit = key switch
        {
            0x10 or 0xA0 or 0xA1 => 1,
            0x11 or 0xA2 or 0xA3 => 2,
            0x12 or 0xA4 or 0xA5 => 4,
            _ => 0
        };
        if (bit == 0) return;
        if (message is 0x100 or 0x104) radialModifiers |= bit;
        else radialModifiers &= ~bit;
    }

    private bool KeepRadialDuringAltTransition()
    {
        if (!radialActive || !radialKeyHeld) return false;
        var foreground = Native.GetForegroundWindow();
        var foregroundIsOurs = foreground != 0 && Native.GetWindowThreadProcessId(foreground, out var processId) != 0 &&
            processId == Environment.ProcessId;
        if (!foregroundIsOurs && Native.GetCapture() != hwnd) return false;
        var altJustReleased = (radialModifiers & 4) != 0 && Native.GetKeyState(0x12) >= 0;
        if (!altJustReleased && Environment.TickCount64 - lastAltMessageTick > 500) return false;
        if (altJustReleased)
        {
            radialModifiers &= ~4;
            RadialModifiersChanged?.Invoke(this, radialModifiers);
        }
        post(() =>
        {
            var foregroundNow = Native.GetForegroundWindow();
            if (radialActive && radialKeyHeld && hwnd != 0 && Native.GetCapture() != hwnd && foregroundNow != 0 &&
                Native.GetWindowThreadProcessId(foregroundNow, out var owner) != 0 && owner == Environment.ProcessId)
                Native.SetCapture(hwnd);
        }, false);
        return true;
    }

    private void KeepWalkCursorInside(OcctViewport viewport, int x, int y)
    {
        if (!Native.GetClientRect(hwnd, out var bounds) || bounds.Right <= 40 || bounds.Bottom <= 40) return;
        int width = bounds.Right, height = bounds.Bottom;
        if (x >= width / 4 && x <= width * 3 / 4 && y >= height / 4 && y <= height * 3 / 4) return;
        var screen = new Point { x = width / 2, y = height / 2 };
        Native.ClientToScreen(hwnd, ref screen);
        if (!Native.SetCursorPos(screen.x, screen.y) || !Native.GetCursorPos(out var actual) || actual.x != screen.x || actual.y != screen.y) return;
        viewport.RebaseWalk(width / 2, height / 2);
    }

    private static bool DismissMenus()
    {
        List<NativeViewportWindow>? open = null;
        foreach (var host in Hosts.Values)
        {
            if (host.IsMenuOpen?.Invoke() == true)
                (open ??= []).Add(host);
        }
        if (open is null) return false;
        foreach (var owner in open)
            owner.MenuDismissRequested?.Invoke(owner, EventArgs.Empty);
        return true;
    }

    private bool WithinContextSlop(int x, int y)
    {
        uint dpi = hwnd != 0 ? Native.GetDpiForWindow(hwnd) : 96;
        if (dpi == 0) dpi = 96;
        return Math.Abs(x - contextX) <= Native.GetSystemMetricsForDpi(68, dpi)
            && Math.Abs(y - contextY) <= Native.GetSystemMetricsForDpi(69, dpi);
    }

    [UnmanagedCallersOnly]
    private static nint Process(nint hwnd, uint message, nuint w, nint l)
    {
        if (!Hosts.TryGetValue(hwnd, out var host) || host.Viewport is not { } viewer)
            return Native.DefWindowProc(hwnd, message, w, l);
        try
        {
            int x = unchecked((short)((long)l & 65535)), y = unchecked((short)(((long)l >> 16) & 65535));
            int modifiers = (Native.GetKeyState(0x10) < 0 ? 1 : 0) | (Native.GetKeyState(0x11) < 0 ? 2 : 0) | (Native.GetKeyState(0x12) < 0 ? 4 : 0);
            switch (message)
            {
                case 0x100:
                case 0x101:
                case 0x104:
                case 0x105:
                case 0x290:
                case 0x291:
                    if (host.HandleRadialKey(message, (int)w, l)) return 0;
                    if (host.radialActive)
                    {
                        if ((message is 0x100 or 0x104) && (int)w == 27) { host.CancelCapture(); return 0; }
                        host.NotifyRadialKey(message, (int)w);
                        return 0;
                    }
                    if (message == 0x104 && (IsVisibilityKey((int)w, modifiers) || IsSelectionHistoryKey((int)w, modifiers) || IsPassedToWindow((int)w, modifiers)))
                    {
                        if (((long)l & 0x40000000) == 0)
                        {
                            var shown = ((int)w, modifiers);
                            host.post(() => host.ShortcutPressed?.Invoke(host, shown), false);
                        }
                        return 0;
                    }
                    if (message is 0x101 or 0x104 or 0x105 or 0x290 or 0x291) break;
                    int key = (int)w;
                    if (((long)l & 0x40000000) != 0 && key is 0x2E or 0x20 or 0x0D) return 0;
                    if (((long)l & 0x40000000) != 0 && IsViewKey(key, modifiers) && !RepeatsWhileHeld(key)) return 0;
                    if (((long)l & 0x40000000) != 0 && ActsOnceWhileHeld(key, modifiers)) return 0;
                    if (key == 27 || (key is 0x2E or 0x46 or 0x20 or 0x0D) && modifiers == 0 || ((modifiers & 2) != 0 && !IsModifierKey(key)) || IsViewKey(key, modifiers) || IsPassedToWindow(key, modifiers))
                    {
                        if (key == 27 && !viewer.IsKeyedTransform) host.CancelCapture();
                        var shortcut = (key, modifiers);
                        host.post(() => host.ShortcutPressed?.Invoke(host, shortcut), false);
                        return 0;
                    }
                    break;
                case 0x215:
                    if (l != hwnd)
                    {
                        if (host.KeepRadialDuringAltTransition()) return 0;
                        host.contextClick = false;
                        host.inputSequence++;
                        host.CancelRadial();
                        viewer.CancelInput(keepKeyedTransform: true);
                    }
                    return 0;
                case 0x7B:
                    return 0;
                case 8:
                    host.FocusLost?.Invoke(host, EventArgs.Empty);
                    if (Native.GetCapture() == hwnd) break;
                    if (host.KeepRadialDuringAltTransition()) return 0;
                    host.CancelCapture();
                    break;
                case 0x1F:
                    if (host.KeepRadialDuringAltTransition()) return 0;
                    host.CancelCapture();
                    break;
                case 5:
                    viewer.Resize();
                    return 0;
                case 15:
                    viewer.Redraw();
                    break;
                case 20:
                    return 1;
                case 0x200:
                    if (!host.mouseTracking)
                    {
                        var tracking = new TrackMouseEventInfo { Size = (uint)Marshal.SizeOf<TrackMouseEventInfo>(), Flags = 2, Window = hwnd };
                        host.mouseTracking = Native.TrackMouseEvent(ref tracking);
                    }
                    int buttons = ((w & 1) != 0 ? 1 : 0) | ((w & 0x10) != 0 ? 2 : 0) | ((w & 2) != 0 ? 4 : 0);
                    host.swallowedButtons &= buttons;
                    buttons &= ~host.swallowedButtons;
                    if (host.radialActive)
                    {
                        host.contextX = x;
                        host.contextY = y;
                        host.RadialMoved?.Invoke(host, host.RadialPoint(x, y, host.radialModifiers));
                        return 0;
                    }
                    if (host.contextClick)
                    {
                        if (buttons == 4 && modifiers == 0 && host.WithinContextSlop(x, y)) return 0;
                        host.contextClick = false;
                    }
                    viewer.PointerMoved(x, y, buttons, modifiers);
                    if (viewer.IsWalking) host.KeepWalkCursorInside(viewer, x, y);
                    return 0;
                case 0x2A3:
                    host.mouseTracking = false;
                    viewer.PointerExited();
                    return 0;
                case 0x201:
                case 0x203:
                case 0x207:
                case 0x209:
                case 0x204:
                case 0x206:
                    {
                        int pressed = message is 0x201 or 0x203 ? 1 : message is 0x207 or 0x209 ? 2 : 4;
                        host.swallowedButtons &= ~pressed;
                        if (DismissMenus())
                        {
                            host.swallowedButtons |= pressed;
                            host.contextClick = false;
                            host.doubleClick = false;
                            host.middleDouble = false;
                            host.inputSequence++;
                            return 0;
                        }
                    }
                    host.CancelRadial();
                    host.inputSequence++;
                    host.doubleClick = message == 0x203;
                    if (message is 0x201 or 0x203) { host.doubleClickX = x; host.doubleClickY = y; }
                    host.middleDouble = message == 0x209;
                    if (message == 0x209) { host.middleDoubleX = x; host.middleDoubleY = y; }
                    host.contextClick = message == 0x204 && !viewer.HasPointerCapture && modifiers == 0 && !viewer.IsWalking;
                    host.contextX = x;
                    host.contextY = y;
                    if (Native.GetFocus() != hwnd) Native.SetFocus(hwnd);
                    if (Native.GetCapture() != hwnd) Native.SetCapture(hwnd);
                    viewer.PointerPressed(message is 0x201 or 0x203 ? 0 : message is 0x207 or 0x209 ? 1 : 2, x, y, modifiers);
                    return 0;
                case 0x202:
                case 0x208:
                case 0x205:
                    {
                        int released = message == 0x202 ? 1 : message == 0x208 ? 2 : 4;
                        if ((host.swallowedButtons & released) != 0)
                        {
                            host.swallowedButtons &= ~released;
                            return 0;
                        }
                    }
                    bool showMenu = message == 0x205 && host.contextClick && host.WithinContextSlop(x, y) && modifiers == 0;
                    bool doubleClicked = message == 0x202 && host.doubleClick && Math.Abs(x - host.doubleClickX) <= 4 && Math.Abs(y - host.doubleClickY) <= 4;
                    bool middleDoubleClicked = message == 0x208 && host.middleDouble && Math.Abs(x - host.middleDoubleX) <= 4 && Math.Abs(y - host.middleDoubleY) <= 4;
                    host.doubleClick = false;
                    host.middleDouble = false;
                    host.contextClick = false;
                    try { viewer.PointerReleased(message == 0x202 ? 0 : message == 0x208 ? 1 : 2, x, y, modifiers); }
                    finally { if (!viewer.HasPointerCapture && Native.GetCapture() == hwnd) Native.ReleaseCapture(); }
                    if (middleDoubleClicked)
                    {
                        long sequence = host.inputSequence;
                        host.post(() =>
                        {
                            if (host.hwnd == hwnd && host.Viewport is not null && !suspended && sequence == host.inputSequence)
                                host.MiddleDoubleClicked?.Invoke(host, EventArgs.Empty);
                        }, false);
                    }
                    if (doubleClicked)
                    {
                        long sequence = host.inputSequence;
                        host.post(() =>
                        {
                            if (host.hwnd == hwnd && host.Viewport is not null && !suspended && sequence == host.inputSequence)
                                host.DoubleClicked?.Invoke(host, (x, y));
                        }, true);
                    }
                    if (showMenu)
                    {
                        var screen = new Point { x = x, y = y };
                        Native.ClientToScreen(hwnd, ref screen);
                        long sequence = host.inputSequence;
                        host.post(() =>
                        {
                            if (host.hwnd == hwnd && host.Viewport is not null && !suspended && host.isVisible() && sequence == host.inputSequence)
                                host.ContextMenuRequested?.Invoke(host, (screen.x, screen.y));
                        }, false);
                    }
                    return 0;
                case 0x20A:
                    if (host.radialActive)
                    {
                        host.RadialWheel?.Invoke(host, unchecked((short)((w >> 16) & 65535)));
                        return 0;
                    }
                    host.CancelRadial();
                    host.contextClick = false;
                    host.inputSequence++;
                    var point = new Point { x = x, y = y };
                    Native.ScreenToClient(hwnd, ref point);
                    viewer.MouseWheel(unchecked((short)((w >> 16) & 65535)), point.x, point.y, modifiers);
                    return 0;
                case 0x233:
                    {
                        var files = ReadDroppedFiles((nint)w);
                        if (files.Length > 0)
                            host.post(() => host.FilesDropped?.Invoke(host, files), false);
                        return 0;
                    }
            }
        }
        catch (Exception ex)
        {
            host.post(() => host.Error?.Invoke(host, ex), false);
        }
        return Native.DefWindowProc(hwnd, message, w, l);
    }

    private static unsafe string[] ReadDroppedFiles(nint hDrop)
    {
        if (hDrop == 0) return [];
        try
        {
            uint count = Native.DragQueryFile(hDrop, 0xFFFFFFFFu, null, 0);
            if (count == 0 || count > 256) return [];
            var paths = new List<string>((int)count);
            for (uint index = 0; index < count; index++)
            {
                uint chars = Native.DragQueryFile(hDrop, index, null, 0);
                if (chars == 0 || chars > 32767) continue;
                var buffer = new char[chars + 1];
                fixed (char* ptr = buffer)
                {
                    uint copied = Native.DragQueryFile(hDrop, index, ptr, (uint)buffer.Length);
                    if (copied > 0) paths.Add(new string(ptr, 0, (int)copied));
                }
            }
            return [.. paths];
        }
        finally { Native.DragFinish(hDrop); }
    }

    private static ushort Register()
    {
        var info = new WindowClass
        {
            Size = (uint)Marshal.SizeOf<WindowClass>(),
            Style = 0x28,
            Procedure = ProcedurePointer(),
            Instance = Native.GetModuleHandle(null),
            Cursor = Native.LoadCursor(0, 32512),
            Name = ClassName
        };
        var result = Native.RegisterClassEx(in info);
        return result != 0 ? result : throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    private static unsafe nint ProcedurePointer() => (nint)(delegate* unmanaged<nint, uint, nuint, nint, nint>)&Process;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size, Style;
        public nint Procedure;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? Menu;
        public string Name;
        public nint SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackMouseEventInfo { public uint Size, Flags; public nint Window; public uint HoverTime; }

    private static class Native
    {
        [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)] internal static extern nint GetModuleHandle(string? name);
        [DllImport("user32.dll", EntryPoint = "RegisterClassExW", SetLastError = true)] internal static extern ushort RegisterClassEx(in WindowClass info);
        [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode, SetLastError = true)] internal static extern nint CreateWindowEx(uint ex, string cls, string title, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);
        [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] internal static extern nint DefWindowProc(nint hwnd, uint message, nuint w, nint l);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool DestroyWindow(nint hwnd);
        [DllImport("user32.dll", EntryPoint = "LoadCursorW")] internal static extern nint LoadCursor(nint instance, int name);
        [DllImport("user32.dll")] internal static extern nint SetFocus(nint hwnd);
        [DllImport("user32.dll")] internal static extern nint GetFocus();
        [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out int processId);
        [DllImport("user32.dll")] internal static extern nint SetCapture(nint hwnd);
        [DllImport("user32.dll")] internal static extern nint GetCapture();
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ReleaseCapture();
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ScreenToClient(nint hwnd, ref Point point);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ClientToScreen(nint hwnd, ref Point point);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(nint hwnd, out Rect rect);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] internal static extern short GetKeyState(int key);
        [DllImport("user32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool TrackMouseEvent(ref TrackMouseEventInfo info);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClipCursor(out Rect rect);
        [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(nint hwnd);
        [DllImport("user32.dll")] internal static extern int GetSystemMetricsForDpi(int index, uint dpi);
        [DllImport("imm32.dll")] internal static extern nint ImmAssociateContext(nint hwnd, nint context);
        [DllImport("imm32.dll")] internal static extern nint ImmGetContext(nint hwnd);
        [DllImport("imm32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ImmReleaseContext(nint hwnd, nint context);
        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ShowWindow(nint hwnd, int command);
        [DllImport("shell32.dll")] internal static extern void DragAcceptFiles(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool accept);
        [DllImport("shell32.dll", EntryPoint = "DragQueryFileW", CharSet = CharSet.Unicode)] internal static extern unsafe uint DragQueryFile(nint hDrop, uint fileIndex, char* buffer, uint capacity);
        [DllImport("shell32.dll")] internal static extern void DragFinish(nint hDrop);
    }
}
