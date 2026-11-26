using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

public partial class MainWindowViewModel
{
    private (ICommand Command,object? Parameter,string Name)? lastCommand;

    /// <summary>The tool Space or Enter in the viewport repeats, for the status text; null before any.</summary>
    public string? LastCommandName=>lastCommand?.Name;

    /// <summary>Remembers a tool started from the ribbon so it can be repeated, as in other CAD applications.</summary>
    public void RememberCommand(ICommand command,object? parameter,string name)
    {
        ArgumentNullException.ThrowIfNull(command);
        lastCommand=(command,parameter,name);
        OnPropertyChanged(nameof(LastCommandName));RepeatLastCommandCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute=nameof(CanRepeatLastCommand))]
    private void RepeatLastCommand()
    {
        if(lastCommand is not {} last||!last.Command.CanExecute(last.Parameter))return;
        last.Command.Execute(last.Parameter);
        CommandLine.RecordAction(string.Format(Cadoryx.Lang.Strings.Strings.TerminalRepeatFormat,last.Name));
    }
    private bool CanRepeatLastCommand()=>lastCommand is {} last&&last.Command.CanExecute(last.Parameter);
}
