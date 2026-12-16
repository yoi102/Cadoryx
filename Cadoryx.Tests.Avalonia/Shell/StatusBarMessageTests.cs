using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Cadoryx.Ava;
using Cadoryx.Ava.Controls;
using Cadoryx.Ava.Views;
using Cadoryx.Lang.Strings;
using Cadoryx.ViewModels;
using Xunit;
using static Cadoryx.Tests.Ava.Shell.ShellUi;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// 2026-12-16, finding of the review of 12-15 ("long prompts end in …"): the message of the status bar takes the room it needs and the key
/// hints give way, each shown whole or not at all, as in the WPF interface (Cadoryx.Tests.Window/StatusBarWindowTests.cs).
/// </summary>
public sealed class StatusBarMessageTests
{
    /// <summary>The parts of the status bar of <paramref name="window"/>, and what is shown in them.</summary>
    internal sealed class Bar(MainWindow window,MainWindowViewModel main)
    {
        private readonly MainStatusBarView view=window.MainStatusBar;
        public MessageAndHintsPanel Shared=>Assert.Single(view.GetVisualDescendants().OfType<MessageAndHintsPanel>());
        public TextBlock Message=>view.StatusMessage;
        public double Width=>Shared.Bounds.Width;
        /// <summary>Where the hints start, with the space before them.</summary>
        public double HintsFrom=>view.InputHints.Bounds.Left-view.InputHints.Margin.Left;
        public bool IsCut=>Message.TextLayout.TextLines.Any(l=>l.HasCollapsed);
        public void Say(string text){main.StatusText=text;Settle(window);Assert.Equal(text,Message.Text);}
        /// <summary>The hints shown whole in their place, and those shown in part.</summary>
        public (int Shown,int Cut) Hints()
        {
            var place=new Rect(view.InputHints.Bounds.Size);int shown=0,cut=0;
            foreach(var hint in Assert.Single(view.InputHints.GetVisualDescendants().OfType<HintRow>()).Children)
            {
                var at=new Rect(hint.Bounds.Size).TransformToAABB(hint.TransformToVisual(view.InputHints)!.Value);
                if(at.Top>=place.Bottom-0.5)continue;
                if(at.Left>=place.Left-0.5&&at.Right<=place.Right+1)shown++;else cut++;
            }
            return (shown,cut);
        }
        /// <summary>The message does not reach into the hints (the layout rounds to whole pixels), nor the two into the document's part; no hint is shown in part.</summary>
        public void Check(string what)
        {
            double message=Message.Bounds.Right+Message.GetVisualParent()!.Bounds.Left;
            Assert.True(message<=HintsFrom+1.5,$"{what}: the message ends at {message:0.#}, the hints start at {HintsFrom:0.#} of {Width:0.#}");
            Assert.True(Shared.Bounds.Right<=view.DocumentStatus.Bounds.Left+0.5,$"{what}: the hints end at {Shared.Bounds.Right:0.#}, the document starts at {view.DocumentStatus.Bounds.Left:0.#}");
            Assert.Equal(0,Hints().Cut);
        }
    }

