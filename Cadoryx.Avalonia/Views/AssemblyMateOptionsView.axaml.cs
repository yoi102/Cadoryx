using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The selected mate's flip and its distance or angle (Cadoryx.wpf/Views/AssemblyMateOptionsView.xaml.cs, 2026-12-09, A2). As in the
/// instance's placement, Enter in a box, or leaving it, applies the value and solves the assembly in one step; Esc shows the mate as it is
/// again; Ctrl+Z takes a change back.
/// </summary>
public partial class AssemblyMateOptionsView : UserControl
{
    public AssemblyMateOptionsView()
    {
        InitializeComponent();
        // Handled keys too: a number box takes Enter to commit its text.
        AddHandler(KeyDownEvent,OnFieldKeyDown,RoutingStrategies.Bubble,true);
        // Leaving a box applies it at once, while the boxes still hold the mate they were loaded for (as InstancePlacementView does).
        AddHandler(LostFocusEvent,OnFieldLostFocus,RoutingStrategies.Bubble,true);
    }

    private AssemblyMateOptionsViewModel? Vm=>DataContext as AssemblyMateOptionsViewModel;

    private void OnFieldLostFocus(object? sender,FocusChangedEventArgs e)
    {
        if(CommandFor(e.Source as Visual) is not {} command)return;
        var next=e.NewFocusedElement as Visual??TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Visual;
        if(ReferenceEquals(CommandFor(next),command))return;
        if(command.CanExecute(null))command.Execute(null);
    }

    private void OnFieldKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.KeyModifiers!=KeyModifiers.None||e.Key is not (Key.Enter or Key.Escape)||CommandFor(e.Source as Visual) is not {} command)return;
        e.Handled=true;
        if(e.Key==Key.Escape){Vm?.Revert();return;}
        // What is being typed is told to the view model first, then the box has finished with Enter.
        DialogKeys.CommitFocused(TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control??e.Source as Control);
        Dispatcher.UIThread.Post(()=>{if(command.CanExecute(null))command.Execute(null);},DispatcherPriority.Input);
    }

    /// <summary>What Enter does in the box the key was pressed in: apply the distance or the angle.</summary>
    internal ICommand? CommandFor(Visual? source)
    {
        if(Vm is not {} vm)return null;
        for(var current=source;current is not null&&!ReferenceEquals(current,this);current=current.GetVisualParent()??(current as ILogical)?.LogicalParent as Visual)
        {
            if(ReferenceEquals(current,DistanceInput))return vm.ApplyDistanceCommand;
            if(ReferenceEquals(current,AngleInput))return vm.ApplyAngleCommand;
        }
        return null;
    }
}
