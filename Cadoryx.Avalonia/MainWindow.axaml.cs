using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvalonDock.DependencyInjection;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services.Application;
using Cadoryx.Ava.Services.Dialogs;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.Ava;

/// <summary>
/// The main window (Cadoryx.wpf/MainWindow.xaml.cs): the File menu, the ribbon, the documents between the side panels, the start page and
/// the status bar; the keys of the shortcut table; the panels' layout kept between runs; the 3D view on the whole window and the window on
/// the whole screen; dropping files to open them; the drawing windows; and the question about unsaved work when it closes.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel viewModel=null!;
    private readonly ToolboxLayoutStore layoutStore=null!;
    private readonly DispatcherTimer layoutSaveTimer=new(){Interval=TimeSpan.FromMilliseconds(600)};
    private bool isExitConfirmationRunning,isLayoutPersistenceActive,allowWindowClose;
    private ICommand? searchCommand;

    public MainWindow(){InitializeComponent();SetUpTitleBar();}
    public MainWindow(MainWindowViewModel viewModel,ToggleDockOptions dockOptions,ToolboxLayoutStore layoutStore,IApplicationThemeService theme)
    {
        InitializeComponent();SetUpTitleBar();
        this.viewModel=viewModel;this.layoutStore=layoutStore;
        DialogHosts.Root=RootDialogs;
        viewModel.PropertyChanged+=OnScreenModeChanged;
        viewModel.InitializeWorkspaceTools();
        // Esc gives a mate that waits for its clicks up wherever the keyboard is (review of 2026-12-06), and ends Insert component, whose
        // choice is made in the Properties panel (2026-12-09).
        AddHandler(KeyDownEvent,(_,e)=>
        {
            // Plane, Axis and Point (2026-12-09): Enter makes the datum and Esc ends the tool wherever the keyboard is, but in an open list.
            if(e.Key is Key.Enter or Key.Escape&&e.KeyModifiers==KeyModifiers.None&&viewModel.ActiveDocument is {IsDatumToolActive:true} datums&&
               e.Source is not (Avalonia.Controls.ComboBox or Avalonia.Controls.ComboBoxItem)&&datums.DatumTool.IsActive)
            {
                if(e.Key==Key.Escape){datums.DatumTool.HandleKey(false);e.Handled=true;return;}
                // Enter: once a number box under the keyboard has taken what was typed, which it does on this Enter.
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>datums.DatumTool.HandleKey(true),Avalonia.Threading.DispatcherPriority.Background);
                if(e.Source is not Avalonia.Controls.TextBox)e.Handled=true;
                return;
            }
            // Convert to Sheet Metal (2026-12-10): Enter converts and Esc ends the tool wherever the keyboard is, but in an open list, as for the datums.
            if(e.Key is Key.Enter or Key.Escape&&e.KeyModifiers==KeyModifiers.None&&viewModel.ActiveDocument is {IsSheetMetalConversionActive:true} converting&&
               e.Source is not (Avalonia.Controls.ComboBox or Avalonia.Controls.ComboBoxItem)&&converting.SheetMetalConversionTool.IsActive)
            {
                if(e.Key==Key.Escape){converting.SheetMetalConversionTool.HandleKey(false);e.Handled=true;return;}
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>converting.SheetMetalConversionTool.HandleKey(true),Avalonia.Threading.DispatcherPriority.Background);
                if(e.Source is not Avalonia.Controls.TextBox)e.Handled=true;
                return;
            }
            // Sketched bend (2026-12-10): Enter bends and Esc ends the tool in the same way.
            if(e.Key is Key.Enter or Key.Escape&&e.KeyModifiers==KeyModifiers.None&&viewModel.ActiveDocument is {IsSketchedBendActive:true} bends&&
               e.Source is not (Avalonia.Controls.ComboBox or Avalonia.Controls.ComboBoxItem)&&bends.SketchedBend.IsActive)
            {
                if(e.Key==Key.Escape){bends.SketchedBend.HandleKey(false);e.Handled=true;return;}
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>bends.SketchedBend.HandleKey(true),Avalonia.Threading.DispatcherPriority.Background);
                if(e.Source is not Avalonia.Controls.TextBox)e.Handled=true;
                return;
            }
            // Edge flange (2026-12-10): Enter makes the flanges, Esc ends the tool, as for the datums.
            if(e.Key is Key.Enter or Key.Escape&&e.KeyModifiers==KeyModifiers.None&&viewModel.ActiveDocument is {IsEdgeFlangeToolActive:true} flanges&&
               e.Source is not (Avalonia.Controls.ComboBox or Avalonia.Controls.ComboBoxItem)&&flanges.EdgeFlangeTool.IsActive)
            {
                if(e.Key==Key.Escape){flanges.EdgeFlangeTool.HandleKey(false);e.Handled=true;return;}
                Avalonia.Threading.Dispatcher.UIThread.Post(()=>flanges.EdgeFlangeTool.HandleKey(true),Avalonia.Threading.DispatcherPriority.Background);
                if(e.Source is not Avalonia.Controls.TextBox)e.Handled=true;
                return;
            }
            if(e.Key!=Key.Escape||e.KeyModifiers!=KeyModifiers.None||viewModel.ActiveDocument is not {} document)return;
            if(document.IsInsertingComponent){document.ComponentInsertion.Stop();e.Handled=true;}
            else if(document.AssemblyConstraints.IsPickPending){document.AssemblyConstraints.CancelPick();e.Handled=true;}
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
        viewModel.TechnicalDrawingRequested+=OnTechnicalDrawingRequested;
        viewModel.CustomPropertiesRequested+=OnCustomPropertiesRequested;
        viewModel.WindowLayoutResetRequested+=OnWindowLayoutResetRequested;
        DataContext=viewModel;
        Dock.ButtonSize=dockOptions.ButtonSize;Dock.DefaultDockWidth=dockOptions.DefaultDockWidth;Dock.DefaultDockHeight=dockOptions.DefaultDockHeight;
        Dock.Attach(viewModel.LayoutService);
        Dock.LayoutChanged+=(_,_)=>ScheduleLayoutSave();
        viewModel.LayoutService.AnchorableStateChanged+=OnAnchorableStateChanged;
        layoutSaveTimer.Tick+=(_,_)=>{layoutSaveTimer.Stop();PersistLayout();};
        ApplyShortcuts();
        Opened+=(_,_)=>OnWindowOpened();
        Deactivated+=(_,_)=>{if(isLayoutPersistenceActive&&!allowWindowClose)PersistLayout();};
        Closing+=OnWindowClosing;
        Closed+=OnWindowClosed;
        AddHandler(DragDrop.DragOverEvent,OnFileDragOver);
        AddHandler(DragDrop.DropEvent,OnFileDrop);
    }

    /// <summary>Set before the window is shown: it opens with an empty document whatever the start page's setting is.</summary>
    internal bool OpensWithDocument {get;set;}
    internal void CloseAfterSmoke(){allowWindowClose=true;Close();}

    private void OnWindowOpened()
    {
        // A first start (no saved layout) gets the default arrangement: the model tree, the properties and the command panel open.
        if(layoutStore.Load() is {} state)Dock.Restore(state);else Dock.Reset();
        isLayoutPersistenceActive=true;
        // The program opens on its start page (2026-12-04); with that turned off, or in a diagnostic run, on an empty document as before.
        if(viewModel.Documents.Count==0&&(OpensWithDocument||!viewModel.ShowStartPage))viewModel.NewCommand.Execute(null);
    }

    private readonly Dictionary<Guid,Window> drawingWindows=[];
    private void OnTechnicalDrawingRequested(object? sender,CadDocumentViewModel document)
    {
        if(drawingWindows.TryGetValue(document.Session.SessionId,out var existing)){existing.Activate();return;}
        if(Views.DrawingWindows.Create?.Invoke(document) is not {} window)
        {
            _=DialogHosts.Require().Show(new Views.Dialogs.MessageDialog("Cadoryx","Technical drawings: not available in the Avalonia interface yet."));
            return;
        }
        drawingWindows.Add(document.Session.SessionId,window);
        window.Closed+=(_,_)=>drawingWindows.Remove(document.Session.SessionId);
        window.Show(this);
    }

    private void OnCustomPropertiesRequested(object? sender,CustomPropertiesRequest request)=>Views.CustomPropertiesWindow.Show(this,request);
    private void OnAnchorableStateChanged(object? sender,EventArgs e)=>ScheduleLayoutSave();
    private void OnWindowLayoutResetRequested(object? sender,EventArgs e)
    {
        // The default layout is that of the panels in view: they come back first.
        if(viewModel.IsViewMaximized)viewModel.ToggleViewMaximizedCommand.Execute(null);
        Dock.Reset();ScheduleLayoutSave();
    }
    private void ScheduleLayoutSave(){if(!isLayoutPersistenceActive||allowWindowClose)return;layoutSaveTimer.Stop();layoutSaveTimer.Start();}
    private void PersistLayout()
    {
        // While the 3D view has the whole window the panels are only put away: the layout that is kept is the one before.
        if(beforeViewMaximized is null)layoutStore.Save(Dock.State);
    }

    private void OnWindowClosing(object? sender,WindowClosingEventArgs e)
    {
        if(allowWindowClose)return;
        e.Cancel=true;
        layoutSaveTimer.Stop();PersistLayout();
        if(viewModel.IsBusy||isExitConfirmationRunning)return;
        isExitConfirmationRunning=true;
        _=HandleExitConfirmationAsync();
    }
    private async Task HandleExitConfirmationAsync()
    {
        try
        {
            if(!await viewModel.CloseAllAsync(askAboutUnkeptWork:true))return;
            if(Application.Current is App app)await app.StopRecoveryAsync();
            allowWindowClose=true;Closing-=OnWindowClosing;Close();
        }
        catch(Exception ex){viewModel.Report(ex);}
        finally{isExitConfirmationRunning=false;}
    }
    private void OnWindowClosed(object? sender,EventArgs e)
    {
        allowWindowClose=true;isLayoutPersistenceActive=false;layoutSaveTimer.Stop();
        viewModel.LayoutService.AnchorableStateChanged-=OnAnchorableStateChanged;
        viewModel.WindowLayoutResetRequested-=OnWindowLayoutResetRequested;
        viewModel.TechnicalDrawingRequested-=OnTechnicalDrawingRequested;
        viewModel.CustomPropertiesRequested-=OnCustomPropertiesRequested;
        DialogHosts.Root=null;
    }

    // The panels that were open, kept while the 3D view has the whole window.
    private AvalonDock.Core.IToolbox[]? beforeViewMaximized;
    /// <summary>
    /// Gives the 3D view the whole window (2026-12-05; FreeCAD's "Fullscreen view", Blender's "Toggle Maximize Area"): the ribbon, the
    /// open side panels and the strips of their buttons are put away, and come back as they were. The status bar stays.
    /// </summary>
    private void ApplyViewMaximized(bool maximized)
    {
        if(maximized==(beforeViewMaximized is not null))return;
        if(maximized)
        {
            layoutSaveTimer.Stop();if(isLayoutPersistenceActive&&!allowWindowClose)PersistLayout();
            var open=viewModel.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>().Where(t=>t.IsOpen).ToArray();
            beforeViewMaximized=open;
            foreach(var panel in open)panel.IsOpen=false;
            Dock.StripsVisible=false;Ribbon.IsVisible=false;
        }
        else
        {
            var open=beforeViewMaximized!;
            Ribbon.IsVisible=true;Dock.StripsVisible=true;
            foreach(var panel in open)panel.IsOpen=true;
            beforeViewMaximized=null;
        }
    }
    // What the window was before it took the whole screen.
    private WindowState? beforeFullScreen;
    /// <summary>The window covers the screen without its title bar (FreeCAD's "Fullscreen"), and goes back to what it was.</summary>
    private void ApplyFullScreen(bool fullScreen)
    {
        if(fullScreen==(beforeFullScreen is not null))return;
        if(fullScreen){beforeFullScreen=WindowState;WindowState=WindowState.FullScreen;}
        else{var before=beforeFullScreen!.Value;beforeFullScreen=null;WindowState=before;}
    }

    /// <summary>
    /// The title bar in the window (MainWindow.axaml): Avalonia draws the minimize, maximize and close buttons at its right, as MetroWindow
    /// has them; not its title (the window's own is centred, MetroWindow's TitleAlignment) nor a full screen button (F11 and Alt+F11 do it).
    /// </summary>
    private void SetUpTitleBar()
    {
        WindowDrawnDecorations.SetTitleBarDecorations(this,TitleBarDecorations.MinimizeButton|TitleBarDecorations.MaximizeButton|TitleBarDecorations.CloseButton);
        TitleBar.AddHandler(PointerPressedEvent,OnTitleBarPressed);
        TitleBar.Classes.Set("inactive",!IsActive);
    }
    /// <summary>
    /// Where the platform does not take the title bar for the window's own (the window is not extended into its decorations, as on the
    /// headless platform), its free part still moves the window and a double click there maximizes or restores it. On Windows the system
    /// does both: the bar's role makes it the caption, whose clicks never reach the window's content.
    /// </summary>
    private void OnTitleBarPressed(object? sender,PointerPressedEventArgs e)
    {
        if(IsExtendedIntoWindowDecorations||!e.GetCurrentPoint(TitleBar).Properties.IsLeftButtonPressed)return;
        for(var element=e.Source as Visual;element is not null&&!ReferenceEquals(element,TitleBar);element=element.GetVisualParent())
            if(WindowDecorationProperties.GetElementRole(element)!=WindowDecorationsElementRole.None)return;
        e.Handled=true;
        if(e.ClickCount==2)ToggleMaximized();
        else BeginMoveDrag(e);
    }
    /// <summary>What a double click on the title bar does: a maximized window is restored, another maximized; a window on the whole screen stays.</summary>
    internal void ToggleMaximized()
    {
        if(WindowState==WindowState.FullScreen)return;
        WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // The title bar goes with the window's (MetroWindow's ShowTitleBar=false on the whole screen) and comes back with it.
        if(change.Property==WindowStateProperty&&TitleBar is not null)TitleBar.IsVisible=WindowState!=WindowState.FullScreen;
        // MetroWindow's title bar is grey while another window is active (MahApps.Brushes.WindowTitle.NonActive).
        if(change.Property==IsActiveProperty&&TitleBar is not null)TitleBar.Classes.Set("inactive",!IsActive);
    }
    private void OnScreenModeChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(MainWindowViewModel.IsViewMaximized))ApplyViewMaximized(viewModel.IsViewMaximized);
        // The settings were applied: the shortcuts may be others now.
        else if(e.PropertyName==nameof(MainWindowViewModel.ApplicationSettings))ApplyShortcuts();
        else if(e.PropertyName==nameof(MainWindowViewModel.IsFullScreen))ApplyFullScreen(viewModel.IsFullScreen);
    }

    /// <summary>
    /// Opens the search of the commands (Ctrl+Shift+P, and F3 as in Blender): those of the ribbon and of its buttons' menus, of the File menu
    /// and of the status bar, each with its keys.
    /// </summary>
    internal void SearchCommands()=>CommandPalette.Show(this,SearchRoots,Cadoryx.Lang.Strings.Strings.ResourceManager.GetString("SearchCommands",Cadoryx.Lang.Strings.Strings.Culture)??"Search commands",KeysOf,command=>
    {
        // A tool or editor run from the command search is repeated by Space or Enter in the view, as one started from the ribbon (G5, 2026-12-09).
        if(Views.Ribbon.RibbonCommands.RepeatableName(viewModel,command.Command) is not null)viewModel.RememberCommand(command.Command,command.Parameter,command.Name);
    });
    internal IEnumerable<Control> SearchRoots=>[Ribbon,FileMenuBar,MainStatusBar];
    private IReadOnlyList<(WindowShortcut Shortcut,ShortcutKeys Keys)> bound=[];
    /// <summary>
    /// Binds the window's keys from the table of its shortcuts and the user's choices (at start, and whenever the settings are applied),
    /// tells the 3D views which keys to pass on, and writes the keys into the tooltips and the File menu.
    /// </summary>
    internal void ApplyShortcuts()
    {
        searchCommand??=new RelayCommand(SearchCommands);
        bound=WindowShortcutBindings.Apply(this,viewModel,viewModel.ApplicationSettings.Shortcuts,searchCommand);
        OcctViewportHost.WindowKeys=WindowShortcutBindings.VirtualKeys(bound);
        ShortcutHint.ShowKeys(SearchRoots,bound);
    }
    /// <summary>The window's keys for a command, as "Ctrl+B"; null when it has none.</summary>
    internal string? KeysOf(ICommand command,object? parameter)=>
        bound.FirstOrDefault(b=>WindowShortcutBindings.Commands.TryGetValue(b.Shortcut.Command,out var get)&&ReferenceEquals(get(viewModel),command)&&Equals(b.Shortcut.Parameter,parameter as string)) is {Shortcut:not null} match
            ?match.Keys.ToString():null;

    private void IconClicked(object? sender,RoutedEventArgs e)=>
        Process.Start(new ProcessStartInfo("https://github.com/yoi102/Cadoryx"){UseShellExecute=true});

    // Dropping supported files on the window opens them, as in other desktop CAD applications.
    private static string[] DroppedFiles(DragEventArgs e)=>e.DataTransfer.TryGetFiles() is {} files?[..files.Select(f=>f.TryGetLocalPath()).OfType<string>()]:[];
    private void OnFileDragOver(object? sender,DragEventArgs e)
    {
        var paths=DroppedFiles(e);
        if(paths.Length==0)return;
        e.DragEffects=paths.Any(MainWindowViewModel.CanOpenExtension)?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
    }
    private async void OnFileDrop(object? sender,DragEventArgs e)
    {
        var paths=DroppedFiles(e);
        if(paths.Length==0)return;
        e.Handled=true;Activate();
        await viewModel.OpenDroppedAsync(paths);
    }
}
