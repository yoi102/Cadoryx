using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Cadoryx.ViewModels;
using MahApps.Metro.Controls;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// Every number box of the application takes a formula (2026-12-08, the first batch after the comparison with other CAD): what is typed
/// may start with "=", use + − × ÷ and parentheses, units (mm, cm, m, in, ft, deg or °, rad), pi and the functions of the parameters,
/// and the names of the active document's parameters (<see cref="NumberExpression"/>). While a formula is being typed the box keeps
/// its value; Enter or leaving the box puts the value of the formula in its place, as if the number had been typed. A formula that
/// cannot be read marks the box and says why in the status bar, and Enter on it does nothing else, so that an editor does not go on
/// with the old value. Plain numbers are typed as before: the number box reads them itself.
/// </summary>
public static class NumberBoxExpressions
{
    private const int MaximumLength=256;
    private static bool registered;

    /// <summary>Marks the errors this class puts on a box, so that it takes away only its own.</summary>
    private sealed class FormulaRule:ValidationRule
    {
        public static readonly FormulaRule Instance=new();
        public override ValidationResult Validate(object value,CultureInfo cultureInfo)=>ValidationResult.ValidResult;
    }

    /// <summary>
    /// The slot of a driving value (P12, 2026-12-09): a formula committed in the box is told to it, which keeps the value linked to the
    /// parameters it names. A linked box shows its value in italics and, unless it has a tip of its own, what drives it as its tip.
    /// </summary>
    public static readonly DependencyProperty LinkProperty=DependencyProperty.RegisterAttached("Link",typeof(ParameterLinkSlot),typeof(NumberBoxExpressions),
        new PropertyMetadata(null,OnLinkChanged));
    public static ParameterLinkSlot? GetLink(DependencyObject element)=>(ParameterLinkSlot?)element.GetValue(LinkProperty);
    public static void SetLink(DependencyObject element,ParameterLinkSlot? value)=>element.SetValue(LinkProperty,value);
    private static void OnLinkChanged(DependencyObject element,DependencyPropertyChangedEventArgs e)
    {
        if(element is not FrameworkElement box)return;
        if(e.NewValue is not ParameterLinkSlot slot)
        {
            if(BindingOperations.GetBinding(box,FrameworkElement.ToolTipProperty)?.Source is ParameterLinkSlot)BindingOperations.ClearBinding(box,FrameworkElement.ToolTipProperty);
            BindingOperations.ClearBinding(box,Control.FontStyleProperty);return;
        }
        // Bindings, which listen to the slot without keeping the box alive. A box with a tip of its own keeps it.
        if(box.ReadLocalValue(FrameworkElement.ToolTipProperty)==DependencyProperty.UnsetValue||BindingOperations.GetBinding(box,FrameworkElement.ToolTipProperty)?.Source is ParameterLinkSlot)
            box.SetBinding(FrameworkElement.ToolTipProperty,new Binding(nameof(ParameterLinkSlot.Tip)){Source=slot});
        box.SetBinding(Control.FontStyleProperty,new Binding(nameof(ParameterLinkSlot.Tip)){Source=slot,Converter=LinkedStyle.Instance});
    }
    private sealed class LinkedStyle:IValueConverter
    {
        public static readonly LinkedStyle Instance=new();
        public object Convert(object? value,Type targetType,object? parameter,CultureInfo culture)=>value is null?FontStyles.Normal:FontStyles.Italic;
        public object ConvertBack(object? value,Type targetType,object? parameter,CultureInfo culture)=>throw new NotSupportedException();
    }

    public static void Register()
    {
        if(registered)return;registered=true;
        EventManager.RegisterClassHandler(typeof(TextBox),UIElement.PreviewTextInputEvent,new TextCompositionEventHandler(OnPreviewTextInput));
        EventManager.RegisterClassHandler(typeof(TextBox),DataObject.PastingEvent,new DataObjectPastingEventHandler(OnPasting));
        EventManager.RegisterClassHandler(typeof(TextBox),TextBoxBase.TextChangedEvent,new TextChangedEventHandler(OnTextChanged));
        EventManager.RegisterClassHandler(typeof(TextBox),Keyboard.LostKeyboardFocusEvent,new KeyboardFocusChangedEventHandler(OnLostKeyboardFocus));
        // The window's class handler runs before the window's own Enter handlers (an editor's Enter confirms); the text box's for a box
        // in a popup, which has no window.
        EventManager.RegisterClassHandler(typeof(Window),Keyboard.PreviewKeyDownEvent,new KeyEventHandler(OnPreviewKeyDown));
        EventManager.RegisterClassHandler(typeof(TextBox),Keyboard.PreviewKeyDownEvent,new KeyEventHandler(OnPreviewKeyDown));
    }

