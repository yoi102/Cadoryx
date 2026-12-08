using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Cadoryx.Lang.Strings;
using Xunit;
using static Cadoryx.Tests.Ava.Shell.ShellUi;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The command search (G5, 2026-12-09; WPF: ScreenModeWindowTests): every command is listed, those that cannot run now after the others and
/// dimmed with "not available now"; Enter on one of them says why it does not run and the search stays open; a tool run from the search is
/// remembered for Space to repeat, as one started from the ribbon.
/// </summary>
public sealed class CommandSearchTests
{
    [AvaloniaFact]
    public async Task TheSearchListsEveryCommandAndSaysWhenOneCannotRun()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Settle(window);
                var every=CommandPalette.Collect(window.SearchRoots,window.KeysOf);
                window.SearchCommands();
                for(int i=0;i<100&&CommandPalette.Open is null;i++){Settle(window);await Task.Delay(10);}
                var search=Assert.IsAssignableFrom<Window>(CommandPalette.Open);Settle(search);
                var query=search.GetVisualDescendants().OfType<TextBox>().Single(t=>AutomationProperties.GetAutomationId(t)=="CommandPaletteQuery");
                var list=search.GetVisualDescendants().OfType<ListBox>().Single(l=>AutomationProperties.GetAutomationId(l)=="CommandPaletteList");
                var hint=search.GetVisualDescendants().OfType<TextBlock>().Single(t=>AutomationProperties.GetAutomationId(t)=="CommandPaletteHint");
                var listed=list.Items.OfType<PaletteCommand>().ToArray();
                // Every command, those that can run first; without a document, those of a document cannot.
                Assert.Equal(every.Count,listed.Length);
                var unavailable=listed.First(c=>!c.IsAvailable);
                Assert.All(listed.SkipWhile(c=>c.IsAvailable),c=>Assert.False(c.IsAvailable));
                Assert.Equal(Strings.CommandNotAvailableNow,unavailable.Availability);Assert.Equal("",listed[0].Availability);
                // Enter on one that cannot run says so, and the search stays open.
                list.SelectedItem=unavailable;Settle(search);
                query.Focus();search.KeyPress(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);Settle(search);
                Assert.Same(search,CommandPalette.Open);Assert.True(hint.IsVisible);
                Assert.Equal(string.Format(Strings.CommandNotAvailableNowFormat,unavailable.Name),hint.Text);
                // A new search hides it again.
                query.Text=unavailable.Name;Settle(search);Assert.False(hint.IsVisible);
                // A tool run from the search is the command Space repeats.
                main.NewCommand.Execute(null);Settle(window);
                query.Text=Strings.Wedge;Settle(search);
                var wedge=list.Items.OfType<PaletteCommand>().First(c=>ReferenceEquals(c.Command,main.StartToolCommand)&&Equals(c.Parameter,"Wedge"));
                Assert.True(wedge.IsAvailable);list.SelectedItem=wedge;Settle(search);
                search.KeyPress(Key.Enter,RawInputModifiers.None,PhysicalKey.Enter,null);Settle(window);
                Assert.Null(CommandPalette.Open);Assert.Equal(wedge.Name,main.LastCommandName);
                main.ActiveDocument?.CancelModeling();
            }
            finally{CommandPalette.Open?.Close();window.CloseAfterSmoke();}
        }
    }
}
