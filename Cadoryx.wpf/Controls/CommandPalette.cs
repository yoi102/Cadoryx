using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Cadoryx.wpf.Controls;

/// <summary>A command the palette can run: a ribbon button's command, parameter and visible name.</summary>
public sealed record PaletteCommand(string Name,ICommand Command,object? Parameter)
{
    public override string ToString()=>Name;
}

/// <summary>
/// Ctrl+Shift+P: type part of a command's name and press Enter, as command search works in other applications.
/// Lists the ribbon's commands (every tab, not only the open one) that can run now.
/// </summary>
public static class CommandPalette
{
    /// <summary>Every word of <paramref name="query"/> occurs in <paramref name="name"/>, ignoring case.</summary>
    public static bool Matches(string name,string query)=>
        query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word=>name.Contains(word,StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The named buttons with a command under <paramref name="root"/>, through the logical tree so closed tabs count.</summary>
    public static IReadOnlyList<PaletteCommand> Collect(DependencyObject root)
    {
        var found=new List<PaletteCommand>();var seen=new HashSet<(ICommand,object?)>();
        void Walk(object node)
        {
            if(node is ButtonBase {Command:{} command} button&&NameOf(button) is {Length:>0} name&&seen.Add((command,button.CommandParameter)))
                found.Add(new(name,command,button.CommandParameter));
            if(node is DependencyObject element)foreach(var child in LogicalTreeHelper.GetChildren(element))Walk(child);
        }
        Walk(root);
        return found.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    /// <summary>The automation name first: a ribbon button whose tooltip explains how it works names itself there (it is the tooltip otherwise).</summary>
    internal static string? NameOf(ButtonBase button)=>
        System.Windows.Automation.AutomationProperties.GetName(button) is {Length:>0} automation?automation:button.ToolTip as string??button.Content as string;

    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="source"/>.</summary>
    public static void Show(Window owner,DependencyObject source,string title)
    {
        var all=Collect(source);
        var query=new TextBox{Margin=new(8),MinWidth=420,FontSize=14};
        var list=new ListBox{Margin=new(8,0,8,8),MaxHeight=360,MinHeight=120};
        var window=new Window
        {
            Owner=owner,Title=title,WindowStyle=WindowStyle.ToolWindow,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Content=new DockPanel{Children={query,list}},
        };
        DockPanel.SetDock(query,Dock.Top);
        window.SetResourceReference(Control.BackgroundProperty,"MaterialDesign.Brush.Background");
        window.SetResourceReference(Control.ForegroundProperty,"MaterialDesign.Brush.Foreground");
        void Filter()
        {
            list.ItemsSource=all.Where(c=>Matches(c.Name,query.Text)&&c.Command.CanExecute(c.Parameter)).ToArray();
            list.SelectedIndex=list.Items.Count>0?0:-1;
        }
        void Run()
        {
            if(list.SelectedItem is not PaletteCommand command)return;
            window.Close();
            if(command.Command.CanExecute(command.Parameter))command.Command.Execute(command.Parameter);
        }
        query.TextChanged+=(_,_)=>Filter();
        query.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Down&&list.Items.Count>0){list.SelectedIndex=Math.Min(list.Items.Count-1,list.SelectedIndex+1);e.Handled=true;}
            else if(e.Key==Key.Up&&list.Items.Count>0){list.SelectedIndex=Math.Max(0,list.SelectedIndex-1);e.Handled=true;}
            else if(e.Key==Key.Enter){Run();e.Handled=true;}
        };
        list.MouseDoubleClick+=(_,_)=>Run();
        window.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){window.Close();e.Handled=true;}};
        window.Loaded+=(_,_)=>{query.Focus();Filter();};
        window.ShowDialog();
    }
}
