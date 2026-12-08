using System.Windows.Input;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;

namespace Cadoryx.Ava.Controls;

/// <summary>A command the palette can run: a button's or a menu item's command, parameter and visible name, and its keys if it has any.</summary>
public sealed record PaletteCommand(string Name,ICommand Command,object? Parameter,string? Gesture=null)
{
    /// <summary>Whether the command can run now (G5, 2026-12-09: the palette listed only those; now it lists every command, these first).</summary>
    public bool IsAvailable {get;init;}=true;
    /// <summary>"not available now" beside a command that cannot run now, and nothing beside one that can.</summary>
    public string Availability=>IsAvailable?"":Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("CommandNotAvailableNow",Cadoryx.Lang.Strings.Strings.Culture)??"not available now";
    public override string ToString()=>Name;
}

/// <summary>
/// Ctrl+Shift+P or F3: type part of a command's name and press Enter (Cadoryx.wpf/Controls/CommandPalette.cs). Lists the commands of the
/// ribbon (every tab, not only the open one), of its buttons' menus and of the window's menu, each with its keys; those that cannot run now
/// are listed after the others, dimmed (G5, 2026-12-09: they were left out).
/// </summary>
public static class CommandPalette
{
    /// <summary>Every word of <paramref name="query"/> occurs in <paramref name="name"/>, ignoring case.</summary>
    public static bool Matches(string name,string query)=>
        query.Split(' ',StringSplitOptions.RemoveEmptyEntries).All(word=>name.Contains(word,StringComparison.CurrentCultureIgnoreCase));
    /// <summary>
    /// The named buttons and menu items with a command under <paramref name="roots"/>: through the logical tree, so closed tabs count, and
    /// into the menus that buttons open. A command found twice is listed once, under the name met first.
    /// </summary>
    public static IReadOnlyList<PaletteCommand> Collect(IEnumerable<Control> roots,Func<ICommand,object?,string?>? keys)
    {
        var found=new List<PaletteCommand>();var seen=new HashSet<(ICommand,object?)>();
        void Add(string? name,ICommand? command,object? parameter,string? gesture)
        {
            if(command is null||name is not {Length:>0}||!seen.Add((command,parameter)))return;
            found.Add(new(name,command,parameter,gesture is {Length:>0}?gesture:keys?.Invoke(command,parameter)));
        }
        void Walk(ILogical node)
        {
            if(node is Button button)Add(NameOf(button),button.Command,button.CommandParameter,ShortcutHint.GetGesture(button));
            else if(node is MenuItem item)Add(item.Header as string,item.Command,item.CommandParameter,Shell.MenuGesture.Shown(item));
            if(node is Control {ContextMenu:{} menu})foreach(var entry in menu.Items.OfType<ILogical>())Walk(entry);
            if(node is Button {Flyout:MenuFlyout flyout})foreach(var entry in flyout.Items.OfType<ILogical>())Walk(entry);
            foreach(var child in node.LogicalChildren)Walk(child);
        }
        foreach(var root in roots)Walk(root);
        return [..found.OrderBy(c=>c.Name,StringComparer.CurrentCultureIgnoreCase)];
    }
    /// <summary>The automation name first: a ribbon button whose tooltip explains how it works names itself there.</summary>
    internal static string? NameOf(Button button)=>
        AutomationProperties.GetName(button) is {Length:>0} automation?automation:ToolTip.GetTip(button) as string??button.Content as string;
    /// <summary>The window of the search that is open, for the tests; null when none is.</summary>
    internal static Window? Open {get;private set;}
    /// <summary>Opens the palette over <paramref name="owner"/> with the commands found under <paramref name="sources"/>.</summary>
    /// <remarks><paramref name="ran"/> is told of each command the palette runs (the window remembers a tool for Space to repeat).</remarks>
    public static void Show(Window owner,IEnumerable<Control> sources,string title,Func<ICommand,object?,string?>? keys,Action<PaletteCommand>? ran=null)
    {
        // The key that opens it, pressed again while it is open, does not open a second one.
        if(Open is not null)return;
        var all=Collect(sources,keys);
        var query=new TextBox{Margin=new(8),MinWidth=420,FontSize=14};
        AutomationProperties.SetAutomationId(query,"CommandPaletteQuery");
        var list=new ListBox{Margin=new(8,0,8,8),MaxHeight=360,MinHeight=120,
            ItemTemplate=new FuncDataTemplate<PaletteCommand>((command,_)=>
            {
                var row=new DockPanel{Opacity=command?.IsAvailable==false?0.5:1};
                var gesture=new TextBlock{Text=command?.Gesture,Opacity=0.6,Margin=new(24,0,0,0)};DockPanel.SetDock(gesture,Dock.Right);
                var availability=new TextBlock{Text=command?.Availability,FontStyle=Avalonia.Media.FontStyle.Italic,Margin=new(24,0,0,0)};DockPanel.SetDock(availability,Dock.Right);
                row.Children.Add(gesture);row.Children.Add(availability);row.Children.Add(new TextBlock{Text=command?.Name});
                return row;
            })};
        AutomationProperties.SetAutomationId(list,"CommandPaletteList");
        var hint=new TextBlock{Margin=new(8,0,8,8),TextWrapping=Avalonia.Media.TextWrapping.Wrap,MaxWidth=420,Opacity=0.8,IsVisible=false};
        AutomationProperties.SetAutomationId(hint,"CommandPaletteHint");
        var panel=new DockPanel();DockPanel.SetDock(query,Dock.Top);DockPanel.SetDock(hint,Dock.Bottom);panel.Children.Add(query);panel.Children.Add(hint);panel.Children.Add(list);
        var window=new Window{Title=title,CanResize=false,SizeToContent=SizeToContent.WidthAndHeight,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Content=panel};
        void Filter()
        {
            hint.IsVisible=false;
            list.ItemsSource=all.Where(c=>Matches(c.Name,query.Text??"")).Select(c=>c with{IsAvailable=c.Command.CanExecute(c.Parameter)})
                .OrderByDescending(c=>c.IsAvailable).ToArray();
            list.SelectedIndex=list.ItemCount>0?0:-1;
        }
        void Run()
        {
            if(list.SelectedItem is not PaletteCommand command)return;
            // One that cannot run now says so and the palette stays open.
            if(!command.Command.CanExecute(command.Parameter))
            {
                hint.Text=string.Format(Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("CommandNotAvailableNowFormat",Cadoryx.Lang.Strings.Strings.Culture)??"\"{0}\" cannot run now: it needs an open document, a selection or another state first.",command.Name);
                hint.IsVisible=true;return;
            }
            window.Close();
            command.Command.Execute(command.Parameter);ran?.Invoke(command);
        }
        query.TextChanged+=(_,_)=>Filter();
        query.AddHandler(InputElement.KeyDownEvent,(_,e)=>
        {
            if(e.Key==Key.Down&&list.ItemCount>0){list.SelectedIndex=Math.Min(list.ItemCount-1,list.SelectedIndex+1);e.Handled=true;}
            else if(e.Key==Key.Up&&list.ItemCount>0){list.SelectedIndex=Math.Max(0,list.SelectedIndex-1);e.Handled=true;}
            else if(e.Key==Key.Enter){Run();e.Handled=true;}
        },RoutingStrategies.Tunnel);
        list.DoubleTapped+=(_,_)=>Run();
        // Esc closes it, and so does the key that opened it.
        window.AddHandler(InputElement.KeyDownEvent,(_,e)=>{if(e.Key is Key.Escape or Key.F3){window.Close();e.Handled=true;}},RoutingStrategies.Tunnel);
        window.Opened+=(_,_)=>{query.Focus();Filter();};
        window.Closed+=(_,_)=>Open=null;
        Open=window;
        _=window.ShowDialog(owner);
    }
}

