using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views.Ribbon;
using Cadoryx.ViewModels;

namespace Cadoryx.Ava.Views;

/// <summary>
/// The ribbon of the main window (Cadoryx.wpf/Views/MainRibbonView.xaml.cs): remembers the last modeling command for Space and Enter in the
/// viewport, opens the menus of the buttons that have one, the search of the commands and the section plane options.
/// </summary>
public partial class MainRibbonView : UserControl
{
    public MainRibbonView()
    {
        InitializeComponent();
        // The menus of the buttons have the button's view model from the start (WPF: DataContext="{Binding PlacementTarget.DataContext}"),
        // not only once they are open: the search of the commands and the keys shown in them read their items' commands before that.
        foreach(var control in this.GetLogicalDescendants().OfType<Control>())
            if(control.ContextMenu is {} menu)menu[!DataContextProperty]=control[!DataContextProperty];
        // Every click of a ribbon button (or toggle), before its command runs, also when something handled it.
        AddHandler(Button.ClickEvent,OnRibbonButtonClicked,RoutingStrategies.Bubble,handledEventsToo:true);
    }

    // Ribbon commands that start a modeling tool or editor; Space or Enter in the viewport runs the last one again.
    // File, history, view and display commands are not repeated (RibbonCommands.Repeatable).
    private void OnRibbonButtonClicked(object? sender,RoutedEventArgs e)
    {
        if(e.Source is not Button {Command:{} command} button||DataContext is not MainWindowViewModel main||
           RibbonCommands.RepeatableName(main,command) is not {} name)
            return;
        main.RememberCommand(command,button.CommandParameter,CommandPalette.NameOf(button)??name);
    }

    /// <summary>A button without a command whose click opens its menu (standard views, visual effects, measure), while a document is open.</summary>
    private void OnMenuButtonClicked(object? sender,RoutedEventArgs e)
    {
        if(sender is not Button {ContextMenu:{} menu} button||DataContext is not MainWindowViewModel {ActiveDocument:not null})return;
        menu.Open(button);
    }

    /// <summary>Opens the search of the commands (F3); it is the window's, which knows the menus and the keys.</summary>
    private void OnSearchCommandsClicked(object? sender,RoutedEventArgs e)=>(TopLevel.GetTopLevel(this) as MainWindow)?.SearchCommands();

    /// <summary>Opens the section plane options (fill, opacity, pattern of every plane's cut faces) of the active document.</summary>
    private void OnSectionSettingsClicked(object? sender,RoutedEventArgs e)
    {
        if(DataContext is not MainWindowViewModel {ActiveDocument:{} document})return;
        _=SectionSettingsWindow.Show(document.Review,TopLevel.GetTopLevel(this) as Window??MainWindows.Main);
    }
}
