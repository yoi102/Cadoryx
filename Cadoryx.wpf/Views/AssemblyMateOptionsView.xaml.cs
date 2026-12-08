using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadoryx.ViewModels;
namespace Cadoryx.wpf.Views;
/// <summary>
/// The selected mate's flip and its distance or angle (2026-12-09, A2). As in the instance's placement below it, Enter in a box, or
/// leaving it, applies the value and solves the assembly in one step; Esc shows the mate as it is again; Ctrl+Z takes a change back.
/// </summary>
public partial class AssemblyMateOptionsView : UserControl
{
    public AssemblyMateOptionsView()
    {
        InitializeComponent();
        // Handled keys too: a number box takes Enter to commit its text.
        AddHandler(KeyDownEvent,new KeyEventHandler(OnFieldKeyDown),true);
        // Leaving a box applies it at once, while the boxes still hold the mate they were loaded for (as InstancePlacementView does).
        AddHandler(LostFocusEvent,new RoutedEventHandler(OnFieldLostFocus),true);
    }

    private AssemblyMateOptionsViewModel? Vm=>DataContext as AssemblyMateOptionsViewModel;

    private void OnFieldLostFocus(object sender,RoutedEventArgs e)
    {
        if(CommandFor(e.OriginalSource as DependencyObject) is not {} command)return;
        if(ReferenceEquals(CommandFor(Keyboard.FocusedElement as DependencyObject),command))return;
        if(command.CanExecute(null))command.Execute(null);
    }

    private void OnFieldKeyDown(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers!=ModifierKeys.None||e.Key is not (Key.Enter or Key.Escape)||CommandFor(e.OriginalSource as DependencyObject) is not {} command)return;
        e.Handled=true;
        if(e.Key==Key.Escape){Vm?.Revert();return;}
        // What is being typed is told to the view model first, then the box has finished with Enter.
        Controls.DialogKeys.CommitFocused(Keyboard.FocusedElement as DependencyObject??e.OriginalSource as DependencyObject);
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{if(command.CanExecute(null))command.Execute(null);});
    }

    /// <summary>What Enter does in the box the key was pressed in: apply the distance or the angle.</summary>
    internal ICommand? CommandFor(DependencyObject? source)
    {
        if(Vm is not {} vm)return null;
        for(var current=source;current is not null&&!ReferenceEquals(current,this);current=current is Visual?VisualTreeHelper.GetParent(current)??LogicalTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
        {
            if(ReferenceEquals(current,DistanceInput))return vm.ApplyDistanceCommand;
            if(ReferenceEquals(current,AngleInput))return vm.ApplyAngleCommand;
        }
        return null;
    }
}
