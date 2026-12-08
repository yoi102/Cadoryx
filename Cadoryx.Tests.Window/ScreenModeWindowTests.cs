using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using AvalonDock.Controls;
using AvalonDock.Core;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05, the candidates left from the look at FreeCAD and Blender: the 3D view takes the whole window (FreeCAD's
/// "Fullscreen view" F11, Blender's Ctrl+Space), the window takes the whole screen (FreeCAD's Alt+F11), and F3 searches the
/// commands as in Blender. All three also from the 3D view, which has the keyboard most of the time.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheViewTakesTheWholeWindowAndThePanelsComeBackAsTheyWere()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var pane=Tree(window).OfType<ViewportPane>().First();
        var host=Tree(pane).OfType<OcctViewportHost>().First();
        var ribbon=Tree(window).OfType<MainRibbonView>().Single();
        var bar=Tree(window).OfType<MainStatusBarView>().Single();
        var layout=main.LayoutService;
        IDockable[] OpenPanels()=>[..layout.Anchorables.Where(layout.IsAnchorableOpen)];
        ToggleDockButton[] SideButtons()=>[..Tree(window).OfType<ToggleDockButton>().Where(b=>b.IsVisible)];
        string LayoutFile()=>Directory.GetFiles(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"toolbox-layout-2.json",SearchOption.AllDirectories).Single();

        // Two panels open on different sides, and the layout written as it stands.
        main.ShowCommandLineCommand.Execute(null);await HiddenDesktop.Settle(900);
        var open=OpenPanels();Assert.True(open.Length>=2,string.Join(", ",open.Select(p=>p.Title)));Assert.Contains(main.CommandLine,open);
        Assert.Equal(7,SideButtons().Length);
        var before=(Width:host.ActualWidth,Height:host.ActualHeight);
        window.Activate();await HiddenDesktop.Settle(700);
        string saved=File.ReadAllText(LayoutFile());

        // F11 in the 3D view: the ribbon, the panels and the strips of their buttons are put away; the status bar stays.
        pane.Shortcut(new(0x7A,0));await HiddenDesktop.Settle(400);
        Assert.True(main.IsViewMaximized);Assert.Equal(Strings.ViewMaximizedStatus,main.StatusText);
        Assert.False(ribbon.IsVisible);Assert.Empty(OpenPanels());Assert.Empty(SideButtons());Assert.True(bar.IsVisible);
        var grid=(FrameworkElement)bar.Parent;
        // The view is as wide as the window's content but for its own thin frame, and takes all of its height but the status bar and the row of document tabs.
        Assert.True(host.ActualWidth>=grid.ActualWidth-12,$"view {host.ActualWidth:0} of {grid.ActualWidth:0} px");
        Assert.True(host.ActualWidth>before.Width+100&&host.ActualHeight>before.Height+100,$"{before.Width:0}x{before.Height:0} -> {host.ActualWidth:0}x{host.ActualHeight:0}");
        Assert.True(host.ActualHeight>=grid.ActualHeight-bar.ActualHeight-48,$"view {host.ActualHeight:0} of {grid.ActualHeight:0} px");
        // The status bar's switch shows it (2026-12-06: the ribbon has no second one).
        Assert.True(((ToggleButton)bar.FindName("ViewMaximizedInput")).IsChecked);
        Assert.DoesNotContain(Logical(ribbon).OfType<CheckBox>(),c=>System.Windows.Automation.AutomationProperties.GetAutomationId(c)=="MaximizeViewToggle");
        // The layout that is kept is the one before: nothing is written while the panels are put away.
        await HiddenDesktop.Settle(900);
        Assert.Equal(saved,File.ReadAllText(LayoutFile()));

        // A command that needs a panel still gets it: a tool's values show.
        await main.StartToolCommand.ExecuteAsync("Box");await HiddenDesktop.Settle(300);
        Assert.Contains(main.Properties,OpenPanels());
        main.ActiveDocument!.CancelCommand.Execute(null);await HiddenDesktop.Settle(100);

        // Ctrl+Space, Blender's key for the same, brings everything back: the same panels, the same size of the view.
        pane.Shortcut(new(0x20,2));await HiddenDesktop.Settle(500);
        Assert.False(main.IsViewMaximized);Assert.Equal(Strings.ViewRestoredStatus,main.StatusText);
        Assert.True(ribbon.IsVisible);Assert.Equal(7,SideButtons().Length);
        Assert.Equal(open.Append(main.Properties).Distinct().Select(p=>p.Title).Order(),OpenPanels().Select(p=>p.Title).Order());
        Assert.InRange(host.ActualWidth,before.Width-2,before.Width+2);Assert.InRange(host.ActualHeight,before.Height-2,before.Height+2);
        Assert.False(((ToggleButton)bar.FindName("ViewMaximizedInput")).IsChecked);

        // The status bar's button does the same as the key, both ways.
        var toggle=(ToggleButton)bar.FindName("ViewMaximizedInput");
        toggle.Command.Execute(null);await HiddenDesktop.Settle(300);Assert.True(main.IsViewMaximized);Assert.False(ribbon.IsVisible);
        // Resetting the layout from the search of the commands, the ribbon being away: the panels come back first.
        main.ResetWindowLayoutCommand.Execute(null);await HiddenDesktop.Settle(500);
        Assert.False(main.IsViewMaximized);Assert.True(ribbon.IsVisible);Assert.Equal(7,SideButtons().Length);Assert.NotEmpty(OpenPanels());
    });

    private static IEnumerable<DependencyObject> Logical(DependencyObject root)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach(var below in Logical(child))yield return below;
        }
    }

    [ViewportFact]
    public Task TheWindowTakesTheWholeScreenAndGoesBackToWhatItWas()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var pane=Tree(window).OfType<ViewportPane>().First();
        var bar=Tree(window).OfType<MainStatusBarView>().Single();
        var before=(window.WindowState,window.ShowTitleBar,window.ShowCloseButton,window.ShowMinButton,window.ShowMaxRestoreButton,window.IgnoreTaskbarOnMaximize,window.ActualWidth,window.ActualHeight);
        Assert.Equal(WindowState.Normal,before.WindowState);Assert.True(before.ShowTitleBar);

        // Alt+F11 in the 3D view: maximized over the taskbar, no title bar and none of its buttons. The ribbon and the panels stay.
        pane.Shortcut(new(0x7A,4));await HiddenDesktop.Settle(500);
        Assert.True(main.IsFullScreen);Assert.Equal(Strings.FullScreenOnStatus,main.StatusText);
        Assert.Equal(WindowState.Maximized,window.WindowState);Assert.True(window.IgnoreTaskbarOnMaximize);
        Assert.False(window.ShowTitleBar);Assert.False(window.ShowCloseButton);Assert.False(window.ShowMinButton);Assert.False(window.ShowMaxRestoreButton);
        Assert.True(window.ActualWidth>=SystemParameters.PrimaryScreenWidth-1&&window.ActualHeight>=SystemParameters.PrimaryScreenHeight-1,
            $"{window.ActualWidth:0}x{window.ActualHeight:0} on a screen of {SystemParameters.PrimaryScreenWidth:0}x{SystemParameters.PrimaryScreenHeight:0}");
        Assert.True(Tree(window).OfType<MainRibbonView>().Single().IsVisible);Assert.False(main.IsViewMaximized);
        Assert.True(((ToggleButton)bar.FindName("FullScreenInput")).IsChecked);

        // Together with F11 nothing but the view, the document tabs and the status bar is on the screen; each goes back on its own.
        pane.Shortcut(new(0x7A,0));await HiddenDesktop.Settle(300);
        Assert.True(main.IsViewMaximized);Assert.True(main.IsFullScreen);Assert.False(Tree(window).OfType<MainRibbonView>().Single().IsVisible);
        pane.Shortcut(new(0x7A,4));await HiddenDesktop.Settle(500);
        Assert.False(main.IsFullScreen);Assert.Equal(Strings.FullScreenOffStatus,main.StatusText);Assert.True(main.IsViewMaximized);
        Assert.Equal((before.WindowState,before.ShowTitleBar,before.ShowCloseButton,before.ShowMinButton,before.ShowMaxRestoreButton,before.IgnoreTaskbarOnMaximize),
            (window.WindowState,window.ShowTitleBar,window.ShowCloseButton,window.ShowMinButton,window.ShowMaxRestoreButton,window.IgnoreTaskbarOnMaximize));
        Assert.InRange(window.ActualWidth,before.ActualWidth-1,before.ActualWidth+1);Assert.InRange(window.ActualHeight,before.ActualHeight-1,before.ActualHeight+1);
        pane.Shortcut(new(0x7A,0));await HiddenDesktop.Settle(300);Assert.False(main.IsViewMaximized);

        // From a maximized window: full screen and back leaves it maximized, with its title bar.
        window.WindowState=WindowState.Maximized;await HiddenDesktop.Settle(300);
        main.ToggleFullScreenCommand.Execute(null);await HiddenDesktop.Settle(400);
        Assert.Equal(WindowState.Maximized,window.WindowState);Assert.False(window.ShowTitleBar);
        main.ToggleFullScreenCommand.Execute(null);await HiddenDesktop.Settle(400);
        Assert.Equal(WindowState.Maximized,window.WindowState);Assert.True(window.ShowTitleBar);Assert.False(window.IgnoreTaskbarOnMaximize);
        window.WindowState=WindowState.Normal;await HiddenDesktop.Settle(200);
    });

    [ViewportFact]
    public Task F3SearchesTheCommandsOfTheRibbonItsMenusTheFileMenuAndTheStatusBar()=>InMainWindow(settings=>settings.General.CultureLcid=2052,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var pane=Tree(window).OfType<ViewportPane>().First();

        // The 3D view passes the three keys on to the window, and no other F key or combination of them.
        Assert.True(OcctViewportHost.IsWindowKey(0x72,0)&&OcctViewportHost.IsWindowKey(0x7A,0)&&OcctViewportHost.IsWindowKey(0x7A,4));
        Assert.False(OcctViewportHost.IsWindowKey(0x72,4)||OcctViewportHost.IsWindowKey(0x7A,2)||OcctViewportHost.IsWindowKey(0x7B,0)||OcctViewportHost.IsWindowKey(0x73,0));
        // What the search lists, without opening it: every command once, with the keys the window or the ribbon gives it.
        var commands=CommandPalette.Collect(window.SearchRoots,window.KeysOf);
        string? Keys(string name)=>Assert.Single(commands,c=>c.Name==name).Gesture;
        Assert.Equal(commands.Count,commands.Select(c=>(c.Command,c.Parameter)).Distinct().Count());
        // Of the File menu and of the status bar (2026-12-06: New and the two screen modes were on the ribbon as well), with their keys.
        Assert.Equal("Ctrl+N",Keys(Strings.New));Assert.Equal("F11",Keys(Strings.MaximizeView));Assert.Equal("Alt+F11",Keys(Strings.FullScreen));
        // Of a menu a ribbon button opens, which no button has (2026-12-05: they were not found before).
        Assert.Null(Keys(Strings.ShowShadows));Assert.Null(Keys(Strings.ShowGround));Assert.Contains(commands,c=>c.Name==Strings.LightingSunTop);
        Assert.Same(main.ToggleShadowsCommand,commands.Single(c=>c.Name==Strings.ShowShadows).Command);
        // Of the window's File menu, with the keys the window has for it; of the status bar.
        Assert.Contains(commands,c=>c.Name==Strings.ApplicationSettings&&ReferenceEquals(c.Command,main.OpenApplicationSettingsCommand));
        Assert.Contains(commands,c=>ReferenceEquals(c.Command,main.ToggleHoverHighlightCommand));
        // A command that only the window's keys name gets them from there.
        Assert.Equal("Ctrl+B",window.KeysOf(main.ZoomWindowCommand,null));Assert.Equal("Ctrl+1",window.KeysOf(main.SetViewCommand,"Front"));
        Assert.Null(window.KeysOf(main.ToggleShadowsCommand,null));
        // The search does not list itself.
        Assert.DoesNotContain(commands,c=>c.Name==Strings.SearchCommandsButton);

        // F3 in the 3D view opens it; typed text narrows the list, Enter runs the first command and closes it.
        bool before=main.ShowGround;string[] listed=[];string? title=null;bool closedByEnter=false,closedByKey=false;
        var pending=window.Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>
        {
            var search=CommandPalette.Open;if(search is null)return;
            title=search.Title;
            var query=Tree(search).OfType<TextBox>().Single();var list=Tree(search).OfType<ListBox>().Single();
            query.Text=Strings.ShowGround;
            listed=[..list.Items.OfType<PaletteCommand>().Select(c=>c.Name)];
            // A second F3 while it is open closes it, as Esc does; here Enter is pressed.
            query.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(query)!,0,System.Windows.Input.Key.Enter)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
            closedByEnter=CommandPalette.Open is null;
            if(CommandPalette.Open is {} still)still.Close();
        });
        pane.Shortcut(new(0x72,0));await HiddenDesktop.Settle(200);
        Assert.Null(CommandPalette.Open);Assert.Equal(Strings.ResourceManager.GetString("SearchCommands",Strings.Culture),title);Assert.True(closedByEnter);
        Assert.Equal(new[]{Strings.ShowGround},listed);
        Assert.Equal(!before,main.ShowGround);
        main.ToggleGroundCommand.Execute(null);

        // The ribbon's button opens the same search; F3 pressed in it closes it.
        bool opened=false;
        var pendingAgain=window.Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>
        {
            var search=CommandPalette.Open;if(search is null)return;
            opened=true;
            search.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(search)!,0,System.Windows.Input.Key.F3)
                {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
            closedByKey=CommandPalette.Open is null;
            if(CommandPalette.Open is {} still)still.Close();
        });
        var button=Logical(Tree(window).OfType<MainRibbonView>().Single()).OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetAutomationId(b)=="SearchCommandsButton");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await HiddenDesktop.Settle(200);
        Assert.True(opened);Assert.True(closedByKey);Assert.Null(CommandPalette.Open);

        // G5 (2026-12-09): every command is listed, those that cannot run now after the others; Enter on one of them says so and the search
        // stays open (before, they were left out).
        PaletteCommand[] every=[];bool keptOpen=false;string? hint=null;PaletteCommand? unavailable=null;
        var pendingThird=window.Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>
        {
            var search=CommandPalette.Open;if(search is null)return;
            var query=Tree(search).OfType<TextBox>().Single();var list=Tree(search).OfType<ListBox>().Single();
            query.Text="";every=[..list.Items.OfType<PaletteCommand>()];
            unavailable=every.FirstOrDefault(c=>!c.IsAvailable);
            if(unavailable is not null)
            {
                list.SelectedItem=unavailable;
                query.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(query)!,0,System.Windows.Input.Key.Enter)
                    {RoutedEvent=System.Windows.Input.Keyboard.PreviewKeyDownEvent});
                keptOpen=CommandPalette.Open is not null;
                hint=Tree(search).OfType<TextBlock>().Single(t=>System.Windows.Automation.AutomationProperties.GetAutomationId(t)=="CommandPaletteHint").Text;
            }
            if(CommandPalette.Open is {} still)still.Close();
        });
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await HiddenDesktop.Settle(200);
        Assert.Null(CommandPalette.Open);Assert.Equal(commands.Count,every.Length);
        Assert.NotNull(unavailable);Assert.All(every.SkipWhile(c=>c.IsAvailable),c=>Assert.False(c.IsAvailable));
        Assert.True(keptOpen);Assert.Equal(string.Format(Strings.CommandNotAvailableNowFormat,unavailable!.Name),hint);
        Assert.Equal(Strings.CommandNotAvailableNow,unavailable.Availability);
    });
}