/// <summary>
/// Shows a control's keyboard shortcut after its tooltip text ("Undo  (Ctrl+Z)"), as ribbon tooltips do elsewhere. The localized tooltip
/// binding is left alone: the opened tooltip's text gains the shortcut for as long as it shows.
/// </summary>
public static class ShortcutHint
{
    public static readonly AttachedProperty<string?> GestureProperty=AvaloniaProperty.RegisterAttached<Control,string?>("Gesture",typeof(ShortcutHint));
    public static string? GetGesture(Control element)=>element.GetValue(GestureProperty);
    public static void SetGesture(Control element,string? value)=>element.SetValue(GestureProperty,value);
    static ShortcutHint()
    {
        ToolTip.ToolTipOpeningEvent.AddClassHandler<Control>((control,_)=>
        {
            if(GetGesture(control) is {Length:>0} gesture&&ToolTip.GetTip(control) is string tip&&!tip.EndsWith(")",StringComparison.Ordinal))
                control.SetCurrentValue(ToolTip.TipProperty,Format(tip,gesture));
        });
    }
    internal static string Format(string tip,string gesture)=>tip+"  ("+gesture+")";
    /// <summary>
    /// The menu gesture of a shortcut's text ("Ctrl+`"), made from the key table rather than parsed by Avalonia, which does not know every
    /// key name of the shortcuts (the key below Esc); null when there are no keys.
    /// </summary>
    internal static KeyGesture? Gesture(string? text)=>
        ShortcutText.TryParse(text,out var keys)&&WindowShortcutBindings.TryKey(keys.Key,out var key)?new KeyGesture(key,WindowShortcutBindings.Modifiers(keys)):null;
    /// <summary>
    /// Writes the keys into what shows them: the tooltip's hint of every button and the gesture of every menu item under
    /// <paramref name="roots"/> whose command is one of the table's. A command without keys shows none. Controls of other commands are left.
    /// </summary>
    public static void ShowKeys(IEnumerable<Control> roots,IReadOnlyList<(WindowShortcut Shortcut,ShortcutKeys Keys)> bound)
    {
        if(roots.FirstOrDefault()?.DataContext is not MainWindowViewModel main)return;
        var table=WindowShortcuts.All.Select(s=>(s,Command:WindowShortcutBindings.Commands.TryGetValue(s.Command,out var get)?get(main):null)).ToArray();
        string? Keys(WindowShortcut shortcut)=>bound.Where(b=>b.Shortcut.Command==shortcut.Command&&Equals(b.Shortcut.Parameter,shortcut.Parameter)).Select(b=>b.Keys.ToString()).FirstOrDefault();
        WindowShortcut? Of(ICommand? command,object? parameter)=>command is null?null:
            table.FirstOrDefault(t=>ReferenceEquals(t.Command,command)&&Equals(t.s.Parameter,parameter as string)).s;
        void Walk(ILogical node)
        {
            if(node is Button button)
            {
                if(Of(button.Command,button.CommandParameter) is {} shortcut)SetGesture(button,Keys(shortcut));
                else if(AutomationProperties.GetAutomationId(button)=="SearchCommandsButton")
                    SetGesture(button,bound.Where(b=>b.Shortcut.Command=="SearchCommands").Select(b=>b.Keys.ToString()).FirstOrDefault());
            }
            else if(node is MenuItem item&&Of(item.Command,item.CommandParameter) is {} menuShortcut)
                item.InputGesture=Gesture(Keys(menuShortcut));
            if(node is Control {ContextMenu:{} menu})foreach(var entry in menu.Items.OfType<ILogical>())Walk(entry);
            foreach(var child in node.LogicalChildren)Walk(child);
        }
        foreach(var root in roots)Walk(root);
    }
}
