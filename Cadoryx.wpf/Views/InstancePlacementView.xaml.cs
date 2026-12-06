using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cadoryx.ViewModels;
namespace Cadoryx.wpf.Views;
/// <summary>
/// The names and the placement of the selected instance. Enter in a field does what its button did (2026-12-06: "Rename"
/// beside each name and "Apply instance placement" under the numbers are gone; typed values did nothing until the button was
/// found and clicked). Undo takes each back.
/// </summary>
public partial class InstancePlacementView : UserControl
{
    public InstancePlacementView()
    {
        InitializeComponent();
        // Handled keys too: a number box takes Enter to commit its text.
        AddHandler(KeyDownEvent,new KeyEventHandler(OnFieldKeyDown),true);
    }

    private void OnFieldKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter||Keyboard.Modifiers!=ModifierKeys.None||CommandFor(e.OriginalSource as DependencyObject) is not {} command)return;
        // What is being typed is told to the view model first, and the command runs after the box has finished with the key.
        Controls.DialogKeys.CommitFocused(Keyboard.FocusedElement as DependencyObject??e.OriginalSource as DependencyObject);
        e.Handled=true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{if(command.CanExecute(null))command.Execute(null);});
    }

    /// <summary>What Enter does in the field the key was pressed in: rename the instance, rename the definition, or place the instance.</summary>
    internal ICommand? CommandFor(DependencyObject? source)
    {
        if(DataContext is not InstancePlacementViewModel vm)return null;
        for(var current=source;current is not null&&!ReferenceEquals(current,this);current=current is Visual?VisualTreeHelper.GetParent(current)??LogicalTreeHelper.GetParent(current):LogicalTreeHelper.GetParent(current))
        {
            if(ReferenceEquals(current,OccurrenceNameInput))return vm.RenameOccurrenceCommand;
            if(ReferenceEquals(current,DefinitionNameInput))return vm.RenameDefinitionCommand;
            if(ReferenceEquals(current,PlacementFields))return vm.ApplyCommand;
        }
        return null;
    }
}
