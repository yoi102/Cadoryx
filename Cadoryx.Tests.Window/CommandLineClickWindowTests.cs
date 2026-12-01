using System.Windows;
using System.Windows.Input;
using Cadoryx.Db.Features;
using Cadoryx.ViewModels.Toolboxes;
using Cadoryx.wpf.Views;
using Cadoryx.wpf.Views.Toolboxes;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// A box started from the command line is drawn with the mouse right away: the first click in the view after typing in the command box
/// (keyboard focus still in the box) is the box's first corner. On 2026-11-30 that first click was once lost on the real desktop.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheFirstClickAfterTypingABoxCommandIsTheBoxsFirstCorner()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);await HiddenDesktop.Settle(50);
        var commands=Tree(window).OfType<CommandLineToolboxView>().First(v=>v.IsVisible);var model=(CommandLineToolboxViewModel)commands.DataContext;
        var input=commands.CommandInput;input.Focus();Keyboard.Focus(input);await HiddenDesktop.Settle(50);
        Assert.True(input.IsKeyboardFocused,"The command box did not take the keyboard.");
        model.CommandText="TOOL BOX";
        // Enter as the box receives it.
        input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input)!,0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        await Until(()=>document.IsViewportConstructing&&!model.IsRunning,()=>string.Join(" | ",model.Entries.Select(e=>e.Text)));

        var (w,h)=Size(host);int x=w/2-60,y=h/2+40;
        await Click(host,x,y);
        for(int i=1;i<=8;i++)await Move(host,x+i*10,y-i*6);
        await HiddenDesktop.Settle(150);
        Assert.True(viewport.ConstructionGhostRecipe is BoxRecipe,$"The first click was not taken as the first corner: ghost {viewport.ConstructionGhostRecipe?.GetType().Name ?? "none"}, status {document.ToolStatus}.");
        document.CancelViewportConstruction();
    });

    /// <summary>
    /// Keyboard focus taken while the button is down (here by the command box) does not lose the click: the view keeps the mouse captured
    /// and the release still makes the box's first corner. It used to end the press on losing focus.
    /// </summary>
    [ViewportFact]
    public Task AClickKeepsItsPressWhenAnotherElementTakesTheKeyboardMeanwhile()=>InMainWindow(_=>{},async (window,main,_)=>
    {
        var document=main.ActiveDocument!;var host=await Ready(window);var viewport=host.Viewport!;
        var pane=Tree(window).OfType<ViewportPane>().First(p=>p.IsVisible);
        main.SetViewCommand.Execute("Top");await Until(()=>!pane.IsCameraAnimationActive);await HiddenDesktop.Settle(50);
        var input=Tree(window).OfType<CommandLineToolboxView>().First(v=>v.IsVisible).CommandInput;
        document.StartTool("Box");Assert.True(document.IsViewportConstructing);
        var (w,h)=Size(host);int x=w/2-60,y=h/2+40;
        await Move(host,x,y);SendMessageW(host.Handle,0x201,1,At(x,y));await HiddenDesktop.Settle(30);
        input.Focus();Keyboard.Focus(input);await HiddenDesktop.Settle(30);
        Assert.True(input.IsKeyboardFocused,"The command box did not take the keyboard during the press.");
        SendMessageW(host.Handle,0x202,0,At(x,y));await HiddenDesktop.Settle(50);
        for(int i=1;i<=8;i++)await Move(host,x+i*10,y-i*6);
        await HiddenDesktop.Settle(150);
        Assert.True(viewport.ConstructionGhostRecipe is BoxRecipe,$"The click was lost when the keyboard moved: ghost {viewport.ConstructionGhostRecipe?.GetType().Name ?? "none"}, status {document.ToolStatus}.");
        document.CancelViewportConstruction();
    });
}
