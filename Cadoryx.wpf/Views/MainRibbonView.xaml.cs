using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using Cadoryx.ViewModels;

namespace Cadoryx.wpf.Views;

public partial class MainRibbonView
{
    // Ribbon commands that start a modeling tool or editor; Space or Enter in the viewport runs the last one again.
    // File, history, view and display commands are not repeated.
    internal static readonly HashSet<string> RepeatableCommands=new(StringComparer.Ordinal)
    {
        "StartToolCommand","StartSketchFeatureCommand","NewSketchCommand","SurfaceEditCommand","WeldmentCommand",
        "SweepCommand","LoftCommand","SketchOnFaceCommand","ShellCommand","DraftCommand","SolidOffsetCommand","PlanarPushPullCommand",
        "OffsetFacesCommand","DefeatureCommand","ContourFilletCommand","ContourChamferCommand","LocalFeatureCommand",
        "SheetMetalCommand","StandardPartsCommand","MechanismCommand","StaticStudyCommand","CamCommand","EditHolesCommand","EditExtrusionsCommand",
        "EditRepetitionsCommand","EditDatumsCommand","EditAssemblyRepetitionsCommand","EditParametersCommand","BodyEditCommand",
        "ThreadFeatureCommand",
    };

    public MainRibbonView()
    {
        InitializeComponent();
        AddHandler(ButtonBase.ClickEvent,new RoutedEventHandler(OnRibbonButtonClicked),true);
    }
    private void OnRibbonButtonClicked(object sender,RoutedEventArgs e)
    {
        if(e.OriginalSource is not ButtonBase {Command:{} command} button||DataContext is not MainWindowViewModel main||
           BindingOperations.GetBinding(button,ButtonBase.CommandProperty)?.Path?.Path is not {} path||!RepeatableCommands.Contains(path))
            return;
        main.RememberCommand(command,button.CommandParameter,Cadoryx.wpf.Controls.CommandPalette.NameOf(button)??path);
    }
    private void OnMeasureMenuClicked(object sender,System.Windows.RoutedEventArgs e)
    {
        if(sender is not System.Windows.Controls.Button {ContextMenu:{} menu} button||
            DataContext is not Cadoryx.ViewModels.MainWindowViewModel {ActiveDocument:not null})return;
        menu.PlacementTarget=button;menu.IsOpen=true;
    }

    /// <summary>Opens the search of the commands (F3); it is the window's, which knows the menus and the keys.</summary>
    private void OnSearchCommandsClicked(object sender,RoutedEventArgs e)=>(Window.GetWindow(this) as MainWindow)?.SearchCommands();

    /// <summary>Opens the section plane options (fill, opacity, pattern of every plane's cut faces) of the active document.</summary>
    private void OnSectionSettingsClicked(object sender,System.Windows.RoutedEventArgs e)
    {
        if(DataContext is not Cadoryx.ViewModels.MainWindowViewModel {ActiveDocument:{} document})return;
        SectionSettingsWindow.Show(document.Review,Window.GetWindow(this));
    }
}
