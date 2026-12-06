using Avalonia.Input;

namespace Cadoryx.Ava.Views.Viewport;

/// <summary>
/// The keys the native 3D view hands over (Windows virtual keys and the modifier bits 1 Shift, 2 Ctrl, 4 Alt) matched against the main
/// window's key bindings, as the WPF pane did with KeyInterop.KeyFromVirtualKey and the window's InputBindings.
/// </summary>
internal static class ViewportKeys
{
    /// <summary>The Avalonia key of a Windows virtual key (WPF's KeyInterop.KeyFromVirtualKey); <see cref="Key.None"/> for one without.</summary>
    public static Key KeyFromVirtualKey(int virtualKey)=>virtualKey switch
    {
        >=0x41 and <=0x5A=>Key.A+(virtualKey-0x41),
        >=0x30 and <=0x39=>Key.D0+(virtualKey-0x30),
        >=0x60 and <=0x69=>Key.NumPad0+(virtualKey-0x60),
        >=0x70 and <=0x87=>Key.F1+(virtualKey-0x70),
        0x08=>Key.Back,0x09=>Key.Tab,0x0C=>Key.Clear,0x0D=>Key.Enter,0x13=>Key.Pause,0x14=>Key.CapsLock,0x1B=>Key.Escape,0x20=>Key.Space,
        0x21=>Key.PageUp,0x22=>Key.PageDown,0x23=>Key.End,0x24=>Key.Home,0x25=>Key.Left,0x26=>Key.Up,0x27=>Key.Right,0x28=>Key.Down,
        0x2C=>Key.PrintScreen,0x2D=>Key.Insert,0x2E=>Key.Delete,0x2F=>Key.Help,0x5B=>Key.LWin,0x5C=>Key.RWin,0x5D=>Key.Apps,0x5F=>Key.Sleep,
        0x6A=>Key.Multiply,0x6B=>Key.Add,0x6C=>Key.Separator,0x6D=>Key.Subtract,0x6E=>Key.Decimal,0x6F=>Key.Divide,
        0x90=>Key.NumLock,0x91=>Key.Scroll,0xA0=>Key.LeftShift,0xA1=>Key.RightShift,0xA2=>Key.LeftCtrl,0xA3=>Key.RightCtrl,0xA4=>Key.LeftAlt,0xA5=>Key.RightAlt,
        0xBA=>Key.OemSemicolon,0xBB=>Key.OemPlus,0xBC=>Key.OemComma,0xBD=>Key.OemMinus,0xBE=>Key.OemPeriod,0xBF=>Key.OemQuestion,0xC0=>Key.OemTilde,
        0xDB=>Key.OemOpenBrackets,0xDC=>Key.OemPipe,0xDD=>Key.OemCloseBrackets,0xDE=>Key.OemQuotes,0xDF=>Key.Oem8,0xE2=>Key.OemBackslash,
        _=>Key.None
    };
    /// <summary>The modifier keys of the view's modifier bits (1 Shift, 2 Ctrl, 4 Alt).</summary>
    public static KeyModifiers ToKeyModifiers(int modifiers)=>
        ((modifiers&1)!=0?KeyModifiers.Shift:0)|((modifiers&2)!=0?KeyModifiers.Control:0)|((modifiers&4)!=0?KeyModifiers.Alt:0);
    /// <summary>The first key binding with a command for exactly this key and these modifiers.</summary>
    public static KeyBinding? MatchingBinding(IEnumerable<KeyBinding> bindings,Key key,KeyModifiers modifiers)=>
        key==Key.None?null:bindings.FirstOrDefault(b=>b.Command is not null&&b.Gesture is {} gesture&&gesture.Key==key&&gesture.KeyModifiers==modifiers);
}