    /// <summary>The number box whose text this box holds, when it takes typed values.</summary>
    private static NumericUpDown? NumberOf(TextBox box)=>
        box.TemplatedParent is NumericUpDown {InterceptManualEnter:true,IsReadOnly:false} number&&!box.IsReadOnly&&box.IsEnabled?number:null;

    private static string WithInput(TextBox box,string input)
    {
        int start=Math.Clamp(box.SelectionStart,0,box.Text.Length),length=Math.Clamp(box.SelectionLength,0,box.Text.Length-start);
        return box.Text.Remove(start,length).Insert(start,input);
    }
    private static void Insert(TextBox box,string input)
    {
        int at=box.SelectionStart;
        box.SelectedText=input;box.Select(at+input.Length,0);
    }

    private static void OnPreviewTextInput(object sender,TextCompositionEventArgs e)
    {
        if(e.Handled||sender is not TextBox box||NumberOf(box) is not {} number||string.IsNullOrEmpty(e.Text)||e.Text.Any(char.IsControl))return;
        Clear(number);
        string text=WithInput(box,e.Text);
        if(text.Length>MaximumLength)return;
        // A space after a number begins a formula ("2 + 3"); the number box would refuse it.
        if(NumberExpression.IsExpression(text)||string.IsNullOrWhiteSpace(e.Text)&&!string.IsNullOrWhiteSpace(text)){Insert(box,e.Text);e.Handled=true;}
    }

    private static void OnPasting(object sender,DataObjectPastingEventArgs e)
    {
        if(sender is not TextBox box||NumberOf(box) is not {} number||e.SourceDataObject.GetData(DataFormats.UnicodeText) is not string pasted)return;
        // A value copied from a table or a line of text comes with its line end.
        pasted=pasted.Trim();
        if(pasted.Length==0||pasted.Any(char.IsControl))return;
        string text=WithInput(box,pasted);
        if(text.Length>MaximumLength||!NumberExpression.IsExpression(text))return;
        Clear(number);e.CancelCommand();e.Handled=true;Insert(box,pasted);
    }

    /// <summary>The number box would read a formula as a wrong number and put its old value back while it is typed.</summary>
    private static void OnTextChanged(object sender,TextChangedEventArgs e)
    {
        if(sender is TextBox box&&NumberOf(box) is not null&&NumberExpression.IsExpression(box.Text))e.Handled=true;
    }

    private static void OnLostKeyboardFocus(object sender,KeyboardFocusChangedEventArgs e)
    {
        if(sender is TextBox box&&ReferenceEquals(e.OriginalSource,box))Commit(box);
    }

    private static void OnPreviewKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Handled||e.Key!=Key.Enter||Keyboard.FocusedElement is not TextBox box||NumberOf(box) is null)return;
        if(!Commit(box)){e.Handled=true;box.SelectAll();}
    }

    /// <summary>
    /// Puts the value of the formula in the box in its place. False, with the box marked and the reason in the status bar, when it cannot be
    /// read; true when there is nothing to do.
    /// </summary>
    internal static bool Commit(TextBox box)
    {
        if(NumberOf(box) is not {} number||!NumberExpression.IsExpression(box.Text))return true;
        Clear(number);
        string typed=box.Text;
        if(!NumberExpression.TryEvaluate(box.Text,NumberQuantity.Auto,out double value,out string error))
        {
            if(number.GetBindingExpression(NumericUpDown.ValueProperty) is {} binding)
                Validation.MarkInvalid(binding,new ValidationError(FormulaRule.Instance,binding,error,null));
            if(Application.Current?.MainWindow?.DataContext is MainWindowViewModel main)main.StatusText=error;
            return false;
        }
        if((number.NumericInputMode&NumericInput.Decimal)==0)value=Math.Round(value);
        number.SetCurrentValue(NumericUpDown.ValueProperty,(double?)value);
        // The number in place of the formula, in the culture the box reads; the box then shows it in its own format when it is left.
        box.Text=(number.Value??value).ToString("G15",number.Language.GetSpecificCulture());
        box.Select(box.Text.Length,0);
        // The formula stays as the value's link when it names a parameter; any other text takes a link away.
        GetLink(number)?.Typed(NumberExpression.LinkedFormula(typed));
        return true;
    }

    private static void Clear(NumericUpDown number)
    {
        if(number.GetBindingExpression(NumericUpDown.ValueProperty) is {} binding&&Validation.GetErrors(number).Any(e=>e.RuleInError is FormulaRule))
            Validation.ClearInvalid(binding);
    }
}
