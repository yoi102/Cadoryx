using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Views;

public partial class MainStatusBarView
{
    public MainStatusBarView()
    {
        InitializeComponent();
    }

    private async void GridVisibleClicked(object sender,RoutedEventArgs e)
    {
        if(DataContext is MainWindowViewModel main && main.ActiveDocument is {} doc)
            await ApplyAsync(main,doc.SetGridAsync(visible:((ToggleButton)sender).IsChecked==true));
    }

    private async void GridSnapClicked(object sender,RoutedEventArgs e)
    {
        if(DataContext is MainWindowViewModel main && main.ActiveDocument is {} doc)
            await ApplyAsync(main,doc.SetGridAsync(snap:((ToggleButton)sender).IsChecked==true));
    }

    private async void GridSpacingLostFocus(object sender,KeyboardFocusChangedEventArgs e)=>await CommitSpacingAsync();

    private async void GridSpacingKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter)
        {
            await CommitSpacingAsync();
            e.Handled=true;
        }
        else if(e.Key==Key.Escape)
        {
            // Esc discards the typed value and shows the document's spacing again.
            if(DataContext is MainWindowViewModel{ActiveDocument:{} doc})GridSpacingInput.Value=doc.GridSpacingMm;
            e.Handled=true;
        }
    }

    private async Task CommitSpacingAsync()
    {
        if(DataContext is not MainWindowViewModel main || main.ActiveDocument is not {} doc)return;
        if(GridSpacingInput.Value is not double spacing){GridSpacingInput.Value=doc.GridSpacingMm;return;}
        if(spacing==doc.GridSpacingMm)return;
        await ApplyAsync(main,doc.SetGridAsync(spacingMm:spacing));
    }

    private static async Task ApplyAsync(MainWindowViewModel main,Task task)
    {
        try { await task; }
        catch(Exception ex) { main.Report(ex); }
    }
}
