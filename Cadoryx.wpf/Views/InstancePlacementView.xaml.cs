using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadoryx.ViewModels;
namespace Cadoryx.wpf.Views;
/// <summary>
/// The names and the placement of the selected instance. Enter in a field, or leaving it, does what its button did (2026-12-06:
/// "Rename" beside each name and "Apply instance placement" under the numbers are gone; typed values did nothing until the
/// button was found and clicked). The placement is applied when the keyboard leaves its fields, not between two of them, so that
/// X, Y and Z changed one after another are one step. Esc shows the instance as it is again. Undo takes each change back.
/// This is how the body's own name above behaves.
/// </summary>
public partial class InstancePlacementView : UserControl
{
    public InstancePlacementView()
    {
        InitializeComponent();
        // Handled keys too: a number box takes Enter to commit its text.
        AddHandler(KeyDownEvent,new KeyEventHandler(OnFieldKeyDown),true);
        OccurrenceNameInput.LostKeyboardFocus+=(_,_)=>Run(Vm?.RenameOccurrenceCommand);
        DefinitionNameInput.LostKeyboardFocus+=(_,_)=>Run(Vm?.RenameDefinitionCommand);
        PlacementFields.IsKeyboardFocusWithinChanged+=(_,e)=>{if(e.NewValue is false)Run(Vm?.ApplyCommand);};
    }

    private InstancePlacementViewModel? Vm=>DataContext as InstancePlacementViewModel;

    // After the field has finished with what made it run (Enter commits a number box's text, a lost focus a text box's).
    private void Run(ICommand? command)
    {
        if(command is null)return;
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{if(command.CanExecute(null))command.Execute(null);});
    }

    private void OnFieldKeyDown(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers!=ModifierKeys.None||e.Key is not (Key.Enter or Key.Escape)||CommandFor(e.OriginalSource as DependencyObject) is not {} command)return;
        e.Handled=true;
        if(e.Key==Key.Escape){Vm?.Revert();return;}
        // What is being typed is told to the view model first.
        Controls.DialogKeys.CommitFocused(Keyboard.FocusedElement as DependencyObject??e.OriginalSource as DependencyObject);
        Run(command);
    }

    /// <summary>What Enter does in the field the key was pressed in: rename the instance, rename the definition, or place the instance.</summary>
    internal ICommand? CommandFor(DependencyObject? source)
    {
        if(Vm is not {} vm)return null;
        for(var current=source;current is not null&&!ReferenceEquals(current,this);current=current is Visual?VisualTreeHelper.GetParent(current)??LogicalTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
        {
            if(ReferenceEquals(current,OccurrenceNameInput))return vm.RenameOccurrenceCommand;
            if(ReferenceEquals(current,DefinitionNameInput))return vm.RenameDefinitionCommand;
            if(ReferenceEquals(current,PlacementFields))return vm.ApplyCommand;
        }
        return null;
    }
}
