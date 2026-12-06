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

    [Fact]
    public void EveryCommandOfTheShortcutTableHasACommandOfTheMainViewModel()
    {
        var missing=WindowShortcuts.All.Select(s=>s.Command).Where(c=>c!="SearchCommands"&&!WindowShortcutBindings.Commands.ContainsKey(c)).Distinct().ToArray();
        Assert.Empty(missing);
    }
}
