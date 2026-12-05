namespace Cadoryx.ViewModels.Services.Platform.Settings;

/// <summary>
/// A key combination of the main window: the modifier keys (1 Shift, 2 Ctrl, 4 Alt, as the 3D view reports them) and the
/// key by its name ("K", "5", "F11", "Space", "Left", "`").
/// </summary>
public readonly record struct ShortcutKeys(int Modifiers, string Key)
{
    public bool Shift => (Modifiers & 1) != 0;
    public bool Control => (Modifiers & 2) != 0;
    public bool Alt => (Modifiers & 4) != 0;
    /// <summary>As it is shown and saved: "Ctrl+Alt+Shift+K".</summary>
    public override string ToString() => (Control ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + Key;
}

/// <summary>Reads and checks key combinations written as text (2026-12-05, for the shortcuts the user sets).</summary>
public static class ShortcutText
{
    private static readonly string[] Named =
        ["Space", "Enter", "Tab", "Home", "End", "Insert", "Delete", "PageUp", "PageDown", "Left", "Right", "Up", "Down", "`"];

    /// <summary>The key names a combination may end with: A to Z, 0 to 9, F1 to F12 and the named keys.</summary>
    public static IReadOnlyList<string> KeyNames { get; } =
    [
        .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), .. Enumerable.Range(0, 10).Select(d => d.ToString()),
        .. Enumerable.Range(1, 12).Select(f => "F" + f), .. Named
    ];

    /// <summary>
    /// Reads "Ctrl+Shift+K" (in any order and case; "Control" is Ctrl). False for text that is no combination: an unknown
    /// key, no key or two keys, a modifier twice.
    /// </summary>
    public static bool TryParse(string? text, out ShortcutKeys keys)
    {
        keys = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        int modifiers = 0; string? key = null;
        // "Ctrl++" is not written: the plus key has no name here.
        foreach (var part in text.Split('+'))
        {
            var token = part.Trim();
            int bit = token.ToUpperInvariant() switch { "SHIFT" => 1, "CTRL" or "CONTROL" => 2, "ALT" => 4, _ => 0 };
            if (bit != 0) { if ((modifiers & bit) != 0) return false; modifiers |= bit; continue; }
            var name = KeyNames.FirstOrDefault(known => string.Equals(known, token, StringComparison.OrdinalIgnoreCase));
            if (name is null || key is not null) return false;
            key = name;
        }
        if (key is null) return false;
        keys = new(modifiers, key);
        return true;
    }

    /// <summary>
    /// Whether the window may use a combination. It must hold Ctrl or Alt, or be a function key: a letter or a digit alone, or
    /// with Shift, is typing and the 3D view's own keys. F1 and F10 alone and Alt+F4 are the system's; Alt with a letter or a
    /// digit alone opens menus; Ctrl+Alt is how some keyboards type characters.
    /// </summary>
    public static bool IsAllowed(ShortcutKeys keys)
    {
        bool function = keys.Key.Length is 2 or 3 && keys.Key[0] == 'F' && char.IsDigit(keys.Key[1]);
        if (function)
        {
            if (keys.Modifiers == 0 && keys.Key is "F1" or "F10") return false;
            if (keys is { Alt: true, Control: false, Key: "F4" }) return false;
            return true;
        }
        if (!keys.Control && !keys.Alt) return false;
        if (keys.Control && keys.Alt) return false;
        bool typed = keys.Key.Length == 1 && char.IsLetterOrDigit(keys.Key[0]);
        return !(keys.Alt && typed);
    }
}

/// <summary>
/// One shortcut of the main window: the command it runs (the view model's command and its parameter), the name of the
/// command in the texts of the interface, and the keys it has unless the user gives it others.
/// </summary>
public sealed record WindowShortcut(string Id, string Command, string? Parameter, string NameKey, string DefaultKeys);

