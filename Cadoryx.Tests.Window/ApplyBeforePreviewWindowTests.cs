using System.Windows;
using System.Windows.Controls;
using Cadoryx.Db;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-06: in the parameter and the datum editors a typed row was not previewed, by itself or by Enter, until its "Apply"
/// button was clicked: the status answered "the edited row is not applied yet: click Apply this row first". The window hands
/// the row over when Enter is pressed: one Enter applies, previews and keeps, as in the other editors.
/// </summary>
public sealed partial class EditorWindowTests
{
    [Fact]
    public Task ATypedParameterIsAppliedPreviewedAndKeptByOneEnter()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ParameterEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((ParameterEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        // "Apply this row" is not shown; the mark that hands the row over is in the window, with the other buttons that are not shown.
        Assert.False(Find<Button>(window,"ApplyParameterButton").IsVisible);
        var mark=Find<Button>(window,"ApplyPendingMarker");Assert.False(mark.IsVisible);Assert.True(DialogKeys.GetBeforePreview(mark));
        Assert.Same(editor.ApplyPendingCommand,mark.Command);
        Assert.Empty(editor.Parameters);Assert.False(editor.ApplyPendingCommand.CanExecute(null));

        // A new row with a name and a value that cannot be worked out: Enter hands the row over and tries it, says what is wrong
        // with it (not "click Apply first"), and nothing is kept.
        var name=Find<TextBox>(window,"ParameterNameInput");var value=Find<TextBox>(window,"ExpressionInput");
        await Press(Find<Button>(window,"NewParameterButton"));
        name.Text="plate_width";value.Text="40 mm +";await HiddenDesktop.Settle(50);
        Assert.True(editor.HasPendingInput);Assert.True(editor.ApplyPendingCommand.CanExecute(null));
        Assert.True(DialogKeys.Handle(window,value));
        await Until(()=>!editor.IsWorking&&editor.Status.Length>0,()=>editor.Status);await HiddenDesktop.Settle(150);
        Assert.True(window.IsLoaded);Assert.Equal("40 mm +",Assert.Single(editor.Parameters).Expression);Assert.False(editor.HasPendingInput);Assert.False(editor.CanConfirm);
        Assert.NotEqual(string.Format(Strings.ParameterApplyFirstFormat,Strings.ParameterApply),editor.Status);
        Assert.Empty(document.Session.Snapshot.Parameters.Parameters);

        // The value put right, and one Enter: the row is applied, the whole is previewed, and it is kept. The window closes.
        value.Text="40 mm";await HiddenDesktop.Settle(50);
        Assert.True(DialogKeys.Handle(window,value));
        await Until(()=>!window.IsLoaded,()=>"One Enter did not apply, preview and keep: "+editor.Status);
        var kept=Assert.Single(document.Session.Snapshot.Parameters.Parameters);
        Assert.Equal("plate_width",kept.Name);Assert.Equal("40 mm",kept.Expression);
    });

    /// <summary>
    /// A pause while typing does not hand the row over (review of 2026-12-06: half a name or a value was applied, the row moved
    /// to the end of the table and the box changed under the cursor). Only Enter does, and an applied row keeps its place.
    /// </summary>
    [Fact]
    public Task APauseWhileTypingAParameterAppliesNothingAndAnAppliedRowKeepsItsPlace()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new ParameterEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((ParameterEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        var live=new DialogKeys.LivePreview(window,TimeSpan.FromMilliseconds(50));
        try
        {
            var name=Find<TextBox>(window,"ParameterNameInput");var value=Find<TextBox>(window,"ExpressionInput");
            await Press(Find<Button>(window,"NewParameterButton"));
            name.Text="ga";value.Text="3 m";var status=editor.Status;
            // What the timer does when the typing has rested: nothing, while a row waits to be handed over.
            live.Arm();live.Fire();await HiddenDesktop.Settle(150);
            Assert.Empty(editor.Parameters);Assert.True(editor.HasPendingInput);Assert.False(editor.CanConfirm);
            Assert.Equal(status,editor.Status);Assert.Equal("ga",name.Text);Assert.Equal("3 m",value.Text);
            // Two rows applied as the hidden "Apply this row" does; the first one changed and applied again stays first.
            name.Text="first";value.Text="1 mm";editor.ApplyParameterCommand.Execute(null);
            await Press(Find<Button>(window,"NewParameterButton"));name.Text="second";value.Text="2 mm";editor.ApplyParameterCommand.Execute(null);
            Assert.Equal(new[]{"first","second"},editor.Parameters.Select(r=>r.Name));
            editor.SelectedParameter=editor.Parameters[0];await HiddenDesktop.Settle(50);
            value.Text="5 mm";editor.ApplyParameterCommand.Execute(null);
            Assert.Equal(new[]{"first","second"},editor.Parameters.Select(r=>r.Name));Assert.Equal("5 mm",editor.Parameters[0].Expression);
            Assert.Empty(document.Session.Snapshot.Parameters.Parameters);
        }
        finally{live.Stop();}
    });
}
