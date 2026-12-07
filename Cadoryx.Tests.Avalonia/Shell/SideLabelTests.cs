using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Cadoryx.Ava.Controls;
using Xunit;

namespace Cadoryx.Tests.Ava.Shell;

/// <summary>
/// The side strips' turned labels are shown whole (2026-12-08: the published application's pictures showed "Mode", "Propertie",
/// "Revie": each label, centred across its box before turning, was moved down by the room the box had beyond the text and lost its end
/// below the box's edge, which clips).
/// </summary>
public sealed class SideLabelTests
{
    [AvaloniaFact]
    public async Task EveryTurnedLabelOfTheSideStripsLiesInsideItsBox()
    {
        using var data=new TestUserData();
        var (services,window,_)=MainWindowTests.Open();
        await using(services)
        {
            try
            {
                Dialogs.Ui.Settle(window);
                var labels=window.GetVisualDescendants().OfType<TextBlock>().Where(t=>t.GetVisualParent() is LayoutTransformControl).ToArray();
                Assert.True(labels.Length>=6,$"{labels.Length} turned labels");
                var problems=new List<string>();
                foreach(var label in labels)
                {
                    var box=(LayoutTransformControl)label.GetVisualParent()!;
                    Assert.True(box.ClipToBounds);
                    var line=label.TextLayout.TextLines.Single();
                    // The drawn line, in the box's space.
                    var drawn=new Rect(line.Start,0,line.WidthIncludingTrailingWhitespace,label.TextLayout.Height).TransformToAABB(label.TransformToVisual(box)!.Value);
                    var inside=new Rect(box.Bounds.Size).Inflate(0.5);
                    if(!inside.Contains(drawn))problems.Add($"\"{label.Text}\" drawn at {drawn} in a box of {box.Bounds.Size}");
                }
                Assert.True(problems.Count==0,string.Join(Environment.NewLine,problems));
            }
            finally{window.CloseAfterSmoke();}
        }
    }
}
