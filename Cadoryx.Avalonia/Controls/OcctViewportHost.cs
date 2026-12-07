using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering.Occt;
using Cadoryx.Kernel.Abstractions.Assets;

namespace Cadoryx.Ava.Controls;

public sealed record RadialPointerEventArgs(Avalonia.Point ScreenPoint, int Modifiers);

/// <summary>Win32-only host. OCCT ownership and input translation live in Rendering.Occt.</summary>
/// <summary>A key pressed in the native viewport: virtual key and modifiers (1 Shift, 2 Ctrl, 4 Alt).</summary>
public readonly record struct ViewportShortcut(int Key,int Modifiers);

/// <summary>
/// The native OCCT viewer in a Win32 child window, hosted by Avalonia's <see cref="NativeControlHost"/>: the port of the WPF
/// interface's HwndHost (Cadoryx.wpf/Controls/OcctViewportHost.cs), with the same window class, messages and keys. The window
/// procedure is an unmanaged entry point, as NativeAOT wants it.
/// </summary>
public sealed partial class OcctViewportHost(IAssetStore assets) : NativeControlHost
{
    private static readonly Dictionary<nint,OcctViewportHost> Hosts=[];
    private static readonly string ClassName="Cadoryx.Viewport."+Environment.ProcessId;
    private static readonly ushort Atom=Register();
    private nint hwnd;
    private bool contextClick;
    // The second press of a left double-click (WM_LBUTTONDBLCLK): its release reports DoubleClicked.
    private bool doubleClick;
    private int doubleClickX,doubleClickY;
    // The second press of a middle double-click (WM_MBUTTONDBLCLK): its release where it was pressed reports MiddleDoubleClicked.
    private bool middleDouble;
    private int middleDoubleX,middleDoubleY;
    private bool mouseTracking;
    private int contextX,contextY;
    private long inputSequence;
    private bool radialActive;
    private bool radialKeyHeld;
    private int radialModifiers;
    private long lastAltMessageTick;
    public bool RadialMenuEnabled { get; set; }
    internal bool IsRadialActive => radialActive;
    public event EventHandler<RadialPointerEventArgs>? RadialStarted;
    public event EventHandler<RadialPointerEventArgs>? RadialMoved;
    public event EventHandler<int>? RadialModifiersChanged;
    public event EventHandler<RadialPointerEventArgs>? RadialCompleted;
    public event EventHandler? RadialCancelled;
    public event EventHandler<int>? RadialWheel;
    private static bool suspended;
    internal static int LiveCount=>Hosts.Count;
    public static void SuspendAll(bool value)
    {suspended=value;foreach(var (h,host) in Hosts){if(value)host.CancelCapture();Native.ShowWindow(h,value?0:5);}}
    private void CancelCapture()
    {contextClick=false;inputSequence++;CancelRadial();Viewport?.CancelInput();if(Native.GetCapture()==hwnd)Native.ReleaseCapture();}
    /// <summary>Gives the 3D view the keyboard, as a click in it does (a menu that started a keyed move took it away).</summary>
    public void FocusView(){if(hwnd!=0&&Native.GetFocus()!=hwnd)Native.SetFocus(hwnd);}
    private void CancelRadial()
    {if(!radialActive)return;radialActive=false;RadialCancelled?.Invoke(this,EventArgs.Empty);}
    private RadialPointerEventArgs RadialPoint(int x,int y,int modifiers)
    {var point=new Point{x=x,y=y};Native.ClientToScreen(hwnd,ref point);return new(new(point.x,point.y),modifiers);}
    private static bool IsModifierKey(int key)=>key is 0x10 or 0x11 or 0x12 or >=0xA0 and <=0xA5 or 0x5B or 0x5C;
    /// <summary>
    /// A key the 3D view answers itself while it has the keyboard, without a modifier: the numeric keypad's digits, point, plus
    /// and minus (the views, the turns, the zoom), Home (fit all) and 1 to 4 on the main row (the display modes). With Ctrl the
    /// keypad's keys reach the view as every Ctrl combination does.
    /// </summary>
    internal static bool IsViewKey(int key,int modifiers)=>
        modifiers==0&&key is (>=0x60 and <=0x69) or 0x6E or 0x6B or 0x6D or 0x24 or (>=0x31 and <=0x34) or 0x43 or 0x4C||IsVisibilityKey(key,modifiers)||IsTransformKey(key,modifiers)||
        IsViewTurnKey(key,modifiers)||IsWalkKey(key,modifiers);
    /// <summary>
    /// Shift+Left and Shift+Right turn the picture by a quarter, End goes back to the remembered view and Shift+End remembers it, as in
    /// FreeCAD (2026-12-04).
    /// </summary>
    /// <summary>
    /// F3 (the command search), F11 (the 3D view takes the whole window) and Alt+F11 (the window takes the whole screen) are the
    /// window's keys; the 3D view passes them on while it has the keyboard (2026-12-05).
    /// </summary>
    internal static bool IsWindowKey(int key,int modifiers)=>modifiers==0&&key is 0x72 or 0x7A||modifiers==4&&key==0x7A;
    /// <summary>
    /// The keys of the main window's shortcuts as they are now (virtual key and modifiers), set by the window whenever it binds them
    /// (2026-12-05: the user can change them). The 3D view passes them on too.
    /// </summary>
    internal static HashSet<(int Key,int Modifiers)> WindowKeys {get;set;}=[];
    /// <summary>A key the 3D view passes on to the window: one of its fixed keys or one of its shortcuts as they are now.</summary>
    internal static bool IsPassedToWindow(int key,int modifiers)=>IsWindowKey(key,modifiers)||WindowKeys.Contains((key,modifiers));
    /// <summary>A held key of the window that acts once and does not repeat: the fixed keys and every function key (a held Ctrl+Z still repeats).</summary>
    internal static bool ActsOnceWhileHeld(int key,int modifiers)=>IsWindowKey(key,modifiers)||key is >=0x70 and <=0x7B&&WindowKeys.Contains((key,modifiers));
    /// <summary>Shift+F walks through the model (2026-12-05; the key of Blender's fly and walk navigation).</summary>
    internal static bool IsWalkKey(int key,int modifiers)=>modifiers==1&&key==0x46;
    internal static bool IsViewTurnKey(int key,int modifiers)=>modifiers==1&&key is 0x25 or 0x27 or 0x23||modifiers==0&&key==0x23;
    /// <summary>
    /// The keys of a move or a turn steered from the keyboard (2026-12-04, as Blender's): G and R start one; X, Y and Z choose its
    /// axis; the digits, the point, the minus sign and Backspace type its amount. Outside one, the view gives the digits and the
    /// keypad their other meanings.
    /// Shift with X, Y or Z keeps a move in the plane across that axis and C lets it follow the mouse freely; Shift+D duplicates the
    /// selection and starts a move (Blender's keys).
    /// </summary>
    internal static bool IsTransformKey(int key,int modifiers)=>
        modifiers==0&&key is 0x47 or 0x52 or 0x58 or 0x59 or 0x5A or 0x43 or (>=0x30 and <=0x39) or 0xBD or 0xBE or 0x08||
        modifiers==1&&key is 0x58 or 0x59 or 0x5A or 0x44;
    /// <summary>Alt+Left selects what was selected before, Alt+Right what was selected after it (2026-12-04, FreeCAD's selection back and forward).</summary>
    internal static bool IsSelectionHistoryKey(int key,int modifiers)=>modifiers==4&&key is 0x25 or 0x27;
    /// <summary>H hides the selection, Shift+H shows only it and Alt+H shows everything again, as in Blender (2026-12-04).</summary>
    internal static bool IsVisibilityKey(int key,int modifiers)=>key==0x48&&modifiers is 0 or 1 or 4;
    // The keypad's 2, 4, 6, 8 (turn by a step) and plus and minus (zoom by a step).
    // And Backspace, which takes a typed amount back character by character.
    private static bool RepeatsWhileHeld(int key)=>key is 0x62 or 0x64 or 0x66 or 0x68 or 0x6B or 0x6D or 0x08;
    internal static bool IsRadialTrigger(int key,nint keyData)
    {
        // The key below Escape has scan code 0x29 on the supported PC layouts.
        // Its virtual key changes with the active keyboard layout/IME (for example,
        // VK_OEM_3 on US and VK_KANJI on Japanese). Synthetic smoke messages have
        // no scan code, so retain VK_OEM_3 as a compatibility fallback for them.
        int scanCode=(int)(((long)keyData>>16)&0xFF);
        return scanCode==0x29||scanCode==0&&key==0xC0;
    }
    internal bool HandleRadialKey(uint message,int key,nint keyData)
    {
        if(!IsRadialTrigger(key,keyData))return false;
        if(message is 0x101 or 0x105 or 0x291)
        {
            if(!radialKeyHeld)return false;
            radialKeyHeld=false;
            var complete=radialActive;
            radialActive=false;
            if(complete)RadialCompleted?.Invoke(this,RadialPoint(contextX,contextY,radialModifiers));
            if(Native.GetCapture()==hwnd)Native.ReleaseCapture();
            return true;
        }
        if(message is not (0x100 or 0x104 or 0x290))return false;
        if(radialKeyHeld)
        {
            if(radialActive||(((long)keyData>>30)&1)!=0)return true; // Held key or auto-repeat after cancellation.
            // An IME can consume the key-up after focus/capture cancellation. A
            // fresh physical key-down must recover instead of leaving the menu stuck off.
            radialKeyHeld=false;
        }
        if(!RadialMenuEnabled||suspended||hwnd==0||Viewport is not {} viewport||viewport.HasPointerCapture||
            Native.GetKeyState(0x11)<0||Native.GetKeyState(0x10)<0||Native.GetKeyState(0x12)<0)
            return false; // Preserve Ctrl+` and typing shortcuts.
        if(!Native.GetClientRect(hwnd,out var bounds)||bounds.Right<=0||bounds.Bottom<=0)return false;
        radialKeyHeld=true;radialActive=true;radialModifiers=0;
        contextClick=false;inputSequence++;
        contextX=bounds.Right/2;contextY=bounds.Bottom/2;
        if(Native.GetFocus()!=hwnd)Native.SetFocus(hwnd);
        if(Native.GetCapture()!=hwnd)Native.SetCapture(hwnd);
        var center=RadialPoint(contextX,contextY,0);
        RadialStarted?.Invoke(this,center);
        return true;
    }
    internal (Avalonia.Point Requested,Avalonia.Point Actual,bool Succeeded,Avalonia.Rect Clip,bool ClipAvailable,uint Dpi,int ForegroundPid) LastRadialWarp {get;private set;}
    internal Avalonia.Point WarpRadialCursor(Avalonia.Point screenPoint)
    {
        if(!radialActive||hwnd==0)return screenPoint;
        var point=new Point{x=(int)Math.Round(screenPoint.X),y=(int)Math.Round(screenPoint.Y)};
        bool clipAvailable=Native.GetClipCursor(out var clip);
        Native.GetWindowThreadProcessId(Native.GetForegroundWindow(),out int foregroundPid);
        bool succeeded=Native.SetCursorPos(point.x,point.y);
        if(!Native.GetCursorPos(out var actual))actual=point;
        point=actual;
        LastRadialWarp=(screenPoint,new(actual.x,actual.y),succeeded,
            new(clip.Left,clip.Top,Math.Max(0,clip.Right-clip.Left),Math.Max(0,clip.Bottom-clip.Top)),clipAvailable,Native.GetDpiForWindow(hwnd),foregroundPid);
        Native.ScreenToClient(hwnd,ref point);
        contextX=point.x;contextY=point.y;
        return new(actual.x,actual.y);
    }
    private void UpdateRadialModifier(uint message,int key)
    {
        int bit=key switch
        {
            0x10 or 0xA0 or 0xA1 => 1, // Shift
            0x11 or 0xA2 or 0xA3 => 2, // Ctrl
            0x12 or 0xA4 or 0xA5 => 4, // Alt (WM_SYSKEY*)
            _ => 0
        };
        if(bit==0)return;
        if(message is 0x100 or 0x104)radialModifiers|=bit;
        else radialModifiers&=~bit;
    }
    internal void NotifyRadialKey(uint message,int key)
    {
        if(!radialActive)return;
        if(key is 0x12 or 0xA4 or 0xA5)lastAltMessageTick=Environment.TickCount64;
        int previous=radialModifiers;
        UpdateRadialModifier(message,key);
        if(radialModifiers!=previous)RadialModifiersChanged?.Invoke(this,radialModifiers);
    }
    private bool KeepRadialDuringAltTransition()
    {
        if(!radialActive||!radialKeyHeld)return false;
        var foreground=Native.GetForegroundWindow();
        var foregroundIsOurs=foreground!=0&&Native.GetWindowThreadProcessId(foreground,out var processId)!=0&&
            processId==Environment.ProcessId;
        // A key-menu transition can send cancel/capture messages while this host still owns
        // capture, even when the foreground query is temporarily stale.
        if(!foregroundIsOurs&&Native.GetCapture()!=hwnd)
            return false;
        var altJustReleased=(radialModifiers&4)!=0&&Native.GetKeyState(0x12)>=0;
        if(!altJustReleased&&Environment.TickCount64-lastAltMessageTick>500)return false;
        if(altJustReleased)
        {radialModifiers&=~4;RadialModifiersChanged?.Invoke(this,radialModifiers);}
        Dispatcher.UIThread.Post(()=>
        {
            var foregroundNow=Native.GetForegroundWindow();
            if(radialActive&&radialKeyHeld&&hwnd!=0&&Native.GetCapture()!=hwnd&&foregroundNow!=0&&
               Native.GetWindowThreadProcessId(foregroundNow,out var owner)!=0&&owner==Environment.ProcessId)
                Native.SetCapture(hwnd);
        });
        return true;
    }
    /// <summary>Whether an input method is attached to the view's window; it is detached when the window is made.</summary>
    internal bool HasInputMethod
    {
        get
        {
            if(hwnd==0)return false;
            var context=Native.ImmGetContext(hwnd);if(context==0)return false;
            Native.ImmReleaseContext(hwnd,context);return true;
        }
    }
    public OcctViewport? Viewport {get;private set;}
    public event EventHandler? Ready;
    public event EventHandler? Destroying;
    public event EventHandler<Exception>? Error;
    /// <summary>Esc, or a Ctrl key combination, pressed while the native viewport has focus. Modifiers: 1 Shift, 2 Ctrl, 4 Alt.</summary>
    public event EventHandler<ViewportShortcut>? ShortcutPressed;
    /// <summary>The 3D view lost the keyboard (2026-12-05: a walk through the model ends then).</summary>
    public event EventHandler? FocusLost;
    // While walking the mouse turns the view without end: outside the middle half of the view it is put back in the middle,
    // and the walk counts its next movement from there. Where the mouse cannot be put (no input desktop) nothing changes.
    private void KeepWalkCursorInside(OcctViewport viewport,int x,int y)
    {
        if(!Native.GetClientRect(hwnd,out var bounds)||bounds.Right<=40||bounds.Bottom<=40)return;
        int width=bounds.Right,height=bounds.Bottom;
        if(x>=width/4&&x<=width*3/4&&y>=height/4&&y<=height*3/4)return;
        var screen=new Point{x=width/2,y=height/2};Native.ClientToScreen(hwnd,ref screen);
        if(!Native.SetCursorPos(screen.x,screen.y)||!Native.GetCursorPos(out var actual)||actual.x!=screen.x||actual.y!=screen.y)return;
        viewport.RebaseWalk(width/2,height/2);
    }
    public event EventHandler<Avalonia.Point>? ContextMenuRequested;
    /// <summary>
    /// Whether a menu of this view is open; the pane that owns the view says so. In the WPF interface the view's menu holds the mouse while
    /// it is open, so a click in the 3D view only closes the menu. Here the view is a window of its own and the press reached the viewer as
    /// well: it selected what was under it, or started a drag, while the menu went away (2026-12-08). Now a button pressed in any 3D view
    /// while a menu of a view is open only closes that menu (<see cref="MenuDismissRequested"/>): neither the press, nor the moves while
    /// the button is held, nor its release reach the viewer.
    /// </summary>
    public Func<bool>? IsMenuOpen {get;set;}
    /// <summary>A button was pressed in a 3D view while this view's menu was open: the owner closes the menu, and that is all the press does.</summary>
    public event EventHandler? MenuDismissRequested;
    // The buttons (1 left, 2 middle, 4 right, as WM_MOUSEMOVE's buttons below) whose press only closed a menu, until they are released.
    private int swallowedButtons;
    /// <summary>
    /// Closes the open menus of the views for a button pressed in one of them; true when there was one, and the press is then taken.
    /// </summary>
    private static bool DismissMenus()
    {
        var open=Hosts.Values.Where(h=>h.IsMenuOpen?.Invoke()==true).ToArray();
        foreach(var owner in open)owner.MenuDismissRequested?.Invoke(owner,EventArgs.Empty);
        return open.Length>0;
    }
    /// <summary>A left double-click without dragging, at client coordinates; the clicks have already selected as usual.</summary>
    public event EventHandler<Avalonia.Point>? DoubleClicked;
    /// <summary>A double click with the middle button without dragging: fit all, as other CAD programs do.</summary>
    public event EventHandler? MiddleDoubleClicked;
    /// <summary>The system's drag distance in this window's pixels (WPF's MinimumHorizontal/VerticalDragDistance times its scale).</summary>
    private bool WithinContextSlop(int x,int y)
    {
        uint dpi=hwnd!=0?Native.GetDpiForWindow(hwnd):96;if(dpi==0)dpi=96;
        return Math.Abs(x-contextX)<=Native.GetSystemMetricsForDpi(68,dpi)&&Math.Abs(y-contextY)<=Native.GetSystemMetricsForDpi(69,dpi);
    }
    /// <summary>The scale of the window the view is in (1 at 96 dpi).</summary>
    private double Scale=>TopLevel.GetTopLevel(this)?.RenderScaling??(hwnd!=0&&Native.GetDpiForWindow(hwnd) is >0 and var dpi?dpi/96.0:1);
    /// <summary>The native window of the view, 0 before it is made and after it is destroyed.</summary>
    internal nint WindowHandle=>hwnd;
    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _=Atom;
        hwnd=Native.CreateWindowEx(0,ClassName,"",0x40000000|0x10000000|0x04000000|0x02000000,0,0,1,1,parent.Handle,0,Native.GetModuleHandle(null),0);
        if(hwnd==0)throw new Win32Exception(Marshal.GetLastPInvokeError());
        Hosts.Add(hwnd,this);
        // The view takes no text. With an input method attached, letter and digit keys (F, H, 1 to 4) went to its composition
        // instead of the view while Chinese or Japanese input was on (2026-12-04); without one they arrive as plain key messages.
        Native.ImmAssociateContext(hwnd,0);
        try{Viewport=new(hwnd,assets);Viewport.HandleScale=Scale;Viewport.Resize();}
        catch{Hosts.Remove(hwnd);Native.DestroyWindow(hwnd);hwnd=0;throw;}
        if(suspended)Native.ShowWindow(hwnd,0);
        Dispatcher.UIThread.Post(()=>{if(Viewport is not null)Ready?.Invoke(this,EventArgs.Empty);});
        return new PlatformHandle(hwnd,"HWND");
    }
    /// <summary>Moving to a monitor with another scale redraws the gizmo and size handles at that scale.</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if(TopLevel.GetTopLevel(this) is {} top)top.ScalingChanged+=OnScalingChanged;
    }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if(TopLevel.GetTopLevel(this) is {} top)top.ScalingChanged-=OnScalingChanged;
        base.OnDetachedFromVisualTree(e);
    }
    private void OnScalingChanged(object? sender,EventArgs e)
    {
        try{if(Viewport is {} viewport)viewport.HandleScale=Scale;}
        catch(Exception error){Error?.Invoke(this,error);}
    }
    /// <summary>
    /// Destroys the native view now, as WPF's HwndHost.Dispose did: the 3D view's teardown and its graphics recovery need the old view gone
    /// (and its failures) before they go on. Avalonia destroys a removed host's window only later; that later call then finds it gone.
    /// </summary>
    public void Dispose(){if(hwnd!=0)DestroyNativeControlCore(new PlatformHandle(hwnd,"HWND"));}
    protected override void DestroyNativeControlCore(IPlatformHandle handle)
    {
        // Destroyed already by Dispose.
        if(handle.Handle!=hwnd&&!Hosts.ContainsKey(handle.Handle))return;
        Exception? failure=null;
        void Cleanup(Action action)
        {
            try{action();}
            catch(Exception error)
            {
                if(failure is null)failure=error;
                else if(!ReferenceEquals(failure,error))
                {
                    const string key="Cadoryx.ViewportHost.CleanupFailures";
                    if(failure.Data[key] is not List<Exception> additional)
                    {additional=[];failure.Data[key]=additional;}
                    additional.Add(error);
                }
            }
        }
        Cleanup(()=>Destroying?.Invoke(this,EventArgs.Empty));
        contextClick=false;inputSequence++;
        Cleanup(CancelRadial);radialKeyHeld=false;
        var closing=Viewport;Viewport=null;
        // Disposing the renderer cancels its transient handles. Sending another
        // native pointer release while tearing down a lost viewer is unnecessary.
        Cleanup(()=>{if(Native.GetCapture()==handle.Handle)Native.ReleaseCapture();});
        Cleanup(()=>closing?.Dispose());
        if(handle.Handle!=0)
        {Hosts.Remove(handle.Handle);Cleanup(()=>{Native.DestroyWindow(handle.Handle);});}
        hwnd=0;
        if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    [UnmanagedCallersOnly]
    private static nint Process(nint hwnd,uint message,nuint w,nint l)
    {
        if(!Hosts.TryGetValue(hwnd,out var host)||host.Viewport is not {} viewer)return Native.DefWindowProc(hwnd,message,w,l);
        try
        {
            int x=unchecked((short)((long)l&65535)),y=unchecked((short)(((long)l>>16)&65535));
            int modifiers=(Native.GetKeyState(0x10)<0?1:0)|(Native.GetKeyState(0x11)<0?2:0)|(Native.GetKeyState(0x12)<0?4:0);
            switch(message)
            {
                case 0x100:
                case 0x101:
                case 0x104: // WM_SYSKEYDOWN: Alt is delivered as a system key.
                case 0x105: // WM_SYSKEYUP
                case 0x290: // WM_IME_KEYDOWN can carry the same physical key.
                case 0x291: // WM_IME_KEYUP
                    if(host.HandleRadialKey(message,(int)w,l))return 0;
                    if(host.radialActive)
                    {
                        if((message is 0x100 or 0x104)&&(int)w==27){host.CancelCapture();return 0;}
                        host.NotifyRadialKey(message,(int)w);
                        return 0;
                    }
                    // Alt arrives as a system key: only Alt+H (show all) is the view's; every other one stays the system's (Alt+F4, the window menu).
                    // Alt+Left and Alt+Right (the selection before and after) are the view's too.
                    if(message==0x104&&(IsVisibilityKey((int)w,modifiers)||IsSelectionHistoryKey((int)w,modifiers)||IsPassedToWindow((int)w,modifiers)))
                    {
                        if(((long)l&0x40000000)==0){var shown=new ViewportShortcut((int)w,modifiers);Dispatcher.UIThread.Post(()=>host.ShortcutPressed?.Invoke(host,shown));}
                        return 0;
                    }
                    if(message is 0x101 or 0x104 or 0x105 or 0x290 or 0x291)break;
                    int key=(int)w;
                    // The native viewer reads no keys, so Esc, Delete, F (fit all), Space/Enter (repeat) and Ctrl combinations go to the window's shortcuts
                    // (the radial menu key without Ctrl was handled above).
                    // Bit 30 of lParam marks auto-repeat: holding Delete, Space or Enter acts once, not once per repeat.
                    if(((long)l&0x40000000)!=0&&key is 0x2E or 0x20 or 0x0D)return 0;
                    // A held view key acts once too, except the keys that turn and zoom by steps.
                    if(((long)l&0x40000000)!=0&&IsViewKey(key,modifiers)&&!RepeatsWhileHeld(key))return 0;
                    // A held F3 or F11 acts once: the search opens once, the view is not maximized and restored in turns.
                    if(((long)l&0x40000000)!=0&&ActsOnceWhileHeld(key,modifiers))return 0;
                    if(key==27||(key is 0x2E or 0x46 or 0x20 or 0x0D)&&modifiers==0||((modifiers&2)!=0&&!IsModifierKey(key))||IsViewKey(key,modifiers)||IsPassedToWindow(key,modifiers))
                    {
                        // Esc during a keyed move or turn only ends that, through the pane that owns it.
                        if(key==27&&!viewer.IsKeyedTransform)host.CancelCapture();
                        var shortcut=new ViewportShortcut(key,modifiers);
                        Dispatcher.UIThread.Post(()=>host.ShortcutPressed?.Invoke(host,shortcut));return 0;
                    }
                    break;
                case 0x215:
                    if(l!=hwnd)
                    {
                        if(host.KeepRadialDuringAltTransition())return 0;
                        // The capture ends with every release of a button; a keyed move or turn holds none and goes on.
                        host.contextClick=false;host.inputSequence++;host.CancelRadial();viewer.CancelInput(keepKeyedTransform:true);
                    }
                    return 0;
                case 0x7B:return 0; // Native WM_CONTEXTMENU must not duplicate the explicit mouse-up menu.
                case 8:
                    // The keys of a walk are read while it lasts: it ends when the view no longer has the keyboard.
                    host.FocusLost?.Invoke(host,EventArgs.Empty);
                    // Keyboard focus taken while a button is down (a text box of this window, or another of its windows) does not end the
                    // press: the mouse is still captured here and its release still comes here. Losing the capture ends it (WM_CAPTURECHANGED).
                    // A first click in the view after typing in the command box was once lost this way (2026-11-30).
                    if(Native.GetCapture()==hwnd)break;
                    if(host.KeepRadialDuringAltTransition())return 0;
                    host.CancelCapture();break; // WM_KILLFOCUS
                case 0x1F:
                    if(host.KeepRadialDuringAltTransition())return 0;
                    host.CancelCapture();break; // WM_CANCELMODE
                case 5:viewer.Resize();return 0;
                case 15:viewer.Redraw();break;
                case 20:return 1;
                case 0x200:
                    if(!host.mouseTracking)
                    {
                        var tracking=new TrackMouseEventInfo{Size=(uint)Marshal.SizeOf<TrackMouseEventInfo>(),Flags=2,Window=hwnd};
                        host.mouseTracking=Native.TrackMouseEvent(ref tracking);
                    }
                    int buttons=((w&1)!=0?1:0)|((w&0x10)!=0?2:0)|((w&2)!=0?4:0);
                    // A button whose press closed a menu stays the menu's until it comes up (its release may have gone elsewhere).
                    host.swallowedButtons&=buttons;buttons&=~host.swallowedButtons;
                    if(host.radialActive)
                    {host.contextX=x;host.contextY=y;host.RadialMoved?.Invoke(host,host.RadialPoint(x,y,host.radialModifiers));return 0;}
                    if(host.contextClick)
                    {
                        if(buttons==4&&modifiers==0&&host.WithinContextSlop(x,y))return 0;
                        host.contextClick=false; // Moving back to the origin is still a drag.
                    }
                    viewer.PointerMoved(x,y,buttons,modifiers);
                    if(viewer.IsWalking)host.KeepWalkCursorInside(viewer,x,y);
                    return 0;
                case 0x2A3:host.mouseTracking=false;viewer.PointerExited();return 0;
                // The second press of a quick double press arrives as a double-click message (the window class has CS_DBLCLKS). For the
                // middle and right buttons it was not handled (before 2026-12-04), so a drag begun with it did not navigate; the middle
                // one, released where it was pressed, also fits the view, as in SolidWorks and FreeCAD.
                case 0x201:case 0x203:case 0x207:case 0x209:case 0x204:case 0x206:
                {
                    int pressed=message is 0x201 or 0x203?1:message is 0x207 or 0x209?2:4;
                    host.swallowedButtons&=~pressed;
                    // With a menu of a view open the press only closes it, as WPF's menu, which holds the mouse, does.
                    if(DismissMenus())
                    {
                        host.swallowedButtons|=pressed;
                        host.contextClick=false;host.doubleClick=false;host.middleDouble=false;host.inputSequence++;
                        return 0;
                    }
                }
                    host.CancelRadial();
                    host.inputSequence++;
                    host.doubleClick=message==0x203;
                    if(message is 0x201 or 0x203){host.doubleClickX=x;host.doubleClickY=y;}
                    host.middleDouble=message==0x209;
                    if(message==0x209){host.middleDoubleX=x;host.middleDoubleY=y;}
                    // The right button that gives up a walk through the model does not also open the menu when it comes up.
                    host.contextClick=message==0x204&&!viewer.HasPointerCapture&&modifiers==0&&!viewer.IsWalking;
                    host.contextX=x;host.contextY=y;
                    if(Native.GetFocus()!=hwnd)Native.SetFocus(hwnd);
                    if(Native.GetCapture()!=hwnd)Native.SetCapture(hwnd);
                    viewer.PointerPressed(message is 0x201 or 0x203?0:message is 0x207 or 0x209?1:2,x,y,modifiers);return 0;
                case 0x202:case 0x208:case 0x205:
                {
                    int released=message==0x202?1:message==0x208?2:4;
                    if((host.swallowedButtons&released)!=0){host.swallowedButtons&=~released;return 0;}
                }
                    bool showMenu=message==0x205&&host.contextClick&&host.WithinContextSlop(x,y)&&modifiers==0;
                    bool doubleClicked=message==0x202&&host.doubleClick&&Math.Abs(x-host.doubleClickX)<=4&&Math.Abs(y-host.doubleClickY)<=4;
                    bool middleDoubleClicked=message==0x208&&host.middleDouble&&Math.Abs(x-host.middleDoubleX)<=4&&Math.Abs(y-host.middleDoubleY)<=4;
                    host.doubleClick=false;host.middleDouble=false;
                    host.contextClick=false;
                    try{viewer.PointerReleased(message==0x202?0:message==0x208?1:2,x,y,modifiers);}
                    finally{if(!viewer.HasPointerCapture&&Native.GetCapture()==hwnd)Native.ReleaseCapture();}
                    if(middleDoubleClicked)
                    {
                        long sequence=host.inputSequence;
                        Dispatcher.UIThread.Post(()=>
                        {
                            if(host.hwnd==hwnd&&host.Viewport is not null&&!suspended&&sequence==host.inputSequence)
                                host.MiddleDoubleClicked?.Invoke(host,EventArgs.Empty);
                        });
                    }
                    if(doubleClicked)
                    {
                        long sequence=host.inputSequence;
                        // After the click's own selection has reached the document.
                        Dispatcher.UIThread.Post(()=>
                        {
                            if(host.hwnd==hwnd&&host.Viewport is not null&&!suspended&&sequence==host.inputSequence)
                                host.DoubleClicked?.Invoke(host,new(x,y));
                        },DispatcherPriority.Background);
                    }
                    if(showMenu)
                    {
                        var screen=new Point{x=x,y=y};Native.ClientToScreen(hwnd,ref screen);
                        long sequence=host.inputSequence;
                        Dispatcher.UIThread.Post(()=>
                        {
                            if(host.hwnd==hwnd&&host.Viewport is not null&&!suspended&&host.IsVisible&&sequence==host.inputSequence)
                                host.ContextMenuRequested?.Invoke(host,new(screen.x,screen.y));
                        });
                    }
                    return 0;
                case 0x20A:
                    if(host.radialActive)
                    {host.RadialWheel?.Invoke(host,unchecked((short)((w>>16)&65535)));return 0;}
                    host.CancelRadial();
                    host.contextClick=false;host.inputSequence++;
                    var point=new Point{x=x,y=y};Native.ScreenToClient(hwnd,ref point);
                    viewer.MouseWheel(unchecked((short)((w>>16)&65535)),point.x,point.y,modifiers);return 0;
            }
        }
        catch(Exception ex){Dispatcher.UIThread.Post(()=>host.Error?.Invoke(host,ex));}
        return Native.DefWindowProc(hwnd,message,w,l);
    }
    private static ushort Register()
    {
        var info=new WindowClass{Size=(uint)Marshal.SizeOf<WindowClass>(),Style=0x28,Procedure=ProcedurePointer(),Instance=Native.GetModuleHandle(null),Cursor=Native.LoadCursor(0,32512),Name=ClassName};
        var result=Native.RegisterClassEx(in info);return result!=0?result:throw new Win32Exception(Marshal.GetLastPInvokeError());
    }
    private static unsafe nint ProcedurePointer()=>(nint)(delegate* unmanaged<nint,uint,nuint,nint,nint>)&Process;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Size,Style;public nint Procedure;public int ClassExtra,WindowExtra;public nint Instance,Icon,Cursor,Background;public string? Menu;public string Name;public nint SmallIcon;
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point {public int x,y;}
    [StructLayout(LayoutKind.Sequential)] private struct Rect {public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)] private struct TrackMouseEventInfo
    {public uint Size,Flags;public nint Window;public uint HoverTime;}
    private static class Native
    {
        [DllImport("kernel32.dll",EntryPoint="GetModuleHandleW",CharSet=CharSet.Unicode)]internal static extern nint GetModuleHandle(string? name);
        [DllImport("user32.dll",EntryPoint="RegisterClassExW",SetLastError=true)]internal static extern ushort RegisterClassEx(in WindowClass info);
        [DllImport("user32.dll",EntryPoint="CreateWindowExW",CharSet=CharSet.Unicode,SetLastError=true)]internal static extern nint CreateWindowEx(uint ex,string cls,string title,uint style,int x,int y,int width,int height,nint parent,nint menu,nint instance,nint param);
        [DllImport("user32.dll",EntryPoint="DefWindowProcW")]internal static extern nint DefWindowProc(nint hwnd,uint message,nuint w,nint l);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool DestroyWindow(nint hwnd);
        [DllImport("user32.dll",EntryPoint="LoadCursorW")]internal static extern nint LoadCursor(nint instance,int name);
        [DllImport("user32.dll")]internal static extern nint SetFocus(nint hwnd);
        [DllImport("user32.dll")]internal static extern nint GetFocus();
        [DllImport("user32.dll")]internal static extern nint GetForegroundWindow();
        [DllImport("user32.dll")]internal static extern uint GetWindowThreadProcessId(nint window,out int processId);
        [DllImport("user32.dll")]internal static extern nint SetCapture(nint hwnd);
        [DllImport("user32.dll")]internal static extern nint GetCapture();
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ReleaseCapture();
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ScreenToClient(nint hwnd,ref Point point);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ClientToScreen(nint hwnd,ref Point point);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool GetClientRect(nint hwnd,out Rect rect);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll")]internal static extern short GetKeyState(int key);
        [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool TrackMouseEvent(ref TrackMouseEventInfo info);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool GetClipCursor(out Rect rect);
        [DllImport("user32.dll")]internal static extern uint GetDpiForWindow(nint hwnd);
        [DllImport("user32.dll")]internal static extern int GetSystemMetricsForDpi(int index,uint dpi);
        [DllImport("imm32.dll")]internal static extern nint ImmAssociateContext(nint hwnd,nint context);
        [DllImport("imm32.dll")]internal static extern nint ImmGetContext(nint hwnd);
        [DllImport("imm32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ImmReleaseContext(nint hwnd,nint context);
        [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]internal static extern bool ShowWindow(nint hwnd,int command);
    }
}
