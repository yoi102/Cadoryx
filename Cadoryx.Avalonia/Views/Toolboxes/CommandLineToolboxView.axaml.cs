using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Cadoryx.Ava.Views.Panels;
using Cadoryx.ViewModels.Toolboxes;

namespace Cadoryx.Ava.Views.Toolboxes;

/// <summary>
/// The command panel (Cadoryx.wpf/Views/Toolboxes/CommandLineToolboxView.xaml.cs): Enter runs the command (or takes the chosen completion),
/// Tab completes, the arrows walk the completions or the earlier commands, Esc stops a running command or closes the completions; a click on a
/// completion takes it; the output follows its last line.
/// </summary>
public partial class CommandLineToolboxView : UserControl
{
    private INotifyCollectionChanged? entries;
    private bool scrollPending;

    public CommandLineToolboxView()
    {
        InitializeComponent();
        EditorLock.Attach(this);
        Loaded+=(_,_)=>Attach(DataContext as CommandLineToolboxViewModel);
        Unloaded+=(_,_)=>Attach(null);
        DataContextChanged+=(_,_)=>Attach(IsLoaded?DataContext as CommandLineToolboxViewModel:null);
        // On the way in: the text box would use Enter, Tab and the arrows itself.
        CommandInput.AddHandler(KeyDownEvent,OnCommandKeyDown,RoutingStrategies.Tunnel);
        SuggestionList.AddHandler(PointerReleasedEvent,OnSuggestionPointerReleased,RoutingStrategies.Bubble,true);
    }

    private void Attach(CommandLineToolboxViewModel? model)
    {
        if(entries is not null)entries.CollectionChanged-=OnEntriesChanged;
        entries=model?.Entries;
        if(entries is not null)entries.CollectionChanged+=OnEntriesChanged;
    }

    private void OnEntriesChanged(object? sender,NotifyCollectionChangedEventArgs e)
    {
        if(scrollPending)return;
        scrollPending=true;
        Dispatcher.UIThread.Post(()=>
        {
            scrollPending=false;
            if(IsLoaded&&OutputList.ItemCount>0)OutputList.ScrollIntoView(OutputList.ItemCount-1);
        },DispatcherPriority.Background);
    }

    private void OnSuggestionPointerReleased(object? sender,PointerReleasedEventArgs e)
    {
        if(e.InitialPressMouseButton!=MouseButton.Left)return;
        if(DataContext is CommandLineToolboxViewModel model&&model.AcceptSelectedSuggestion())
        {
            CommandInput.Focus();
            CommandInput.CaretIndex=CommandInput.Text?.Length??0;
        }
    }

    internal void OnCommandKeyDown(object? sender,KeyEventArgs e)
    {
        if(e.Handled||DataContext is not CommandLineToolboxViewModel model)return;
        if(e.Key==Key.Enter)
        {
            if(!model.AcceptSelectedSuggestion())model.ExecuteCommand.Execute(null);
            else CommandInput.CaretIndex=CommandInput.Text?.Length??0;
            e.Handled=true;
        }
        else if(e.Key==Key.Tab)
        {
            if(model.CompleteFirstSuggestion()){CommandInput.CaretIndex=CommandInput.Text?.Length??0;e.Handled=true;}
        }
        else if(e.Key==Key.Up){if(model.Suggestions.Count>0)model.SelectSuggestion(-1);else model.PreviousCommand.Execute(null);e.Handled=true;}
        else if(e.Key==Key.Down){if(model.Suggestions.Count>0)model.SelectSuggestion(1);else model.NextCommand.Execute(null);e.Handled=true;}
        else if(e.Key==Key.Escape&&model.IsRunning){model.ExecuteCommand.Cancel();e.Handled=true;}
        else if(e.Key==Key.Escape&&model.Suggestions.Count>0){model.CommandText+=" ";CommandInput.CaretIndex=CommandInput.Text?.Length??0;e.Handled=true;}
    }
}
