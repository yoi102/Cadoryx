using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Cadoryx.wpf.Controls;

/// <summary>A command the palette can run: a button's or a menu item's command, parameter and visible name, and its keys if it has any.</summary>
public sealed record PaletteCommand(string Name,ICommand Command,object? Parameter,string? Gesture=null)
{
    /// <summary>Whether the command can run now (G5, 2026-12-09: the palette listed only those; now it lists every command, these first).</summary>
    public bool IsAvailable {get;init;}=true;
    /// <summary>"not available now" beside a command that cannot run now, and nothing beside one that can.</summary>
    public string Availability=>IsAvailable?"":Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("CommandNotAvailableNow",Cadoryx.Lang.Strings.Strings.Culture)??"not available now";
    public double RowOpacity=>IsAvailable?1:0.5;
    public override string ToString()=>Name;
}

/// <summary>
/// Ctrl+Shift+P or F3: type part of a command's name and press Enter, as command search works in other applications.
/// Lists the commands of the ribbon (every tab, not only the open one), of its buttons' menus and of the window's menu,
/// each with its keys; those that cannot run now are listed after the others, dimmed (G5, 2026-12-09: they were left out).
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
        row.SetBinding(UIElement.OpacityProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.RowOpacity)));
        var keys=new FrameworkElementFactory(typeof(TextBlock));
        keys.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.Gesture)));
        keys.SetValue(DockPanel.DockProperty,Dock.Right);keys.SetValue(UIElement.OpacityProperty,0.6);keys.SetValue(FrameworkElement.MarginProperty,new Thickness(24,0,0,0));
        var name=new FrameworkElementFactory(typeof(TextBlock));
        name.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.Name)));
        var availability=new FrameworkElementFactory(typeof(TextBlock));
        availability.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(nameof(PaletteCommand.Availability)));
        availability.SetValue(DockPanel.DockProperty,Dock.Right);availability.SetValue(FrameworkElement.MarginProperty,new Thickness(24,0,0,0));availability.SetValue(TextBlock.FontStyleProperty,FontStyles.Italic);
        row.AppendChild(keys);row.AppendChild(availability);row.AppendChild(name);
        var template=new DataTemplate(typeof(PaletteCommand)){VisualTree=row};template.Seal();
        return template;
    }

    /// <summary>The window of the search that is open, for the tests; null when none is.</summary>
    internal static Window? Open {get;private set;}

    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="source"/>.</summary>
    public static void Show(Window owner,DependencyObject source,string title)=>Show(owner,[source],title,null);

    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="sources"/>.</summary>
    /// <remarks><paramref name="ran"/> is told of each command the palette runs (the window remembers a tool for Space to repeat).</remarks>
    public static void Show(Window owner,IEnumerable<DependencyObject> sources,string title,Func<ICommand,object?,string?>? keys,Action<PaletteCommand>? ran=null)
    {
        // The key that opens it, pressed again while it is open, does not open a second one.
        if(Open is not null)return;
        var all=Collect(sources,keys);
        var query=new TextBox{Margin=new(8),MinWidth=420,FontSize=14};
        var list=new ListBox{Margin=new(8,0,8,8),MaxHeight=360,MinHeight=120,ItemTemplate=RowTemplate(),HorizontalContentAlignment=HorizontalAlignment.Stretch};
        var hint=new TextBlock{Margin=new(8,0,8,8),TextWrapping=TextWrapping.Wrap,MaxWidth=420,Opacity=0.8,Visibility=Visibility.Collapsed};
        System.Windows.Automation.AutomationProperties.SetAutomationId(hint,"CommandPaletteHint");
        var window=new Window
        {
            Owner=owner,Title=title,WindowStyle=WindowStyle.ToolWindow,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.WidthAndHeight,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,
            Content=new DockPanel{Children={query,hint,list}},
        };
        DockPanel.SetDock(query,Dock.Top);
        DockPanel.SetDock(hint,Dock.Bottom);
        window.SetResourceReference(Control.BackgroundProperty,"MaterialDesign.Brush.Background");
        window.SetResourceReference(Control.ForegroundProperty,"MaterialDesign.Brush.Foreground");
        void Filter()
        {
            hint.Visibility=Visibility.Collapsed;
            list.ItemsSource=all.Where(c=>Matches(c.Name,query.Text)).Select(c=>c with{IsAvailable=c.Command.CanExecute(c.Parameter)})
                .OrderByDescending(c=>c.IsAvailable).ToArray();
            list.SelectedIndex=list.Items.Count>0?0:-1;
        }
        void Run()
        {
            if(list.SelectedItem is not PaletteCommand command)return;
            // One that cannot run now says so and the palette stays open.
            if(!command.Command.CanExecute(command.Parameter))
            {
                hint.Text=string.Format(Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("CommandNotAvailableNowFormat",Cadoryx.Lang.Strings.Strings.Culture)??"\"{0}\" cannot run now: it needs an open document, a selection or another state first.",command.Name);
                hint.Visibility=Visibility.Visible;return;
            }
            window.Close();
            command.Command.Execute(command.Parameter);ran?.Invoke(command);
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
