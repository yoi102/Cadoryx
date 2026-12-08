using System.Windows.Controls;
using AvalonDock.Controls;
using Cadoryx.wpf.Controls;
using Xunit;

namespace Cadoryx.Tests;

/// <summary>
/// The side button strips name their panels (2026-12-01; they showed only icons, the name only on hover): turned a quarter in English,
/// upright one character under the other in Chinese, and the strip stays as narrow as it was.
/// </summary>
public sealed partial class EditorWindowTests
{
    [ViewportFact]
    public Task TheSideButtonsShowTheirPanelNames()=>InMainWindow(s=>s.General.CultureLcid=1033,async (window,main,_)=>
    {
        window.Width=1366;window.Height=768;await HiddenDesktop.Settle(300);
        TextBlock Label(ToggleDockButton b)=>Assert.IsType<TextBlock>(b.Template.FindName("PART_Label",b));
        void Check(bool upright)
        {
            var buttons=Tree(window).OfType<ToggleDockButton>().Where(b=>b.IsVisible).ToArray();
            // Six since 2026-12-04: the modeling values have no panel of their own; seven since 2026-12-09 with the bill of materials.
            Assert.Equal(7,buttons.Length);
            foreach(var b in buttons)
            {
                var label=Label(b);
                Assert.True(label.IsVisible&&label.ActualHeight>0&&label.Text.Length>0,$"{b.Content} has no visible name.");
                Assert.Equal(SideLabel.Text((string)b.Content),label.Text);Assert.True(upright==SideLabel.Upright((string)b.Content),$"'{b.Content}' (tooltip '{b.ToolTip}') is not in the interface language.");
                Assert.True(upright==SideLabel.Upright(b.ToolTip as string),$"Tooltip '{b.ToolTip}' is not in the interface language.");
                Assert.True(b.ActualWidth<=36,$"{b.Content} is {b.ActualWidth:0} px wide.");
                Assert.True(b.ActualHeight>b.ActualWidth,$"{b.Content} is {b.ActualWidth:0}x{b.ActualHeight:0}.");
            }
        }
        Check(false);
        main.ChangeCultureCommand.Execute("2052");await HiddenDesktop.Settle(400);
        Check(true);
        Assert.Contains(Tree(window).OfType<ToggleDockButton>(),b=>Label(b).Text=="模\n型");
        main.ChangeCultureCommand.Execute("1033");await HiddenDesktop.Settle(200);
    });
}
