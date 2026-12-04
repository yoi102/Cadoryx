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
        InitializeComponent();
        Controls.TextSafeKeyGesture.Apply(this);
        // Ctrl+Shift+P searches the ribbon's commands by name.
        InputBindings.Add(new System.Windows.Input.KeyBinding(new CommunityToolkit.Mvvm.Input.RelayCommand(()=>
            Controls.CommandPalette.Show(this,Ribbon,Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("SearchCommands",Cadoryx.Lang.Strings.Strings.Culture)??"Search commands")),
            System.Windows.Input.Key.P,System.Windows.Input.ModifierKeys.Control|System.Windows.Input.ModifierKeys.Shift));
        _viewModel = viewModel;
        _viewModel.InitializeWorkspaceTools();
        _viewModel.TechnicalDrawingRequested+=OnTechnicalDrawingRequested;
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
            if(!await _viewModel.CloseAllAsync(confirmExit:true))return;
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
        if (IsLoaded)
            _toolboxLayoutPersistence.Save(dockManager, _viewModel.LayoutService.Anchorables);
    }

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
