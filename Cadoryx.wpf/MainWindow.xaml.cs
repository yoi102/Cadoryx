using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using AvalonDock;
using AvalonDock.DependencyInjection;
using AvalonDock.Themes;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Events;
using Cadoryx.ViewModels.Services.Platform;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Cadoryx.wpf.Services.Application;
using CommunityToolkit.Mvvm.DependencyInjection;
using MessagePipe;

namespace Cadoryx.wpf;

public partial class MainWindow
{
    internal void CloseAfterSmoke(){_allowWindowClose=true;Close();}
    private readonly MainWindowViewModel _viewModel;
    private readonly ToolboxLayoutPersistenceService _toolboxLayoutPersistence;
    private readonly DispatcherTimer _toolboxLayoutSaveTimer;
    private readonly IDisposable _themeChangedSubscription;
    private bool _isExitConfirmationRunning;
    private bool _isToolboxLayoutPersistenceActive;
    private bool _allowWindowClose;

    public MainWindow(
        MainWindowViewModel viewModel,
        ISubscriber<ThemeChangedEvent> subscriber,
        IApplicationThemeService applicationThemeService,
        ToggleDockOptions dockOptions,
        ToolboxLayoutPersistenceService toolboxLayoutPersistence)
    {
        Controls.ShortcutHint.Register();
        Controls.EditorLock.Register();
        Controls.DockChromeText.Register();
        Controls.NumberBoxExpressions.Register();
        InitializeComponent();
        Controls.TextSafeKeyGesture.Apply(this);
        // The key bindings are made from the table of the shortcuts and the keys the user gave them (2026-12-05); the XAML lists the defaults.
        _viewModel = viewModel;
        _viewModel.PropertyChanged+=OnScreenModeChanged;
        ApplyShortcuts();
        _viewModel.InitializeWorkspaceTools();
        // Esc gives a mate that waits for its clicks up wherever the keyboard is: after a click on the ribbon's Mate the keyboard
        // is on that button, not in the 3D view, whose Esc ends it otherwise (review of 2026-12-06). So it ends Insert component, whose
        // choice is made in the Properties panel (2026-12-09).
        PreviewKeyDown+=(_,e)=>
        {
            // Plane, Axis and Point (2026-12-09): Enter makes the datum and Esc ends the tool wherever the keyboard is, but in an open list.
            if(e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape&&System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None&&
               _viewModel.ActiveDocument is {IsDatumToolActive:true} datums&&System.Windows.Input.Keyboard.FocusedElement is not (System.Windows.Controls.ComboBox or System.Windows.Controls.ComboBoxItem)&&
               datums.DatumTool.IsActive)
            {
                if(e.Key==System.Windows.Input.Key.Escape){datums.DatumTool.HandleKey(false);e.Handled=true;return;}
                // Enter: once a number box under the keyboard has taken what was typed, which it does on this Enter.
                Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>datums.DatumTool.HandleKey(true));
                if(System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.TextBox)e.Handled=true;
                return;
            }
            // Convert to Sheet Metal (2026-12-10): Enter converts and Esc ends the tool wherever the keyboard is, but in an open list, as for the datums.
            if(e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape&&System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None&&
               _viewModel.ActiveDocument is {IsSheetMetalConversionActive:true} converting&&System.Windows.Input.Keyboard.FocusedElement is not (System.Windows.Controls.ComboBox or System.Windows.Controls.ComboBoxItem)&&
               converting.SheetMetalConversionTool.IsActive)
            {
                if(e.Key==System.Windows.Input.Key.Escape){converting.SheetMetalConversionTool.HandleKey(false);e.Handled=true;return;}
                Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>converting.SheetMetalConversionTool.HandleKey(true));
                if(System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.TextBox)e.Handled=true;
                return;
            }
            // Sketched bend (2026-12-10): Enter bends and Esc ends the tool in the same way.
            if(e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape&&System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None&&
               _viewModel.ActiveDocument is {IsSketchedBendActive:true} bends&&System.Windows.Input.Keyboard.FocusedElement is not (System.Windows.Controls.ComboBox or System.Windows.Controls.ComboBoxItem)&&
               bends.SketchedBend.IsActive)
            {
                if(e.Key==System.Windows.Input.Key.Escape){bends.SketchedBend.HandleKey(false);e.Handled=true;return;}
                Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>bends.SketchedBend.HandleKey(true));
                if(System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.TextBox)e.Handled=true;
                return;
            }
            // Edge flange (2026-12-10): Enter makes the flanges, Esc ends the tool, as for the datums.
            if(e.Key is System.Windows.Input.Key.Enter or System.Windows.Input.Key.Escape&&System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.None&&
               _viewModel.ActiveDocument is {IsEdgeFlangeToolActive:true} flanges&&System.Windows.Input.Keyboard.FocusedElement is not (System.Windows.Controls.ComboBox or System.Windows.Controls.ComboBoxItem)&&
               flanges.EdgeFlangeTool.IsActive)
            {
                if(e.Key==System.Windows.Input.Key.Escape){flanges.EdgeFlangeTool.HandleKey(false);e.Handled=true;return;}
                Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>flanges.EdgeFlangeTool.HandleKey(true));
                if(System.Windows.Input.Keyboard.FocusedElement is not System.Windows.Controls.TextBox)e.Handled=true;
                return;
            }
            if(e.Key!=System.Windows.Input.Key.Escape||System.Windows.Input.Keyboard.Modifiers!=System.Windows.Input.ModifierKeys.None||_viewModel.ActiveDocument is not {} document)return;
            if(document.IsInsertingComponent){document.ComponentInsertion.Stop();e.Handled=true;}
            else if(document.AssemblyConstraints.IsPickPending){document.AssemblyConstraints.CancelPick();e.Handled=true;}
        };
        _viewModel.TechnicalDrawingRequested+=OnTechnicalDrawingRequested;
        _viewModel.CustomPropertiesRequested+=(_,request)=>Cadoryx.wpf.Views.CustomPropertiesWindow.Show(this,request);
        _viewModel.WindowLayoutResetRequested+=OnWindowLayoutResetRequested;
        // After the panels have taken the new language, the side buttons take their new names.
        _viewModel.PropertyChanged+=(_,e)=>{if(e.PropertyName==nameof(MainWindowViewModel.CurrentCultureLCID))
            Dispatcher.BeginInvoke(DispatcherPriority.Background,()=>Controls.DockChromeText.RefreshSideButtons(dockManager));};
        _toolboxLayoutPersistence = toolboxLayoutPersistence;
        DataContext = _viewModel;

        _toolboxLayoutSaveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _toolboxLayoutSaveTimer.Tick += OnToolboxLayoutSaveTimerTick;
        _viewModel.LayoutService.AnchorableStateChanged += OnAnchorableStateChanged;
        dockManager.LayoutChanged += OnDockLayoutChanged;
        dockManager.ContentDocked += OnDockLayoutChanged;
        dockManager.ContentFloated += OnDockLayoutChanged;
        dockManager.ActiveContentChanged+=OnActiveContentChanged;
        dockManager.DocumentClosing+=OnDocumentClosing;

        dockManager.ButtonSize = dockOptions.ButtonSize;
        dockManager.DefaultDockWidth = dockOptions.DefaultDockWidth;
        dockManager.DefaultDockHeight = dockOptions.DefaultDockHeight;
        dockManager.ShowHeaderMinimizeButton = dockOptions.ShowHeaderMinimizeButton;
        dockManager.ShowHeaderOptionsButton = dockOptions.ShowHeaderOptionsButton;

        if (Enum.TryParse<DockLayoutPriority>(dockOptions.LayoutPriority, out var priority))
            dockManager.LayoutPriority = priority;

        _themeChangedSubscription = subscriber.Subscribe(OnThemeChanged);
        Loaded += (_, _) => OnWindowLoaded(applicationThemeService);
        Deactivated += OnWindowDeactivated;
        Closing += OnWindowClosing;
        Closed += OnWindowClosed;
    }

    private readonly Dictionary<Guid,Cadoryx.wpf.Views.TechnicalDrawingWindow> drawingWindows=[];
    private void OnTechnicalDrawingRequested(object? sender,CadDocumentViewModel document)
    {
        if(drawingWindows.TryGetValue(document.Session.SessionId,out var existing))
        {existing.Activate();return;}
        var window=new Cadoryx.wpf.Views.TechnicalDrawingWindow(document){Owner=this};
        drawingWindows.Add(document.Session.SessionId,window);
        window.Closed+=(_,_)=>drawingWindows.Remove(document.Session.SessionId);
        window.Show();
    }

    private void OnThemeChanged(ThemeChangedEvent message)
    {
        dockManager.Theme = message.IsDark
            ? new ArcDarkTheme()
            : new ArcLightTheme();
    }

    private void OnWindowLoaded(IApplicationThemeService applicationThemeService)
    {
        if (!applicationThemeService.IsDarkTheme)
            dockManager.Theme = new ArcLightTheme();

        if (!_toolboxLayoutPersistence.Restore(
            dockManager,
            _viewModel.LayoutService.Anchorables))
            // A first start (no saved layout) gets the sizes the layout reset gives: the model tree taller than the properties.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => ToolboxLayoutDefaults.ApplyDefaultSizes(dockManager));
        _isToolboxLayoutPersistenceActive = true;
        // The program opens on its start page (2026-12-04); with that turned off, or in a diagnostic run, on an empty document as before.
        if(_viewModel.Documents.Count==0&&(OpensWithDocument||!_viewModel.ShowStartPage))_viewModel.NewCommand.Execute(null);
    }
    /// <summary>Set before the window is shown: it opens with an empty document whatever the start page's setting is.</summary>
    internal bool OpensWithDocument {get;set;}

    private void OnAnchorableStateChanged(object? sender, EventArgs e)
    {
        ScheduleToolboxLayoutSave();
        // After the dock has finished opening or closing the panel (a panel opened from code raises this before the dock
        // moves it), and before the window is drawn again.
        if (_isSidesFullHeightPending || dockManager.LayoutPriority != DockLayoutPriority.SidesFullHeight) return;
        _isSidesFullHeightPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            _isSidesFullHeightPending = false;
            ToolboxLayoutDefaults.EnsureSidesFullHeight(dockManager.Layout);
        });
    }
    private bool _isSidesFullHeightPending;

    private void OnWindowLayoutResetRequested(object? sender, EventArgs e)
    {
        // The default layout is that of the panels in view: they come back first.
        if (_viewModel.IsViewMaximized) _viewModel.ToggleViewMaximizedCommand.Execute(null);
        ToolboxLayoutDefaults.Reset(dockManager, _viewModel.LayoutService.Anchorables);
        ScheduleToolboxLayoutSave();
    }

    private void OnDockLayoutChanged(object? sender, EventArgs e)
        => ScheduleToolboxLayoutSave();

    private void OnToolboxLayoutSaveTimerTick(object? sender, EventArgs e)
    {
        _toolboxLayoutSaveTimer.Stop();
        PersistToolboxLayout();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_isToolboxLayoutPersistenceActive && !_allowWindowClose)
            PersistToolboxLayout();
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        if (_allowWindowClose)
            return;

        e.Cancel = true;
        _toolboxLayoutSaveTimer.Stop();
        PersistToolboxLayout();

        if (_viewModel.IsBusy || _isExitConfirmationRunning)
            return;

        _isExitConfirmationRunning = true;
        HandleExitConfirmationAsync();
    }

    private async void HandleExitConfirmationAsync()
    {
        try
        {
            if(!await _viewModel.CloseAllAsync(askAboutUnkeptWork:true))return;
            await ((App)System.Windows.Application.Current).StopRecoveryAsync();

            _allowWindowClose = true;
            Closing -= OnWindowClosing;
            Close();
        }
        catch(Exception ex){_viewModel.Report(ex);}
        finally
        {
            _isExitConfirmationRunning = false;
        }
    }

    private void PersistToolboxLayout()
    {
        // While the 3D view has the whole window the panels are only put away: the layout that is kept is the one before.
        if (IsLoaded && _beforeViewMaximized is null)
            _toolboxLayoutPersistence.Save(dockManager, _viewModel.LayoutService.Anchorables);
    }

    // The panels that were open and the strips of the side buttons, kept while the 3D view has the whole window.
    private (AvalonDock.Core.IDockable[] Open, FrameworkElement[] Strips)? _beforeViewMaximized;

    /// <summary>
    /// Gives the 3D view the whole window (2026-12-05; FreeCAD's "Fullscreen view", Blender's "Toggle Maximize Area"): the ribbon,
    /// the open side panels and the strips of their buttons are put away, and come back as they were. The status bar stays.
    /// A panel that a command opens meanwhile (the values of a tool, the command line) is shown, and stays open afterwards.
    /// </summary>
    private void ApplyViewMaximized(bool maximized)
    {
        if (maximized == (_beforeViewMaximized is not null)) return;
        var layout = _viewModel.LayoutService;
        if (maximized)
        {
            // The layout as it is now is the one that is kept: a change of the last moments may not have been written yet.
            _toolboxLayoutSaveTimer.Stop();
            if (_isToolboxLayoutPersistenceActive && !_allowWindowClose) PersistToolboxLayout();
            var open = layout.Anchorables.Where(panel => AvalonDock.Core.DockLayoutServiceExtensions.IsAnchorableOpen(layout, panel)).ToArray();
            var strips = Controls.DockChromeText.SideStrips(dockManager);
            _beforeViewMaximized = (open, strips);
            foreach (var panel in open) AvalonDock.Core.DockLayoutServiceExtensions.HideAnchorable(layout, panel);
            foreach (var strip in strips) strip.Visibility = Visibility.Collapsed;
            Ribbon.Visibility = Visibility.Collapsed;
        }
        else
        {
            var (open, strips) = _beforeViewMaximized!.Value;
            Ribbon.Visibility = Visibility.Visible;
            foreach (var strip in strips) strip.Visibility = Visibility.Visible;
            foreach (var panel in open) AvalonDock.Core.DockLayoutServiceExtensions.ShowAnchorable(layout, panel);
            _beforeViewMaximized = null;
        }
    }

    // What the window was before it took the whole screen.
    private (WindowState State, bool TitleBar, bool Close, bool Min, bool Max, bool IgnoreTaskbar)? _beforeFullScreen;

    /// <summary>The window covers the screen, taskbar included, without its title bar (FreeCAD's "Fullscreen"), and goes back to what it was.</summary>
    private void ApplyFullScreen(bool fullScreen)
    {
        if (fullScreen == (_beforeFullScreen is not null)) return;
        if (fullScreen)
        {
            _beforeFullScreen = (WindowState, ShowTitleBar, ShowCloseButton, ShowMinButton, ShowMaxRestoreButton, IgnoreTaskbarOnMaximize);
            // A window that is maximized already keeps the work area's size: it is restored first, then maximized over the taskbar.
            WindowState = WindowState.Normal;
            ShowTitleBar = false; ShowCloseButton = false; ShowMinButton = false; ShowMaxRestoreButton = false;
            IgnoreTaskbarOnMaximize = true;
            WindowState = WindowState.Maximized;
        }
        else
        {
            var before = _beforeFullScreen!.Value;
            _beforeFullScreen = null;
            WindowState = WindowState.Normal;
            ShowTitleBar = before.TitleBar; ShowCloseButton = before.Close; ShowMinButton = before.Min; ShowMaxRestoreButton = before.Max;
            IgnoreTaskbarOnMaximize = before.IgnoreTaskbar;
            WindowState = before.State;
        }
    }

    private void OnScreenModeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainWindowViewModel.IsViewMaximized)) ApplyViewMaximized(_viewModel.IsViewMaximized);
        // The settings were applied: the shortcuts may be others now.
        else if (e.PropertyName == nameof(MainWindowViewModel.ApplicationSettings)) ApplyShortcuts();
        else if (e.PropertyName == nameof(MainWindowViewModel.IsFullScreen)) ApplyFullScreen(_viewModel.IsFullScreen);
    }

    /// <summary>
    /// Opens the search of the commands (Ctrl+Shift+P, and F3 as in Blender): those of the ribbon and of its buttons' menus, of the
    /// window's File menu and of the status bar, each with its keys.
    /// </summary>
    internal void SearchCommands() =>
        Controls.CommandPalette.Show(this, SearchRoots, Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("SearchCommands", Cadoryx.Lang.Strings.Strings.Culture) ?? "Search commands", KeysOf, RememberFromPalette);
    /// <summary>A tool or editor run from the command search is repeated by Space or Enter in the view, as one started from the ribbon (G5, 2026-12-09).</summary>
    private void RememberFromPalette(Controls.PaletteCommand command)
    {
        foreach (var name in Views.MainRibbonView.RepeatableCommands)
            if (typeof(MainWindowViewModel).GetProperty(name)?.GetValue(_viewModel) is System.Windows.Input.ICommand repeatable && ReferenceEquals(repeatable, command.Command))
            { _viewModel.RememberCommand(command.Command, command.Parameter, command.Name); return; }
    }
    internal IEnumerable<DependencyObject> SearchRoots => LeftWindowCommands is { } menu ? [Ribbon, menu, MainStatusBar] : [Ribbon, MainStatusBar];


    private System.Windows.Input.ICommand? _searchCommand;
    /// <summary>
    /// Binds the window's keys from the table of its shortcuts and the user's choices (at start, and whenever the settings are
    /// applied), tells the 3D views which keys to pass on, and writes the keys into the tooltips and the File menu.
    /// </summary>
    internal void ApplyShortcuts()
    {
        _searchCommand ??= new CommunityToolkit.Mvvm.Input.RelayCommand(SearchCommands);
        var bound = Controls.WindowShortcutBindings.Apply(this, _viewModel, _viewModel.ApplicationSettings.Shortcuts, _searchCommand);
        Controls.OcctViewportHost.WindowKeys = [.. InputBindings.OfType<System.Windows.Input.KeyBinding>().Where(Controls.WindowShortcutBindings.IsFromTable).Select(binding =>
            (System.Windows.Input.KeyInterop.VirtualKeyFromKey(binding.Key),
             ((binding.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0 ? 1 : 0) | ((binding.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0 ? 2 : 0) |
             ((binding.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0 ? 4 : 0)))];
        Controls.WindowShortcutBindings.ShowKeys(SearchRoots, bound);
    }
    /// <summary>The window's keys for a command, as "Ctrl+B"; null when it has none.</summary>
    internal string? KeysOf(System.Windows.Input.ICommand command, object? parameter) =>
        InputBindings.OfType<System.Windows.Input.KeyBinding>().FirstOrDefault(binding => ReferenceEquals(binding.Command, command) && Equals(binding.CommandParameter, parameter))
            is { Gesture: System.Windows.Input.KeyGesture gesture } ? gesture.GetDisplayStringForCulture(System.Globalization.CultureInfo.InvariantCulture) : null;

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _allowWindowClose = true;
        _isToolboxLayoutPersistenceActive = false;
        _toolboxLayoutSaveTimer.Stop();
        _toolboxLayoutSaveTimer.Tick -= OnToolboxLayoutSaveTimerTick;
        _viewModel.LayoutService.AnchorableStateChanged -= OnAnchorableStateChanged;
        _viewModel.WindowLayoutResetRequested -= OnWindowLayoutResetRequested;
        dockManager.LayoutChanged -= OnDockLayoutChanged;
        dockManager.ContentDocked -= OnDockLayoutChanged;
        dockManager.ContentFloated -= OnDockLayoutChanged;
        dockManager.ActiveContentChanged-=OnActiveContentChanged;
        dockManager.DocumentClosing-=OnDocumentClosing;
        Deactivated -= OnWindowDeactivated;
        Closing -= OnWindowClosing;
        Closed -= OnWindowClosed;
        _themeChangedSubscription.Dispose();
    }

    private void ScheduleToolboxLayoutSave()
    {
        if (!_isToolboxLayoutPersistenceActive || _allowWindowClose)
            return;

        _toolboxLayoutSaveTimer.Stop();
        _toolboxLayoutSaveTimer.Start();
    }

    private void IconClicked(object sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("https://github.com/yoi102/Cadoryx")
        {
            UseShellExecute = true
        });
    }
    private void OnRecentFileClick(object sender,RoutedEventArgs e)
    {
        if((e.OriginalSource as FrameworkElement)?.DataContext is RecentFile file&&_viewModel.OpenRecentCommand.CanExecute(file))
            _viewModel.OpenRecentCommand.Execute(file);
    }
    // Dropping supported files on the window opens them, as in other desktop CAD applications.
    private static string[] DroppedFiles(DragEventArgs e)=>
        e.Data.GetDataPresent(DataFormats.FileDrop)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths?paths:[];
    private void OnFileDragOver(object sender,DragEventArgs e)
    {
        var paths=DroppedFiles(e);
        if(paths.Length==0)return;
        e.Effects=paths.Any(MainWindowViewModel.CanOpenExtension)?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    private async void OnFileDrop(object sender,DragEventArgs e)
    {
        var paths=DroppedFiles(e);
        if(paths.Length==0)return;
        e.Handled=true;
        Activate();
        await _viewModel.OpenDroppedAsync(paths);
    }
    private void OnDialogOpened(object? sender,MaterialDesignThemes.Wpf.DialogOpenedEventArgs e)
        =>Controls.OcctViewportHost.SuspendAll(true);
    private void OnDialogClosed(object? sender,MaterialDesignThemes.Wpf.DialogClosedEventArgs e)
        =>Controls.OcctViewportHost.SuspendAll(false);
    private void OnActiveContentChanged(object? sender,EventArgs e)
    {
        // While an editor is open the document it works on stays in front; a click on another tab is refused and undone.
        if(dockManager.ActiveContent is CadDocumentViewModel doc&&!_viewModel.ActivateDocument(doc))
            Dispatcher.BeginInvoke(DispatcherPriority.Input,()=>{if(_viewModel.ActiveDocument is {} kept)dockManager.ActiveContent=kept;});
    }
    private void OnDocumentClosing(object? sender,DocumentClosingEventArgs e)
    {
        if(e.Document.Content is not CadDocumentViewModel doc)return;
        e.Cancel=true;Dispatcher.BeginInvoke(()=>doc.OnClose());
    }
}
