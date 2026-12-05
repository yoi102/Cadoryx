using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Cadoryx.wpf.Controls;

/// <summary>A command the palette can run: a button's or a menu item's command, parameter and visible name, and its keys if it has any.</summary>
public sealed record PaletteCommand(string Name,ICommand Command,object? Parameter,string? Gesture=null)
{
    public override string ToString()=>Name;
}

/// <summary>
/// Ctrl+Shift+P or F3: type part of a command's name and press Enter, as command search works in other applications.
/// Lists the commands of the ribbon (every tab, not only the open one), of its buttons' menus and of the window's menu
/// that can run now, each with its keys.
/// </summary>
public static class CommandPalette
{
    /// <summary>Every word of <paramref name="query"/> occurs in <paramref name="name"/>, ignoring case.</summary>
    public static bool Matches(string name,string query)=>
        query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word=>name.Contains(word,StringComparison.CurrentCultureIgnoreCase));

    /// <summary>The named buttons with a command under <paramref name="root"/>, through the logical tree so closed tabs count.</summary>
    public static IReadOnlyList<PaletteCommand> Collect(DependencyObject root)=>Collect([root],null);

    /// <summary>
    /// The named buttons and menu items with a command under <paramref name="roots"/>: through the logical tree, so closed tabs
    /// count, and into the menus that buttons open (2026-12-05). A command found twice is listed once, under the name met first.
    /// <paramref name="keys"/> gives the keys of a command whose control does not name them itself.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Collect(IEnumerable<DependencyObject> roots,Func<ICommand,object?,string?>? keys)
    {
        var found=new List<PaletteCommand>();var seen=new HashSet<(ICommand,object?)>();
        void Add(string? name,ICommand? command,object? parameter,string? gesture)
        {
            if(command is null||name is not {Length:>0}||!seen.Add((command,parameter)))return;
            found.Add(new(name,command,parameter,gesture is {Length:>0}?gesture:keys?.Invoke(command,parameter)));
        }
        void Walk(object node)
        {
            if(node is ButtonBase button)Add(NameOf(button),button.Command,button.CommandParameter,ShortcutHint.GetGesture(button));
            else if(node is MenuItem item)Add(item.Header as string,item.Command,item.CommandParameter,item.InputGestureText);
            if(node is FrameworkElement {ContextMenu:{} menu} owner)
            {
                // A menu that has not been opened yet has no target, and gets its data through it: its commands are not bound before.
                if(menu.PlacementTarget is null)menu.PlacementTarget=owner;
                Walk(menu);
            }
            if(node is DependencyObject element)foreach(var child in LogicalTreeHelper.GetChildren(element))Walk(child);
        }
        foreach(var root in roots)Walk(root);
        return found.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
    /// <summary>The automation name first: a ribbon button whose tooltip explains how it works names itself there (it is the tooltip otherwise).</summary>
    internal static string? NameOf(ButtonBase button)=>
        System.Windows.Automation.AutomationProperties.GetName(button) is {Length:>0} automation?automation:button.ToolTip as string??button.Content as string;

    /// <summary>A row of the list: the command's name, and its keys at the right.</summary>
    internal static DataTemplate RowTemplate()
    {
        var row=new FrameworkElementFactory(typeof(DockPanel));
        var keys=new FrameworkElementFactory(typeof(TextBlock));
        keys.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.Gesture)));
        keys.SetValue(DockPanel.DockProperty,Dock.Right);keys.SetValue(UIElement.OpacityProperty,0.6);keys.SetValue(FrameworkElement.MarginProperty,new Thickness(24,0,0,0));
        var name=new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.Name)));
        row.AppendChild(keys);row.AppendChild(name);
        var template=new DataTemplate(typeof(PaletteCommand)){VisualTree=row};template.Seal();
        return template;
    }

    /// <summary>The window of the search that is open, for the tests; null when none is.</summary>
    internal static Window? Open {get;private set;}

    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="source"/>.</summary>
    public static void Show(Window owner,DependencyObject source,string title)=>Show(owner,[source],title,null);

    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="sources"/>.</summary>
    public static void Show(Window owner,IEnumerable<DependencyObject> sources,string title,Func<ICommand,object?,string?>? keys)
    {
        // The key that opens it, pressed again while it is open, does not open a second one.
        if(Open is not null)return;
        var all=Collect(sources,keys);
        var query=new TextBox{Margin=new(8),MinWidth=420,FontSize=14};
        var list=new ListBox{Margin=new(8,0,8,8),MaxHeight=360,MinHeight=120,ItemTemplate=RowTemplate(),HorizontalContentAlignment=HorizontalAlignment.Stretch};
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
        // Esc closes it, and so does the key that opened it.
        window.PreviewKeyDown+=(_,e)=>{if(e.Key is Key.Escape or Key.F3){window.Close();e.Handled=true;}};
        window.Loaded+=(_,_)=>{query.Focus();Filter();};
        window.Closed+=(_,_)=>Open=null;
        Open=window;
        try{window.ShowDialog();}finally{Open=null;}
    }
}
