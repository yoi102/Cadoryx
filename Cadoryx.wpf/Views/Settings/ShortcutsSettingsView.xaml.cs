using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.ViewModels.Settings;
using Cadoryx.wpf.Controls;

namespace Cadoryx.wpf.Views.Settings;

public partial class ShortcutsSettingsView : UserControl
{
    public ShortcutsSettingsView() => InitializeComponent();

    /// <summary>
    /// The keys pressed in a field become its text: "Ctrl+Shift+K" for that press. Delete or Backspace alone takes the keys
    /// away. Tab, Esc and Enter alone keep their meaning in the dialog, and a modifier key alone waits for the key that follows.
    /// </summary>
    private void OnKeysPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: ShortcutRowViewModel row }) return;
        if (TakeKeys(row, e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) e.Handled = true;
    }

    /// <summary>Gives a row the keys of a key press. False when the press is left to the text box and the dialog.</summary>
    internal static bool TakeKeys(ShortcutRowViewModel row, Key key, ModifierKeys modifiers)
    {
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin or Key.None) return false;
        if (modifiers == ModifierKeys.None)
        {
            if (key is Key.Tab or Key.Escape or Key.Enter) return false;
            if (key is Key.Delete or Key.Back) { row.Keys = ""; return true; }
        }
        // A key without a name here (a keypad key, a punctuation key) is not taken: the text stays, and typing goes on as usual.
        if (WindowShortcutBindings.KeysOf(key, modifiers) is not { } keys) return false;
        // A letter or a digit alone or with Shift is typing: the text box has it.
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && keys.Key.Length == 1) return false;
        row.Keys = keys.ToString();
        return true;
    }
}
