using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// 2026-12-16, finding of the review of 12-15 ("long prompts end in …"): the message of the status bar takes the room it needs, the key hints
/// give way, and every prompt can be read to its end in a window 1366 wide, in the three languages of the interface.
/// </summary>
public sealed partial class EditorWindowTests
{
    /// <summary>The width of a text as the text block draws it, its font, its size and the fonts of its language included.</summary>
    private static double WidthOf(TextBlock block,string text)=>new FormattedText(text,block.Language.GetSpecificCulture(),FlowDirection.LeftToRight,
        new Typeface(block.FontFamily,block.FontStyle,block.FontWeight,block.FontStretch),block.FontSize,Brushes.Black,null,TextOptions.GetTextFormattingMode(block),
        VisualTreeHelper.GetDpi(block).PixelsPerDip).WidthIncludingTrailingWhitespace;

    [ViewportFact]
    public Task EveryPromptIsReadToItsEndAndTheKeyHintsGiveWay()=>InMainWindow(settings=>settings.General.CultureLcid=1033,async (window,main,_)=>
    {
        await Ready(window);window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        var keys=StatusBarTexts.Keys();
        // The scan still finds them: the tools', the picks', the view's modes' and the keyed moves'.
        Assert.True(keys.Length>150,$"{keys.Length} texts found.");
        foreach(var key in new[]{"ViewportDrawingHint","HolePickHint","DatumToolPick","WalkViewStatus","KeyedMoveStatusFormat","HistoryCursorHint","FeaturePatternPickSkipHint","ViewportSketchSplineHint"})Assert.Contains(key,keys);
        var bar=Tree(window).OfType<MainStatusBarView>().Single();var message=Tree(bar).OfType<TextBlock>().Single(t=>t.Name=="StatusMessage");
        var shared=Tree(bar).OfType<MessageAndHintsPanel>().Single();var hints=Tree(bar).OfType<ItemsControl>().Single(i=>i.Name=="InputHints");
        var document=Tree(bar).OfType<StackPanel>().Single(p=>p.Name=="DocumentStatus");
        void Say(string text){main.StatusText=text;window.UpdateLayout();Assert.Equal(text,message.Text);}
        double HintsFrom()=>Bounds(hints,shared).Left-hints.Margin.Left;
        // The hints shown: whole inside their place; the others stand outside it.
        (int Shown,int Cut) Hints()
        {
            var place=new Rect(hints.RenderSize);int shown=0,cut=0;
            foreach(var hint in Tree(hints).OfType<HintRow>().Single().Children.Cast<FrameworkElement>())
            {
                var at=Bounds(hint,hints);
                if(at.Top>=place.Bottom-0.5)continue;
                if(at.Left>=place.Left-0.5&&at.Right<=place.Right+1)shown++;else cut++;
            }
            return (shown,cut);
        }
        var late=new List<string>();double usual=0;int all=main.InputHints.Count;
        foreach(var lcid in new[]{1033,2052,1041})
        {
            main.ChangeCultureCommand.Execute(lcid.ToString(CultureInfo.InvariantCulture));await HiddenDesktop.Settle(100);
            // A short message: the hints start at two fifths, and all that the plain view has are there.
            Say(Strings.Ready);usual=HintsFrom();
            Assert.Equal(shared.ActualWidth*StatusBarShare.MessagePart,usual,0);Assert.Equal((all,0),Hints());
            foreach(var key in keys)
            {
                Say(StatusBarTexts.Filled(key));
                double needed=WidthOf(message,message.Text);
                if(needed>message.ActualWidth+0.5)late.Add($"{lcid} {key}: {needed:0} in {message.ActualWidth:0}");
                // The message never reaches into the hints, nor the hints into the document's part; no hint is shown in part.
                Assert.True(Bounds(message,shared).Right<=HintsFrom()+0.5&&Bounds(shared,bar).Right<=Bounds(document,bar).Left+0.5,key);
                Assert.Equal(0,Hints().Cut);
            }
            Assert.True(late.Count==0,$"{late.Count} of {keys.Length} cut at 1366: "+string.Join("; ",late));
            // A short message again: the hints are back where they were, at once after a long one, and all of them are shown.
            Say(Strings.HistoryCursorHint);Assert.True(HintsFrom()>usual+StatusBarShare.Tolerance);
            Say(Strings.Ready);Assert.Equal(usual,HintsFrom(),1);Assert.Equal((all,0),Hints());
        }

        // Long after long: the text block takes the width it has both times, and still the second one is given what it needs.
        string longer=string.Join(" ",Enumerable.Repeat("word",20));
        Say(longer+" "+longer+" "+longer);Assert.Equal((0,0),Hints());Assert.Equal(shared.ActualWidth,HintsFrom(),1);
        Say(longer);double first=HintsFrom();Assert.InRange(message.ActualWidth,WidthOf(message,longer)-0.5,shared.ActualWidth);Assert.True(first<shared.ActualWidth-50);
        Say(longer+" and some more");Assert.True(HintsFrom()>first+30);Assert.InRange(message.ActualWidth,WidthOf(message,message.Text)-0.5,shared.ActualWidth);
        // A message that counts along leaves the hints where they are.
        Say(Strings.Ready);Say(longer+" 12.25 mm");double standing=HintsFrom();
        foreach(var amount in new[]{"10","9","12.5","0","8.25"}){Say(longer+" "+amount+" mm");Assert.Equal(standing,HintsFrom(),1);}
        // The narrowest window: what cannot be shown in full ends in "…", with the whole text in the tooltip.
        window.Width=window.MinWidth;await HiddenDesktop.Settle(200);Say(longer+" "+longer);
        Assert.Equal((0,0),Hints());Assert.Equal(message.Text,message.ToolTip);Assert.True(Bounds(shared,bar).Right<=Bounds(document,bar).Left+0.5);
    });
}