    [AvaloniaFact]
    public async Task TheMessageTakesWhatItNeedsAndTheHintsGiveWay()
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                window.Width=1366;window.Height=768;Settle(window);
                var bar=new Bar(window,main);string far=string.Join(" ",Enumerable.Repeat("word",400));
                // Without a document there are no hints, and the message has the width to the screen's toggles.
                Assert.Empty(main.InputHints);bar.Say(far);Assert.True(bar.IsCut);Assert.Equal(bar.Width,bar.HintsFrom,1);
                main.NewCommand.Execute(null);Settle(window);Assert.True(main.InputHints.Count>3);
                // All the texts of the bar are in one size, the hints' keys apart; a tool tip has its own.
                Assert.All(Tree(window.MainStatusBar).OfType<TextBlock>().Where(t=>t.IsEffectivelyVisible),t=>Assert.Equal(main.InputHints.Any(h=>h.Keys==t.Text)?11:12,t.FontSize));
                Assert.Equal(12,window.MainStatusBar.GridSpacingInput.FontSize);
                // A short message: the hints start at two fifths.
                bar.Say("Ready");double usual=bar.HintsFrom;int shown=bar.Hints().Shown;bar.Check("Ready");
                Assert.InRange(usual,bar.Width*StatusBarShare.MessagePart-1,bar.Width*StatusBarShare.MessagePart+1);Assert.True(shown>=1);
                // A longer one is read to its end, and hints give way from the last; one far too long has the whole width and ends in "…".
                string longer=string.Concat(Enumerable.Repeat("word ",1+(int)(usual/40)))+"end";
                bar.Say(longer);Assert.False(bar.IsCut);Assert.True(bar.HintsFrom>usual+StatusBarShare.Tolerance);Assert.True(bar.Hints().Shown<shown);bar.Check(longer);
                bar.Say(far);Assert.True(bar.IsCut);Assert.Equal(bar.Width,bar.HintsFrom,1);Assert.Equal((0,0),bar.Hints());Assert.Equal(far,ToolTip.GetTip(bar.Message));
                // Cut before and cut after in the same width: the panel hears of the message itself.
                bar.Say(longer);Assert.False(bar.IsCut);double first=bar.HintsFrom;
                bar.Say(longer+" and some more words");Assert.False(bar.IsCut);Assert.True(bar.HintsFrom>first);
                // Short again: the hints are back, all that were there.
                bar.Say("Ready");Assert.Equal(usual,bar.HintsFrom,1);Assert.Equal((shown,0),bar.Hints());
            }
            finally{window.CloseAfterSmoke();}
        }
    }

    [Fact]
    public Task EveryPromptIsReadToItsEndInTheRealFonts()=>SkiaTestProcess.RunAsync(typeof(StatusBarFontTests));
}

/// <summary>Started by <see cref="StatusBarMessageTests"/> in a process of its own: the texts are as wide there as on the screen.</summary>
public sealed class StatusBarFontTests
{
    // The session is not disposed: Avalonia.Headless 12.2.1 waits there for its thread, which has ended by then when the application ran in it,
    // and waits for ever. The process ends with the test.
    [Fact(Explicit=true)]
    public Task EveryPromptFitsAWindow1366Wide()=>HeadlessUnitTestSession.StartNew(typeof(SkiaTestAppBuilder)).Dispatch(async ()=>
    {
        using var data=new TestUserData();
        var (services,window,main)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                window.Width=1366;window.Height=768;main.NewCommand.Execute(null);Settle(window);
                var bar=new StatusBarMessageTests.Bar(window,main);var keys=StatusBarTexts.Keys();Assert.True(keys.Length>150,$"{keys.Length} texts found.");
                var cut=new List<string>();
                foreach(var (lcid,font) in new[]{(1033,"Segoe UI"),(2052,"Microsoft YaHei UI"),(1041,"Yu Gothic UI")})
                {
                    main.ChangeCultureCommand.Execute(lcid.ToString(CultureInfo.InvariantCulture));Settle(window);
                    bar.Say(Strings.HistoryCursorHint);
                    // In the fonts of the published application, not in the headless platform's stand-in.
                    Assert.Contains(font,bar.Message.TextLayout.TextLines[0].TextRuns.OfType<ShapedTextRun>().Select(r=>r.GlyphRun.GlyphTypeface.FamilyName));
                    bar.Say(Strings.Ready);double usual=bar.HintsFrom;Assert.Equal((main.InputHints.Count,0),bar.Hints());
                    foreach(var key in keys)
                    {
                        bar.Say(StatusBarTexts.Filled(key));bar.Check(key);
                        if(bar.IsCut)cut.Add($"{lcid} {key} in {bar.Message.Bounds.Width:0}");
                    }
                    bar.Say(Strings.HistoryCursorHint);bar.Say(Strings.Ready);Assert.Equal(usual,bar.HintsFrom,1);Assert.Equal((main.InputHints.Count,0),bar.Hints());
                }
                Assert.True(cut.Count==0,"Cut at 1366: "+string.Join("; ",cut));
            }
            finally{window.CloseAfterSmoke();}
        }
        return true;
    },CancellationToken.None);
}
