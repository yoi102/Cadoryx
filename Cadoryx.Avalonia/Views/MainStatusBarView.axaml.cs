using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Cadoryx.Ava.Converters;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The status bar of the main window (Cadoryx.wpf/Views/MainStatusBarView.xaml.cs): the grid's switches and spacing write to the active
/// document; a spacing is taken on Enter or when the field is left, and Esc shows the document's spacing again.
/// </summary>
public partial class MainStatusBarView : UserControl
{
    public MainStatusBarView()
    {
        InitializeComponent();
        // The tooltips made of several texts read the view model of the control they belong to, also before they are first shown.
        foreach(var owner in new Control[]{GridSpacingInput,DisplayUnitText})
            if(ToolTip.GetTip(owner) is Control tip)tip[!DataContextProperty]=owner[!DataContextProperty];
        // The field has read its text into its value by then (it commits on Enter and on leaving, and may mark Enter handled).
        GridSpacingInput.AddHandler(KeyDownEvent,GridSpacingKeyDown,RoutingStrategies.Bubble,handledEventsToo:true);
        GridSpacingInput.AddHandler(LostFocusEvent,GridSpacingLostFocus,RoutingStrategies.Bubble,handledEventsToo:true);
    }

    private async void GridVisibleClicked(object? sender,RoutedEventArgs e)
    {
        if(DataContext is MainWindowViewModel main&&main.ActiveDocument is {} doc)
            await ApplyAsync(main,doc.SetGridAsync(visible:((ToggleButton)sender!).IsChecked==true));
    }

    private async void GridSnapClicked(object? sender,RoutedEventArgs e)
    {
        if(DataContext is MainWindowViewModel main&&main.ActiveDocument is {} doc)
            await ApplyAsync(main,doc.SetGridAsync(snap:((ToggleButton)sender!).IsChecked==true));
    }

    private async void GridSpacingLostFocus(object? sender,RoutedEventArgs e)
    {
        // Focus that moves within the field (its text box) does not leave it.
        if(GridSpacingInput.IsKeyboardFocusWithin)return;
        await CommitSpacingAsync();
    }

    private async void GridSpacingKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter)
        {
            e.Handled=true;
            await CommitSpacingAsync();
        }
        else if(e.Key==Key.Escape)
        {
            // Esc discards the typed value and shows the document's spacing again.
            if(DataContext is MainWindowViewModel {ActiveDocument:{} doc})ShowSpacing(doc);
            e.Handled=true;
        }
    }

    private async Task CommitSpacingAsync()
    {
        if(DataContext is not MainWindowViewModel main||main.ActiveDocument is not {} doc)return;
        if(GridSpacingInput.Value is not decimal value){ShowSpacing(doc);return;}
        double spacing=(double)value;
        if(spacing==doc.GridSpacingMm)return;
        await ApplyAsync(main,doc.SetGridAsync(spacingMm:spacing));
    }

    /// <summary>The document's spacing in the field, as the binding shows it (the binding stays).</summary>
    private void ShowSpacing(CadDocumentViewModel doc)
    {
        decimal? spacing=DoubleDecimalConverter.Written(doc.GridSpacingMm);
        GridSpacingInput.SetCurrentValue(NumericUpDown.ValueProperty,spacing);
        GridSpacingInput.SetCurrentValue(NumericUpDown.TextProperty,spacing?.ToString(GridSpacingInput.FormatString,GridSpacingInput.NumberFormat));
    }

    private static async Task ApplyAsync(MainWindowViewModel main,Task task)
    {
        try{await task;}
        catch(Exception ex){main.Report(ex);}
    }
}
