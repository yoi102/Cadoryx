using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-05 (user, of the editors' own Calculate preview, Confirm and Cancel buttons: "要去改"): an editor window shows none of
/// the three. A line in their place names the keys: one Enter previews and keeps, Esc cancels. Here with the real sheet metal
/// editor; the same code serves the other thirteen editors, whose XAML is checked in the UI tests.
/// </summary>
public sealed partial class EditorWindowTests
{
    private static void PressKey(Window window,Key key,bool preview)=>window.RaiseEvent(
        new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window)!,0,key){RoutedEvent=preview?Keyboard.PreviewKeyDownEvent:Keyboard.KeyDownEvent});

    [Fact]
    public Task AnEditorShowsNoPreviewConfirmAndCancelButtonsAndOneEnterPreviewsAndKeeps()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        // The three buttons are in the window for the keys, and not shown; the button that fits the view is.
        foreach(var name in new[]{"PreviewButton","ConfirmButton","CancelButton"})Assert.False(Find<Button>(window,name).IsVisible,name+" is shown.");
        Assert.True(Find<Button>(window,"FitViewButton").IsVisible);
        Assert.DoesNotContain(Tree(window).OfType<Button>().Where(b=>b.IsVisible),b=>b.Content as string==Strings.CalculatePreview||b.Content as string==Strings.Confirm||b.Content as string==Strings.Cancel);
        // In their place: the line that names the keys.
        var hint=Assert.Single(Tree(window).OfType<TextBlock>(),t=>System.Windows.Automation.AutomationProperties.GetAutomationId(t)=="EditorKeysHint");
        Assert.True(hint.IsVisible);Assert.Equal(Strings.EditorKeysHint,hint.Text);
        Assert.Same(VisualTreeHelperParent(Find<Button>(window,"ConfirmButton")),VisualTreeHelperParent(hint));

        // A value changed, and one Enter: the preview is calculated, and when it is there it is kept. The window closes.
        var grid=Find<DataGrid>(window,"SheetFlangeGrid");
        for(int i=3;i>=1;i--){grid.SelectedIndex=i;await Press(Find<Button>(window,"RemoveFlangeButton"));}
        editor.Flanges[0].EndRadius=9;await HiddenDesktop.Settle();
        Assert.False(editor.CanConfirm);
        Find<TextBox>(window,"SheetOutlineInput").Focus();
        PressKey(window,Key.Enter,preview:true);
        await Until(()=>!window.IsLoaded,()=>"One Enter did not preview and keep: "+editor.Status);
        Assert.Equal(9,Assert.IsType<SheetMetalRecipe>(document.Session.Snapshot.Features.Values.Single().Recipe).Flanges.Single().EndRadius);
    });

    [Fact]
    public Task EscCancelsAnEditorAndEnterDoesNotKeepWhatCannotBePreviewed()=>Show(async ()=>{var d=await Document();return(new SheetMetalEditorWindow(new(d,Kernel)),d);},async (window,document)=>
    {
        var editor=((SheetMetalEditorWindow)window).Editor;await HiddenDesktop.Settle(200);
        // An outline that is none: Enter calculates, the editor says what is wrong, and nothing is kept; the window stays.
        // (The hidden desktop gives no keyboard focus: Enter is handed the box it would be pressed in.)
        var outline=Find<TextBox>(window,"SheetOutlineInput");outline.Text="0,0; 10";Assert.NotEqual("0,0; 10",editor.Outline);
        Assert.True(DialogKeys.Handle(window,outline));
        await Until(()=>!editor.IsWorking&&editor.Status.Length>0,()=>editor.Status);await HiddenDesktop.Settle(200);
        Assert.True(window.IsLoaded);Assert.False(editor.CanConfirm);Assert.Empty(document.Session.Snapshot.Features);
        // The text typed in the box reached the editor before Enter ran.
        Assert.Equal("0,0; 10",editor.Outline);
        Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.Text==editor.Status&&t.IsVisible);
        // Esc cancels: the window closes and nothing is committed.
        PressKey(window,Key.Escape,preview:false);
        await Until(()=>!window.IsLoaded,()=>"Esc did not cancel the editor.");
        Assert.Empty(document.Session.Snapshot.Features);
    });

    private static DependencyObject? VisualTreeHelperParent(DependencyObject element)=>System.Windows.Media.VisualTreeHelper.GetParent(element);
}
