using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;

namespace Cadoryx.wpf.Controls;

/// <summary>
/// While an editor window is open, the panels that change the document (modeling, properties, model tree, command line, AI assistant) and the
/// content of a technical drawing window take no mouse or keyboard input: a press there says in the status bar that an editor is open and
/// brings the editor to the front. The viewport, the view commands, the review panel and the messages stay as they are.
/// </summary>
public static class EditorLock
{
    private static bool registered;
    public static readonly Type[] LockedPanels=[typeof(ModelingToolboxView),typeof(PropertiesToolboxView),typeof(ModelTreeToolboxView),typeof(CommandLineToolboxView),typeof(AiAssistantToolboxView),typeof(TechnicalDrawingWindow)];
    public static void Register()
    {
        if(registered)return;registered=true;
        foreach(var type in LockedPanels)
        {
            EventManager.RegisterClassHandler(type,UIElement.PreviewMouseDownEvent,new MouseButtonEventHandler(OnInput));
            EventManager.RegisterClassHandler(type,UIElement.PreviewKeyDownEvent,new KeyEventHandler(OnInput));
            EventManager.RegisterClassHandler(type,UIElement.PreviewTextInputEvent,new TextCompositionEventHandler(OnInput));
        }
    }
    private static void OnInput(object sender,RoutedEventArgs e)
    {
        if(e.Handled||Application.Current?.MainWindow?.DataContext is not MainWindowViewModel {IsEditorOpen:true} main)return;
        // A drawing window keeps its title bar, so that it can still be moved or closed.
        if(sender is Window window&&(window.Content is not DependencyObject content||!IsWithin(e.OriginalSource as DependencyObject,content)))return;
        e.Handled=true;main.RefuseWhileEditing();
    }
    private static bool IsWithin(DependencyObject? node,DependencyObject root)
    {
        for(;node is not null;node=node is Visual or System.Windows.Media.Media3D.Visual3D?VisualTreeHelper.GetParent(node)??LogicalTreeHelper.GetParent(node):LogicalTreeHelper.GetParent(node))
            if(ReferenceEquals(node,root))return true;
        return false;
    }
}