/// <summary>
/// The main window's shortcuts and the keys the user gave them (2026-12-05, FreeCAD's Customize, Keyboard). The table has the
/// defaults, which are also what the window's XAML binds; a test keeps the two alike. The keys of the 3D view itself (the
/// numeric keypad, G, R, H and the like) are not in it: they are the view's and cannot be changed.
/// </summary>
public static class WindowShortcuts
{
    public static IReadOnlyList<WindowShortcut> All { get; } =
    [
        new("New", "NewCommand", null, "New", "Ctrl+N"),
        new("OpenFile", "OpenFileCommand", null, "OpenFile", "Ctrl+O"),
        new("Save", "SaveCommand", null, "Save", "Ctrl+S"),
        new("SaveAs", "SaveAsCommand", null, "SaveAs", "Ctrl+Shift+S"),
        new("Undo", "UndoCommand", null, "Undo", "Ctrl+Z"),
        new("Redo", "RedoCommand", null, "Redo", "Ctrl+Y"),
        new("Redo2", "RedoCommand", null, "Redo", "Ctrl+Shift+Z"),
        new("ShowCommandLine", "ShowCommandLineCommand", null, "CommandTerminal", "Ctrl+`"),
        new("ShowAiAssistant", "ShowAiAssistantCommand", null, "AiAssistant", "Ctrl+Shift+A"),
        new("SelectAll", "SelectAllCommand", null, "RibbonSelectAll", "Ctrl+A"),
        new("InvertSelection", "InvertSelectionCommand", null, "InvertSelection", "Ctrl+I"),
        new("SelectionBack", "SelectionBackCommand", null, "SelectionBack", "Alt+Left"),
        new("SelectionForward", "SelectionForwardCommand", null, "SelectionForward", "Alt+Right"),
        new("CopyBodies", "CopyBodiesCommand", null, "RibbonCopyBodies", "Ctrl+C"),
        new("PasteBodies", "PasteBodiesCommand", null, "RibbonPasteBodies", "Ctrl+V"),
        new("ViewFront", "SetViewCommand", "Front", "Front", "Ctrl+1"),
        new("ViewBack", "SetViewCommand", "Back", "ViewBack", "Ctrl+2"),
        new("ViewLeft", "SetViewCommand", "Left", "ViewLeft", "Ctrl+3"),
        new("ViewRight", "SetViewCommand", "Right", "Right", "Ctrl+4"),
        new("ViewTop", "SetViewCommand", "Top", "Top", "Ctrl+5"),
        new("ViewBottom", "SetViewCommand", "Bottom", "ViewBottom", "Ctrl+6"),
        new("ViewAxonometric", "SetViewCommand", "Axonometric", "Axonometric", "Ctrl+7"),
        new("ZoomWindow", "ZoomWindowCommand", null, "ZoomWindow", "Ctrl+B"),
        new("MaximizeView", "ToggleViewMaximizedCommand", null, "MaximizeView", "F11"),
        new("MaximizeView2", "ToggleViewMaximizedCommand", null, "MaximizeView", "Ctrl+Space"),
        new("FullScreen", "ToggleFullScreenCommand", null, "FullScreen", "Alt+F11"),
        new("PrintView", "PrintViewCommand", null, "PrintView", "Ctrl+P"),
        // The search is the window's own command (no view-model command); the window knows it by this name.
        new("SearchCommands", "SearchCommands", null, "SearchCommands", "F3"),
        new("SearchCommands2", "SearchCommands", null, "SearchCommands", "Ctrl+Shift+P"),
    ];

    /// <summary>
    /// The keys each shortcut has with the user's choices: the text saved for its id, the default when none is saved, and
    /// no keys (null) when the user took them away (saved as empty text).
    /// </summary>
    public static IReadOnlyList<(WindowShortcut Shortcut, ShortcutKeys? Keys)> Resolve(IReadOnlyDictionary<string, string>? chosen) =>
    [
        .. All.Select(shortcut =>
        {
            string text = chosen is not null && chosen.TryGetValue(shortcut.Id, out var saved) ? saved : shortcut.DefaultKeys;
            return (shortcut, ShortcutText.TryParse(text, out var keys) ? keys : (ShortcutKeys?)null);
        })
    ];

    /// <summary>
    /// What is wrong with the user's choices, as (id, reason) with reason "Invalid" (not a combination), "NotAllowed" (see
    /// <see cref="ShortcutText.IsAllowed"/>) or "Duplicate" (another shortcut has the same keys). Empty when all is well.
    /// </summary>
    public static IReadOnlyList<(string Id, string Reason)> Problems(IReadOnlyDictionary<string, string>? chosen)
    {
        var problems = new List<(string, string)>();
        var used = new Dictionary<ShortcutKeys, string>();
        foreach (var shortcut in All)
        {
            bool custom = chosen is not null && chosen.ContainsKey(shortcut.Id);
            string text = custom ? chosen![shortcut.Id] : shortcut.DefaultKeys;
            if (custom && text.Length == 0) continue;
            if (!ShortcutText.TryParse(text, out var keys)) { problems.Add((shortcut.Id, "Invalid")); continue; }
            if (custom && !ShortcutText.IsAllowed(keys)) { problems.Add((shortcut.Id, "NotAllowed")); continue; }
            if (!used.TryAdd(keys, shortcut.Id)) { problems.Add((shortcut.Id, "Duplicate")); if (!problems.Contains((used[keys], "Duplicate"))) problems.Add((used[keys], "Duplicate")); }
        }
        return problems;
    }
}
