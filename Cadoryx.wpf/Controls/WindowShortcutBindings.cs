using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// The main window's key bindings made from the table of its shortcuts and the keys the user gave them (2026-12-05).
/// </summary>
public static class WindowShortcutBindings
{
    // Marks the key bindings made from the table, and the window whose XAML bindings have been replaced by them.
    private static readonly DependencyProperty FromTableProperty=DependencyProperty.RegisterAttached("FromTable",typeof(bool),typeof(WindowShortcutBindings),new PropertyMetadata(false));
    private static readonly DependencyProperty BoundProperty=DependencyProperty.RegisterAttached("Bound",typeof(bool),typeof(WindowShortcutBindings),new PropertyMetadata(false));
    /// <summary>Whether a key binding was made from the table of the shortcuts (and not, say, by the dock for one of its panels).</summary>
    public static bool IsFromTable(InputBinding binding)=>(bool)binding.GetValue(FromTableProperty);

    /// <summary>The WPF key of a key name of <see cref="ShortcutText.KeyNames"/>.</summary>
    public static bool TryKey(string name,out Key key)
    {
        key=Key.None;
        if(name.Length==1&&char.IsAsciiDigit(name[0])){key=Key.D0+(name[0]-'0');return true;}
        if(name=="`"){key=Key.Oem3;return true;}
        return ShortcutText.KeyNames.Contains(name)&&Enum.TryParse(name,out key)&&key!=Key.None;
    }

    /// <summary>The name of a key in the shortcuts' texts; null for a key that has none (a modifier key, a keypad key).</summary>
    public static string? NameOf(Key key)=>key switch
    {
        >=Key.D0 and <=Key.D9=>((char)('0'+(key-Key.D0))).ToString(),
        Key.Oem3=>"`",
        // Two names of one key each: the enum gives the other one.
        Key.Return=>"Enter",Key.Prior=>"PageUp",Key.Next=>"PageDown",
        _=>ShortcutText.KeyNames.FirstOrDefault(name=>name==key.ToString())
    };

    public static ModifierKeys Modifiers(ShortcutKeys keys)=>
        (keys.Shift?ModifierKeys.Shift:0)|(keys.Control?ModifierKeys.Control:0)|(keys.Alt?ModifierKeys.Alt:0);

    /// <summary>The keys of a key press as a shortcut's text would have them; null for a press of a key without a name.</summary>
    public static ShortcutKeys? KeysOf(Key key,ModifierKeys modifiers)=>NameOf(key) is {} name
        ?new(((modifiers&ModifierKeys.Shift)!=0?1:0)|((modifiers&ModifierKeys.Control)!=0?2:0)|((modifiers&ModifierKeys.Alt)!=0?4:0),name):null;

    /// <summary>
    /// Replaces the key bindings of <paramref name="window"/> by those of the table with the user's choices, and returns the
    /// keys each shortcut got. A shortcut whose keys were taken away gets none; of two with the same keys the first has them.
    /// The commands are those of <paramref name="viewModel"/> by name; <paramref name="search"/> is the window's own.
    /// </summary>
    public static IReadOnlyList<(WindowShortcut Shortcut,ShortcutKeys Keys)> Apply(UIElement window,object viewModel,IReadOnlyDictionary<string,string>? chosen,ICommand search)
    {
        // Taken away: the bindings made here before, and the first time those the XAML declared (the defaults, which the table has).
        // Others stay: the dock adds the keys of its panels to the window when it loads.
        bool first=!(bool)window.GetValue(BoundProperty);window.SetValue(BoundProperty,true);
        foreach(var old in window.InputBindings.OfType<KeyBinding>().Where(binding=>first||IsFromTable(binding)).ToArray())window.InputBindings.Remove(old);
        var bound=new List<(WindowShortcut,ShortcutKeys)>();var used=new HashSet<ShortcutKeys>();
        foreach(var (shortcut,resolved) in WindowShortcuts.Resolve(chosen))
        {
            if(resolved is not {} keys||!TryKey(keys.Key,out var key)||!used.Add(keys))continue;
            var binding=new KeyBinding{Key=key,Modifiers=Modifiers(keys),CommandParameter=shortcut.Parameter};
            if(shortcut.Command=="SearchCommands")binding.Command=search;
            else BindingOperations.SetBinding(binding,InputBinding.CommandProperty,new Binding(shortcut.Command){Source=viewModel});
            binding.SetValue(FromTableProperty,true);
            window.InputBindings.Add(binding);bound.Add((shortcut,keys));
        }
        TextSafeKeyGesture.Apply(window);
        return bound;
    }

    /// <summary>
    /// Writes the keys into what shows them: the tooltip's hint of every button and the gesture text of every menu item under
    /// <paramref name="roots"/> whose command is one of the table's. A command without keys shows none. Controls of other
    /// commands (the 3D view's own keys) are left as they are.
    /// </summary>
    public static void ShowKeys(IEnumerable<DependencyObject> roots,IReadOnlyList<(WindowShortcut Shortcut,ShortcutKeys Keys)> bound)
    {
        // The first keys of a command with two shortcuts are the ones shown.
        string? Keys(string command,object? parameter)=>bound.Where(b=>b.Shortcut.Command==command&&Equals(b.Shortcut.Parameter,parameter as string)).Select(b=>b.Keys.ToString()).FirstOrDefault();
        bool Known(string command,object? parameter)=>WindowShortcuts.All.Any(s=>s.Command==command&&Equals(s.Parameter,parameter as string));
        void Walk(object node)
        {
            if(node is ButtonBase button)
            {
                if(BindingOperations.GetBinding(button,ButtonBase.CommandProperty)?.Path?.Path is {} path&&Known(path,button.CommandParameter))ShortcutHint.SetGesture(button,Keys(path,button.CommandParameter));
                else if(System.Windows.Automation.AutomationProperties.GetAutomationId(button)=="SearchCommandsButton")ShortcutHint.SetGesture(button,Keys("SearchCommands",null));
            }
            else if(node is MenuItem item&&BindingOperations.GetBinding(item,MenuItem.CommandProperty)?.Path?.Path is {} menuPath&&Known(menuPath,item.CommandParameter))
                item.InputGestureText=Keys(menuPath,item.CommandParameter)??"";
            if(node is FrameworkElement {ContextMenu:{} menu})Walk(menu);
            if(node is DependencyObject element)foreach(var child in LogicalTreeHelper.GetChildren(element))Walk(child);
        }
        foreach(var root in roots)Walk(root);
    }
}
