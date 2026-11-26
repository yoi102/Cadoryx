using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>
    /// Refusals reach the user in the window language: an editor's status line shows a refusal of the document model, and the drawing window
    /// shows one of its own ("Ui."), while the exceptions keep their English text.
    /// </summary>
    [Fact]
    public Task RefusalsAreShownInTheWindowLanguage()
    {
        return Show(async ()=>
        {
            var d=await Document((Block,"Block"));return(new ParameterEditorWindow(new(d,Kernel)),d);
        },async (window,document)=>
        {
            // The culture flows with the steps: set inside them, it reaches the commands and click handlers they run; the window language (Strings.Culture) may be set by earlier tests.
            var previous=CultureInfo.CurrentUICulture;var strings=Cadoryx.Lang.Strings.Strings.Culture;
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");Cadoryx.Lang.Strings.Strings.Culture=CultureInfo.CurrentUICulture;
            try
            {
                var editor=((ParameterEditorWindow)window).Editor;
                editor.NewParameterCommand.Execute(null);editor.Expression=" ";await HiddenDesktop.Settle();
                // The button's own command, run here so that it runs in the culture of these steps (an automation click is posted to the dispatcher).
                Assert.True(Find<Button>(window,"ApplyParameterButton").IsEnabled);editor.ApplyParameterCommand.Execute(null);await HiddenDesktop.Settle();
                Assert.Equal("参数错误：表达式必须为 1–2048 个字符。",editor.Status);
                Assert.Contains(Tree(window).OfType<TextBlock>(),t=>t.IsVisible&&t.Text==editor.Status);
            }
            finally{CultureInfo.CurrentUICulture=previous;Cadoryx.Lang.Strings.Strings.Culture=strings;}
        });
    }

    [Fact]
    public Task TheDrawingWindowShowsItsOwnRefusalsInTheWindowLanguage()
    {
        return Show(async ()=>
        {
            var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);
        },async (window,document)=>
        {
            // The culture flows with the steps: set inside them, it reaches the commands and click handlers they run; the window language (Strings.Culture) may be set by earlier tests.
            var previous=CultureInfo.CurrentUICulture;var strings=Cadoryx.Lang.Strings.Strings.Culture;
            CultureInfo.CurrentUICulture=CultureInfo.GetCultureInfo("zh-CN");Cadoryx.Lang.Strings.Strings.Culture=CultureInfo.CurrentUICulture;
            try
            {
                // Without a sheet, view and first datum the dimension is refused before any command runs.
                Find<Button>(window,"AddDimensionButton").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));await HiddenDesktop.Settle();
                await Until(()=>Find<TextBlock>(window,"Status").Text.Length>0);
                Assert.Equal("请选择视图和第一个基准。",Find<TextBlock>(window,"Status").Text);
                Assert.Empty(document.Session.Snapshot.DrawingSheets);
            }
            finally{CultureInfo.CurrentUICulture=previous;Cadoryx.Lang.Strings.Strings.Culture=strings;}
        });
    }
}
