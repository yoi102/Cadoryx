using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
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
                // Every panel has its button on a side strip: the model tree, properties, review, assistant, command line and messages.
                var buttons=window.GetLogicalDescendants().OfType<ToggleButton>().Select(AutomationProperties.GetAutomationId).Where(id=>id?.StartsWith("ToggleDockButton_",StringComparison.Ordinal)==true).ToArray();
                Assert.Equal(6,buttons.Length);
                Assert.Contains("ToggleDockButton_toolbox.model-tree",buttons);
                Assert.Contains("ToggleDockButton_toolbox.properties",buttons);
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
                main.NewCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Single(main.Documents);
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
