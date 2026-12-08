using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Controls;

/// <summary>
/// Every number box of the application takes a formula (2026-12-08, the first batch after the comparison with other CAD;
/// Cadoryx.wpf/Controls/NumberBoxExpressions.cs): what is typed may start with "=", use + − × ÷ and parentheses, units (mm, cm, m, in, ft,
/// deg or °, rad), pi and the functions of the parameters, and the names of the active document's parameters (<see cref="NumberExpression"/>).
/// While a formula is being typed the box keeps its value; Enter or leaving the box puts the value of the formula in its place, as if the
/// number had been typed. A formula that cannot be read marks the box and says why in the status bar, and Enter on it does nothing else, so
/// that an editor does not go on with the old value. Plain numbers are typed as before: the number box reads them itself.
/// Avalonia's number box takes any character typed and keeps its value while the text is not a number, so unlike MahApps' it needs no
/// filter of the typed text; it would put its old value back when it is left, which is why leaving it turns the formula into its value first.
/// </summary>
public static class NumberBoxExpressions
{
    private static bool registered;

    /// <summary>Marks a number box that this class marked as wrong, so that it takes away only its own mark.</summary>
    private static readonly AttachedProperty<bool> MarkedProperty=AvaloniaProperty.RegisterAttached<NumericUpDown,bool>("Marked",typeof(NumberBoxExpressions));

    /// <summary>Whether the box is marked for a formula that cannot be read.</summary>
    public static bool IsMarked(NumericUpDown number)=>number.GetValue(MarkedProperty);

    public static void Register()
    {
        if(registered)return;registered=true;
        // A character typed or text pasted is a new attempt: the mark of the last one goes.
        InputElement.TextInputEvent.AddClassHandler<TextBox>((box,_)=>{if(NumberOf(box) is {} number)Clear(number);},RoutingStrategies.Tunnel);
        TextBox.PastingFromClipboardEvent.AddClassHandler<TextBox>((box,_)=>{if(NumberOf(box) is {} number)Clear(number);});
        // Before the number box reads its text when it is left (it runs on the way up from its text box).
        InputElement.LostFocusEvent.AddClassHandler<TextBox>((box,e)=>{if(ReferenceEquals(e.Source,box))Commit(box);});
        // The window's tunnel runs before the window's own Enter handlers (an editor's Enter confirms) and before the number box's.
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>(OnKeyDown,RoutingStrategies.Tunnel);
    }

    /// <summary>The number box whose text this box holds, when it takes typed values.</summary>
    private static NumericUpDown? NumberOf(TextBox box)=>
        box.TemplatedParent is NumericUpDown {IsReadOnly:false} number&&!box.IsReadOnly&&box.IsEffectivelyEnabled?number:null;

    private static void OnKeyDown(TopLevel top,KeyEventArgs e)
    {
        if(e.Handled||e.Key!=Key.Enter||top.FocusManager?.GetFocusedElement() is not TextBox box||NumberOf(box) is null)return;
        if(!Commit(box)){e.Handled=true;box.SelectAll();}
    }

    /// <summary>
    /// Puts the value of the formula in the box in its place. False, with the box marked and the reason in the status bar, when it cannot be
    /// read; true when there is nothing to do.
    /// </summary>
    internal static bool Commit(TextBox box)
    {
        if(NumberOf(box) is not {} number||box.Text is not {} text||!NumberExpression.IsExpression(text))return true;
        Clear(number);
        if(!NumberExpression.TryEvaluate(text,NumberQuantity.Auto,out double value,out string error)||!Fits(value))
        {
            if(error.Length==0)error=string.Format(Cadoryx.Lang.Strings.Strings.NumberExpressionInvalidFormat,text.Trim());
            number.SetValue(MarkedProperty,true);
            DataValidationErrors.SetErrors(number,[error]);
            if(MainWindows.Main?.DataContext is MainWindowViewModel main)main.StatusText=error;
            return false;
        }
        // A box of whole numbers (it reads no decimal point) takes the value rounded, as WPF's boxes without decimals do.
        if((number.ParsingNumberStyle&NumberStyles.AllowDecimalPoint)==0)value=Math.Round(value);
        // The number in place of the formula, in the format the box reads; the box reads it as typed (its value follows at once) and shows
        // it in its own format when it is left.
        box.Text=value.ToString("G15",number.NumberFormat);
        box.CaretIndex=box.Text.Length;box.ClearSelection();
        return true;
    }
    /// <summary>Whether the number box can hold <paramref name="value"/> (its values are decimals).</summary>
    private static bool Fits(double value)=>Math.Abs(value)<(double)decimal.MaxValue;

    private static void Clear(NumericUpDown number)
    {
        if(!number.GetValue(MarkedProperty))return;
        number.SetValue(MarkedProperty,false);
        DataValidationErrors.ClearErrors(number);
    }
}
