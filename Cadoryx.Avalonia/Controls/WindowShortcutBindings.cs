using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// The main window's key bindings made from the table of its shortcuts and the keys the user gave them (Cadoryx.wpf/Controls/
/// WindowShortcutBindings.cs, 2026-12-05). The commands are taken from the main view model by name through an explicit table, not by a
/// reflection binding (NativeAOT); a test checks that every command of <see cref="WindowShortcuts.All"/> is in it.
/// </summary>
public static class WindowShortcutBindings
{
    /// <summary>The main view model's commands by the names the shortcut table uses.</summary>
    public static readonly IReadOnlyDictionary<string,Func<MainWindowViewModel,ICommand>> Commands=new Dictionary<string,Func<MainWindowViewModel,ICommand>>
    {
        ["NewCommand"]=m=>m.NewCommand,["OpenFileCommand"]=m=>m.OpenFileCommand,["SaveCommand"]=m=>m.SaveCommand,["SaveAsCommand"]=m=>m.SaveAsCommand,
        ["UndoCommand"]=m=>m.UndoCommand,["RedoCommand"]=m=>m.RedoCommand,["ShowCommandLineCommand"]=m=>m.ShowCommandLineCommand,
        ["ShowAiAssistantCommand"]=m=>m.ShowAiAssistantCommand,["SelectAllCommand"]=m=>m.SelectAllCommand,["InvertSelectionCommand"]=m=>m.InvertSelectionCommand,
        ["SelectionBackCommand"]=m=>m.SelectionBackCommand,["SelectionForwardCommand"]=m=>m.SelectionForwardCommand,
        ["CopyBodiesCommand"]=m=>m.CopyBodiesCommand,["PasteBodiesCommand"]=m=>m.PasteBodiesCommand,["SetViewCommand"]=m=>m.SetViewCommand,
        ["ZoomWindowCommand"]=m=>m.ZoomWindowCommand,["ToggleViewMaximizedCommand"]=m=>m.ToggleViewMaximizedCommand,
        ["ToggleFullScreenCommand"]=m=>m.ToggleFullScreenCommand,["PrintViewCommand"]=m=>m.PrintViewCommand,
    };
    private static readonly HashSet<KeyBinding> FromTable=[];
    /// <summary>The Avalonia key of a key name of <see cref="ShortcutText.KeyNames"/>.</summary>
    public static bool TryKey(string name,out Key key)
    {
        key=Key.None;
        if(name.Length==1&&char.IsAsciiDigit(name[0])){key=Key.D0+(name[0]-'0');return true;}
        if(name=="`"){key=Key.OemTilde;return true;}
        if(name=="Enter"){key=Key.Enter;return true;}
        return ShortcutText.KeyNames.Contains(name)&&Enum.TryParse(name,out key)&&key!=Key.None;
    }
    /// <summary>The name of a key in the shortcuts' texts; null for a key that has none (a modifier key, a keypad key).</summary>
    public static string? NameOf(Key key)=>key switch
    {
        >=Key.D0 and <=Key.D9=>((char)('0'+(key-Key.D0))).ToString(),
        Key.OemTilde=>"`",Key.Enter=>"Enter",Key.PageUp=>"PageUp",Key.PageDown=>"PageDown",
        _=>ShortcutText.KeyNames.FirstOrDefault(name=>name==key.ToString())
    };
    public static KeyModifiers Modifiers(ShortcutKeys keys)=>(keys.Shift?KeyModifiers.Shift:0)|(keys.Control?KeyModifiers.Control:0)|(keys.Alt?KeyModifiers.Alt:0);
    /// <summary>The keys of a key press as a shortcut's text would have them; null for a press of a key without a name.</summary>
    public static ShortcutKeys? KeysOf(Key key,KeyModifiers modifiers)=>NameOf(key) is {} name
        ?new(((modifiers&KeyModifiers.Shift)!=0?1:0)|((modifiers&KeyModifiers.Control)!=0?2:0)|((modifiers&KeyModifiers.Alt)!=0?4:0),name):null;
    /// <summary>
    /// Replaces the key bindings of <paramref name="window"/> by those of the table with the user's choices, and returns the keys each
    /// shortcut got. A shortcut whose keys were taken away gets none; of two with the same keys the first has them.
    /// </summary>
    public static IReadOnlyList<(WindowShortcut Shortcut,ShortcutKeys Keys)> Apply(Window window,MainWindowViewModel viewModel,IReadOnlyDictionary<string,string>? chosen,ICommand search)
    {
        foreach(var old in window.KeyBindings.Where(FromTable.Contains).ToArray()){window.KeyBindings.Remove(old);FromTable.Remove(old);}
        var bound=new List<(WindowShortcut,ShortcutKeys)>();var used=new HashSet<ShortcutKeys>();
        foreach(var (shortcut,resolved) in WindowShortcuts.Resolve(chosen))
        {
            if(resolved is not {} keys||!TryKey(keys.Key,out var key)||!used.Add(keys))continue;
            ICommand? command=shortcut.Command=="SearchCommands"?search:Commands.TryGetValue(shortcut.Command,out var get)?get(viewModel):null;
            if(command is null)continue;
            var modifiers=Modifiers(keys);
            if(IsTextGesture(key,modifiers))command=new TextSafeCommand(window,command);
            var binding=new KeyBinding{Gesture=new KeyGesture(key,modifiers),Command=command};
            if(shortcut.Parameter is {} parameter)binding.CommandParameter=parameter;
            window.KeyBindings.Add(binding);FromTable.Add(binding);bound.Add((shortcut,keys));
        }
        return bound;
    }
    private static bool IsTextGesture(Key key,KeyModifiers modifiers)=>
        (modifiers&KeyModifiers.Control)!=0&&(modifiers&KeyModifiers.Alt)==0&&
        key is Key.A or Key.C or Key.V or Key.X or Key.Z or Key.Y;
    /// <summary>
    /// True while focus sits inside a text box, selectable text block or numeric box (matching WPF's TextSafeKeyGesture),
    /// so Ctrl+A/C/V/X/Z/Y never leak out of read-only or empty text fields onto the 3D model.
    /// </summary>
    public static bool IsTextInput(object? element)
    {
        if(element is TextBox or SelectableTextBlock or NumericUpDown)return true;
        if(element is Visual visual)
        {
            for(var current=visual;current is not null;current=current.GetVisualParent())
                if(current is TextBox or SelectableTextBlock or NumericUpDown)return true;
        }
        if(element is ILogical logical)
        {
            for(var current=logical;current is not null;current=current.GetLogicalParent())
                if(current is TextBox or SelectableTextBlock or NumericUpDown)return true;
        }
        return false;
    }
    private sealed class TextSafeCommand(Window window,ICommand inner):ICommand
    {
        public event EventHandler? CanExecuteChanged {add=>inner.CanExecuteChanged+=value;remove=>inner.CanExecuteChanged-=value;}
        public bool CanExecute(object? parameter)=>!IsTextInput(window.FocusManager?.GetFocusedElement())&&inner.CanExecute(parameter);
        public void Execute(object? parameter){if(!IsTextInput(window.FocusManager?.GetFocusedElement()))inner.Execute(parameter);}
    }
    /// <summary>The 3D view's virtual key and modifier bits (1 Shift, 2 Ctrl, 4 Alt) of the bound shortcuts: keys it passes on to the window.</summary>
    public static HashSet<(int Key,int Modifiers)> VirtualKeys(IEnumerable<(WindowShortcut Shortcut,ShortcutKeys Keys)> bound)=>
        [..bound.Select(b=>(VirtualKey(b.Keys.Key),b.Keys.Modifiers)).Where(k=>k.Item1!=0)];
    /// <summary>The Windows virtual key of a key name.</summary>
    public static int VirtualKey(string name)=>name switch
    {
        {Length:1} when char.IsAsciiLetterUpper(name[0])||char.IsAsciiDigit(name[0])=>name[0],
        "`"=>0xC0,"Space"=>0x20,"Enter"=>0x0D,"Tab"=>0x09,"Home"=>0x24,"End"=>0x23,"Insert"=>0x2D,"Delete"=>0x2E,"PageUp"=>0x21,"PageDown"=>0x22,
        "Left"=>0x25,"Up"=>0x26,"Right"=>0x27,"Down"=>0x28,
        {Length:2 or 3} when name[0]=='F'&&int.TryParse(name[1..],out int f)&&f is >=1 and <=12=>0x70+f-1,
        _=>0
    };
}
