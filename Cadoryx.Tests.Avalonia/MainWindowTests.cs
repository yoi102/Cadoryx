using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Services;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Settings;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Cadoryx.Tests.Ava;

/// <summary>The main window made from the application's own services, on the headless platform.</summary>
public sealed class MainWindowTests
{
    internal static (ServiceProvider Services,MainWindow Window,MainWindowViewModel Main) Open()
    {
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection,Path.Combine(Environment.GetEnvironmentVariable("CADORYX_USER_DATA")!,"recovery"));
        var services=collection.BuildServiceProvider();
        var window=services.GetRequiredService<MainWindow>();
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return(services,window,(MainWindowViewModel)window.DataContext!);
    }

    [AvaloniaFact]
    public async Task TheWindowOpensOnTheStartPageWithTheSidePanelsButtons()
    {
        using var data=new TestUserData();
        var (services,window,main)=Open();
        await using(services)
        {
            try
            {
                Assert.Empty(main.Documents);
                Assert.True(main.IsStartPageVisible);
                var start=window.GetLogicalDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="StartPage");
                Assert.True(start.IsVisible);
                // Every panel has its button on a side strip: the model tree, properties, review, the bill of materials (2026-12-09), assistant,
                // command line and messages.
                var buttons=window.GetLogicalDescendants().OfType<ToggleButton>().Select(AutomationProperties.GetAutomationId).Where(id=>id?.StartsWith("ToggleDockButton_",StringComparison.Ordinal)==true).ToArray();
                Assert.Equal(7,buttons.Length);
                Assert.Contains("ToggleDockButton_toolbox.model-tree",buttons);
                Assert.Contains("ToggleDockButton_toolbox.properties",buttons);
                Assert.Contains("ToggleDockButton_toolbox.bom",buttons);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [AvaloniaFact]
    public async Task ANewDocumentReplacesTheStartPageWithItsTab()
    {
        using var data=new TestUserData();
        var (services,window,main)=Open();
        await using(services)
        {
            try
            {
                // G6 (2026-12-09): the unit New gives a document is chosen on the start page, and a saved document can be the start of a new one.
                Control Find(string id)=>window.GetLogicalDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
                var unit=(ComboBox)Find("StartPageNewUnit");
                Assert.Equal("mm",((Cadoryx.ViewModels.Settings.DocumentUnitOption)unit.SelectedItem!).Label);
                unit.SelectedItem=main.NewDocumentUnitOptions.Single(o=>o.Unit==Cadoryx.Db.LengthUnit.Inch);Dispatcher.UIThread.RunJobs();
                Assert.Equal((int)Cadoryx.Db.LengthUnit.Inch,main.ApplicationSettings.General.NewDocumentUnit);
                Assert.Same(main.NewFromTemplateCommand,((Button)Find("StartPageNewFromTemplate")).Command);
                main.NewCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(main.Documents);
                Assert.Equal(Cadoryx.Db.LengthUnit.Inch,main.ActiveDocument!.Session.Snapshot.Settings.DisplayUnit);
                Assert.False(main.IsStartPageVisible);
                var strip=window.GetLogicalDescendants().OfType<StackPanel>().Single(c=>AutomationProperties.GetAutomationId(c)=="DocumentTabStrip");
                Assert.Single(strip.Children);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// The 3D view on the whole window puts the panels and their strips away and brings them back; a panel moved to another zone keeps its
    /// button. Both rebuild the dock, which once added the side bars to the new strips while the old ones still held them.
    /// </summary>
    [AvaloniaFact]
    public async Task TheViewTakesTheWholeWindowAndGivesItBackAndAPanelMovesToAnotherZone()
    {
        using var data=new TestUserData();
        var (services,window,main)=Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                var open=main.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>().Where(t=>t.IsOpen).Select(t=>t.Id).ToArray();
                main.ToggleViewMaximizedCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                Assert.True(main.IsViewMaximized);
                Assert.DoesNotContain(main.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>(),t=>t.IsOpen);
                main.ToggleViewMaximizedCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                Assert.Equal(open,main.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>().Where(t=>t.IsOpen).Select(t=>t.Id).ToArray());
                var dock=window.GetLogicalDescendants().OfType<ToggleDockHost>().Single();
                var messages=main.LayoutService.Anchorables.OfType<AvalonDock.Core.IToolbox>().Single(t=>t.Id=="toolbox.messages");
                dock.MoveTo(messages,AvalonDock.Core.DockZone.RightBottom);Dispatcher.UIThread.RunJobs();
                Assert.Equal(AvalonDock.Core.DockZone.RightBottom,messages.Zone);
                Assert.True(messages.IsOpen);
                Assert.Single(window.GetLogicalDescendants().OfType<ToggleButton>(),b=>AutomationProperties.GetAutomationId(b)=="ToggleDockButton_toolbox.messages");
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// Closing everything asks about the unsaved documents in the main window's dialog (the shared view model counts a new document as
    /// unsaved): Cancel keeps them open, "Discard all" closes them. Waiting for that answer is not a hang.
    /// </summary>
    [AvaloniaFact]
    public async Task ClosingEverythingAsksAboutTheUnsavedDocumentsAndDiscardingClosesThem()
    {
        using var data=new TestUserData();
        var (services,window,main)=Open();
        await using(services)
        {
            try
            {
                main.NewCommand.Execute(null);Dispatcher.UIThread.RunJobs();
                var document=Assert.Single(main.Documents);
                Assert.True(document.Session.IsDirty);
                async Task<Cadoryx.Ava.Views.Dialogs.UnsavedDocumentsDialog> Question()
                {
                    for(int i=0;i<200;i++)
                    {
                        Dispatcher.UIThread.RunJobs();
                        if(Cadoryx.Ava.Services.Dialogs.DialogHosts.Root?.CurrentContent is Cadoryx.Ava.Views.Dialogs.UnsavedDocumentsDialog shown)return shown;
                        await Task.Delay(10);
                    }
                    throw new Xunit.Sdk.XunitException("The question about the unsaved documents did not appear.");
                }
                async Task<bool> Answer(Task<bool> closing,string button)
                {
                    var question=await Question();
                    Assert.False(closing.IsCompleted);
                    // Save is the filled main button, Discard all and Cancel flat in the secondary colour, as in the WPF dialog (2026-12-08).
                    Shell.ButtonLooks.AssertWindowLooks(question,new Dictionary<Shell.ButtonLook,int>{[Shell.ButtonLook.Filled]=1,[Shell.ButtonLook.FlatSecondary]=2});
                    question.GetLogicalDescendants().OfType<Button>().Single(b=>AutomationProperties.GetAutomationId(b)==button)
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    for(int i=0;i<200&&!closing.IsCompleted;i++){Dispatcher.UIThread.RunJobs();await Task.Delay(10);}
                    Assert.True(closing.IsCompleted,"Closing did not finish after the answer.");
                    return await closing;
                }
                Assert.False(await Answer(main.CloseAllAsync(),"UnsavedDocumentsCancel"));
                Assert.Same(document,Assert.Single(main.Documents));
                Assert.True(await Answer(main.CloseAllAsync(),"UnsavedDocumentsDiscardAll"));
                Assert.Empty(main.Documents);
                Assert.True(main.IsStartPageVisible);
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    /// <summary>
    /// The title bar is the window's own, as the WPF interface's MetroWindow has it: the window reaches into its decorations and holds, in
    /// the 30 px of the title bar, the File menu and the GitHub button at the left, the title in the middle, and the pin, theme and language
    /// at the right, clear of the minimize, maximize and close buttons the system's are drawn as. Its free part is the system's title bar
    /// (the commands take their own clicks); a double click there maximizes the window and restores it, and the window still covers the
    /// screen (Alt+F11) without the bar and comes back as it was.
    /// </summary>
    [AvaloniaFact]
    public async Task TheTitleBarHoldsTheFileMenuPinThemeAndLanguageAndTheWindowStillMaximizesAndCoversTheScreen()
    {
        using var data=new TestUserData();
        var (services,window,main)=Open();
        await using(services)
        {
            try
            {
                Dialogs.Ui.Settle(window);
                Assert.True(window.ExtendClientAreaToDecorationsHint);
                Assert.Equal(30,window.ExtendClientAreaTitleBarHeightHint);
                Assert.Equal(Avalonia.Controls.Chrome.TitleBarDecorations.MinimizeButton|Avalonia.Controls.Chrome.TitleBarDecorations.MaximizeButton|Avalonia.Controls.Chrome.TitleBarDecorations.CloseButton,
                    Avalonia.Controls.Chrome.WindowDrawnDecorations.GetTitleBarDecorations(window));
                var bar=window.TitleBar;
                Assert.Equal(Avalonia.Input.WindowDecorationsElementRole.TitleBar,Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(bar));
                Assert.Equal(new Avalonia.Rect(0,0,window.Bounds.Width,30),new Avalonia.Rect(bar.TranslatePoint(default,window)!.Value,bar.Bounds.Size));
                // The File menu, the pin, the theme and the language are in the bar, not in the dialogs' host under it (a dialog leaves them be).
                string[] commands=["FileMenu","GitHubButton","TopmostToggle","DarkThemeToggle","LanguageMenu"];
                foreach(var id in commands)
                {
                    var control=window.GetLogicalDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)==id);
                    Assert.True(control.IsEffectivelyVisible,id);
                    Assert.Contains(bar,control.GetVisualAncestors());
                    Assert.DoesNotContain(window.RootDialogs,control.GetVisualAncestors());
                    var place=new Avalonia.Rect(control.TranslatePoint(default,window)!.Value,control.Bounds.Size);
                    Assert.True(place.Top>=0&&place.Bottom<=30,$"{id} at {place}");
                    // Clear of the three caption buttons (45 px each, 2 px apart).
                    Assert.True(place.Right<=window.Bounds.Width-140,$"{id} at {place}");
                    // Its clicks are its own; the system takes those of the free part.
                    Assert.Equal(Avalonia.Input.WindowDecorationsElementRole.User,RoleAt(window,place.Center));
                }
                Assert.True(window.GetLogicalDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="FileMenu").TranslatePoint(default,window)!.Value.X<window.Bounds.Width/3);
                Assert.True(window.GetLogicalDescendants().OfType<Control>().Single(c=>AutomationProperties.GetAutomationId(c)=="LanguageMenu").TranslatePoint(default,window)!.Value.X>window.Bounds.Width*2/3);
                Assert.Same(window.RootDialogs,window.Ribbon.GetVisualAncestors().OfType<Cadoryx.Ava.Controls.DialogHost>().First());
                // The title in the middle.
                Assert.Equal(window.Title,window.TitleText.Text);Assert.False(string.IsNullOrEmpty(window.Title));
                var title=new Avalonia.Rect(window.TitleText.TranslatePoint(default,window)!.Value,window.TitleText.Bounds.Size);
                Assert.True(Math.Abs(title.Center.X-window.Bounds.Width/2)<=1,$"The title at {title} in a window {window.Bounds.Width} wide");
                var free=new Avalonia.Point(window.Bounds.Width/2,15);
                Assert.Equal(Avalonia.Input.WindowDecorationsElementRole.TitleBar,RoleAt(window,free));

                // A double click on the free part maximizes the window; another restores it. A click on a command does neither.
                Assert.Equal(WindowState.Normal,window.WindowState);
                DoubleClick(window,free);
                Assert.Equal(WindowState.Maximized,window.WindowState);
                DoubleClick(window,free+new Avalonia.Point(120,0));
                Assert.Equal(WindowState.Normal,window.WindowState);
                var pin=window.GetLogicalDescendants().OfType<ToggleButton>().Single(c=>AutomationProperties.GetAutomationId(c)=="TopmostToggle");
                bool topmost=main.Topmost;
                Dialogs.Ui.Click(pin);
                Assert.Equal(!topmost,main.Topmost);Assert.Equal(WindowState.Normal,window.WindowState);
                Dialogs.Ui.Click(pin);
                Assert.Equal(topmost,main.Topmost);

                // Alt+F11: the window covers the screen without its title bar, and comes back as it was, maximized too.
                PressAltF11(window);
                Assert.True(main.IsFullScreen);Assert.Equal(WindowState.FullScreen,window.WindowState);Assert.False(bar.IsVisible);
                window.ToggleMaximized();
                Assert.Equal(WindowState.FullScreen,window.WindowState);
                PressAltF11(window);
                Assert.False(main.IsFullScreen);Assert.Equal(WindowState.Normal,window.WindowState);Assert.True(bar.IsVisible);
                DoubleClick(window,free);
                Assert.Equal(WindowState.Maximized,window.WindowState);
                PressAltF11(window);
                Assert.Equal(WindowState.FullScreen,window.WindowState);Assert.False(bar.IsVisible);
                PressAltF11(window);
                Assert.Equal(WindowState.Maximized,window.WindowState);Assert.True(bar.IsVisible);
                window.ToggleMaximized();
                Assert.Equal(WindowState.Normal,window.WindowState);
            }
            finally{window.CloseAfterSmoke();}
        }
    }
    /// <summary>The role of the window's decorations at <paramref name="point"/>: that of the nearest element under it that has one.</summary>
    private static Avalonia.Input.WindowDecorationsElementRole RoleAt(Window window,Avalonia.Point point)
    {
        Dialogs.Ui.Settle(window);
        for(var element=window.InputHitTest(point) as Avalonia.Visual;element is not null;element=element.GetVisualParent())
            if(Avalonia.Controls.Chrome.WindowDecorationProperties.GetElementRole(element) is var role&&role!=Avalonia.Input.WindowDecorationsElementRole.None)return role;
        return Avalonia.Input.WindowDecorationsElementRole.None;
    }
    private static void DoubleClick(Window window,Avalonia.Point point)
    {
        Dialogs.Ui.Settle(window);
        window.MouseMove(point,Avalonia.Input.RawInputModifiers.None);
        for(int i=0;i<2;i++)
        {
            window.MouseDown(point,Avalonia.Input.MouseButton.Left,Avalonia.Input.RawInputModifiers.None);
            window.MouseUp(point,Avalonia.Input.MouseButton.Left,Avalonia.Input.RawInputModifiers.None);
        }
        Dialogs.Ui.Settle(window);
    }
    private static void PressAltF11(Window window)
    {
        window.Focus();Dispatcher.UIThread.RunJobs();
        window.KeyPress(Avalonia.Input.Key.F11,Avalonia.Input.RawInputModifiers.Alt,Avalonia.Input.PhysicalKey.F11,null);
        window.KeyRelease(Avalonia.Input.Key.F11,Avalonia.Input.RawInputModifiers.Alt,Avalonia.Input.PhysicalKey.F11,null);
        Dialogs.Ui.Settle(window);
    }

    /// <summary>Every host of the main view model, required or optional in its constructor, is registered by the group that ports its window.</summary>
    [Fact]
    public void EveryEditorHostOfTheMainViewModelIsRegistered()
    {
        using var data=new TestUserData();
        var collection=new ServiceCollection();
        AppComposition.ConfigureServices(collection,Path.Combine(data.Folder,"recovery"));
        var constructor=typeof(MainWindowViewModel).GetConstructors().Single();
        var missing=constructor.GetParameters().Select(p=>p.ParameterType).Where(t=>t.Name.EndsWith("Host",StringComparison.Ordinal)||t.Name.EndsWith("DialogService",StringComparison.Ordinal)||
            t.Name is "IEditorWindows" or "IMaterialTextureImportService").Where(t=>collection.All(d=>d.ServiceType!=t)).Select(t=>t.Name).ToArray();
        Assert.Empty(missing);
        Assert.Contains(collection,d=>d.ServiceType==typeof(Cadoryx.ViewModels.IPdmVaultHost));
    }

    [Fact]
    public void AShortcutWithTheKeyBelowEscapeGetsAMenuGesture()
    {
        var gesture=ShortcutHint.Gesture("Ctrl+`");
        Assert.NotNull(gesture);
        Assert.Equal(Avalonia.Input.Key.OemTilde,gesture!.Key);
        Assert.Null(ShortcutHint.Gesture(null));
    }

    [Fact]
    public void EveryCommandOfTheShortcutTableHasACommandOfTheMainViewModel()
    {
        var missing=WindowShortcuts.All.Select(s=>s.Command).Where(c=>c!="SearchCommands"&&!WindowShortcutBindings.Commands.ContainsKey(c)).Distinct().ToArray();
        Assert.Empty(missing);
    }
}
