using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Cadoryx.Ava.Views.Toolboxes;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Ava.Panels;

/// <summary>
/// The command panel in the real main window (Cadoryx.wpf CommandLineToolboxView; WPF test: CommandLineClickWindowTests): a command typed and
/// run with Enter changes the document, Tab completes, a click takes a completion, the arrows walk the earlier commands.
/// </summary>
public sealed class CommandLinePanelTests
{
    [AvaloniaFact]
    public async Task ACommandTypedAndEnteredRunsOnTheDocument()
    {
        await using var session=await PanelSession.OpenAsync();
        var view=session.View<CommandLineToolboxView>();
        var model=session.Main.CommandLine;
        Assert.Same(model,view.DataContext);
        var input=PanelSession.Named<TextBox>(view,"CommandInput");
        var output=PanelSession.Named<ListBox>(view,"OutputList");
        Assert.Same(model.Entries,output.ItemsSource);

        input.Focus();
        await session.TypeAsync("BOX Cmdbox 10 10 10");
        Assert.Equal("BOX Cmdbox 10 10 10",model.CommandText);
        await session.PressAsync(input,Key.Enter);
        await PanelSession.Until(()=>session.HasBody("Cmdbox"),"the command to make the box");
        await PanelSession.Until(()=>!model.IsRunning,"the command to finish");
        Assert.Contains(model.Entries,e=>e.Kind=="Input"&&e.Text=="> BOX Cmdbox 10 10 10");
        Assert.Equal("",model.CommandText);
        // The type column is the window language's, not the key.
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),t=>t.Text==model.Entries[^1].KindLabel);

        // Up gives the last command back, Down empties the box again.
        await session.PressAsync(input,Key.Up);
        Assert.Equal("BOX Cmdbox 10 10 10",model.CommandText);
        await session.PressAsync(input,Key.Down);
        Assert.Equal("",model.CommandText);
    }

    [AvaloniaFact]
    public async Task TabCompletesAndAClickTakesACompletion()
    {
        await using var session=await PanelSession.OpenAsync();
        var view=session.View<CommandLineToolboxView>();
        var model=session.Main.CommandLine;
        var input=PanelSession.Named<TextBox>(view,"CommandInput");
        input.Focus();
        await session.TypeAsync("HEL");
        Assert.Contains("HELP",model.Suggestions);
        await session.PressAsync(input,Key.Tab);
        Assert.Equal("HELP ",model.CommandText);
        Assert.True(input.IsFocused);

        input.Text="";
        await session.TypeAsync("HEL");
        var list=PanelSession.Named<ListBox>(view,"SuggestionList");
        await PanelSession.Settle();
        var item=list.GetVisualDescendants().OfType<ListBoxItem>().First(i=>(string?)i.DataContext=="HELP");
        await session.ClickAsync(item);
        Assert.Equal("HELP ",model.CommandText);
        await PanelSession.Until(()=>input.IsFocused,"the input to take the keyboard back");

        // Enter runs it; HELP answers in the output.
        int lines=model.Entries.Count;
        await session.PressAsync(input,Key.Enter);
        await PanelSession.Until(()=>model.Entries.Count>lines+1&&!model.IsRunning,"HELP to answer");
        Assert.Contains(model.Entries.Skip(lines),e=>e.Kind=="Output");
    }
}
