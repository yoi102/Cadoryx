using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// A window shortcut that shares its keys with text editing (Ctrl+A/C/V/Z/Y): it never fires while the keyboard focus
/// is in a text box, password box or editable combo box, even when that box cannot handle the key itself (read-only,
/// nothing on the clipboard), so typing never selects, copies, pastes or undoes model content.
/// </summary>
public sealed class TextSafeKeyGesture(Key key,ModifierKeys modifiers) : KeyGesture(key,modifiers)
{
    public override bool Matches(object targetElement,InputEventArgs inputEventArgs)=>
        !IsTextInput(Keyboard.FocusedElement as DependencyObject)&&base.Matches(targetElement,inputEventArgs);

    public static bool IsTextInput(DependencyObject? element)
    {
        for(var current=element;current is not null;current=current is System.Windows.Media.Visual||current is System.Windows.Media.Media3D.Visual3D?
            System.Windows.Media.VisualTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
        {
            if(current is TextBoxBase or PasswordBox)return true;
            if(current is ComboBox {IsEditable:true})return true;
        }
        return false;
    }

    private static readonly Key[] TextKeys=[Key.A,Key.C,Key.V,Key.X,Key.Z,Key.Y];

    /// <summary>Makes the window's text-editing shortcuts text safe, keeping their commands and parameters.</summary>
    public static void Apply(UIElement window)
    {
        foreach(var binding in window.InputBindings.OfType<KeyBinding>().ToArray())
            if(binding.Gesture is KeyGesture {} gesture and not TextSafeKeyGesture&&(gesture.Modifiers&ModifierKeys.Control)!=0&&
               (gesture.Modifiers&ModifierKeys.Alt)==0&&TextKeys.Contains(gesture.Key))
                binding.Gesture=new TextSafeKeyGesture(gesture.Key,gesture.Modifiers);
    }
}
