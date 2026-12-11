using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Cadoryx.ViewModels.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Tests.Ava.Dialogs;
using Cadoryx.ViewModels;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Drawings;

public sealed partial class DrawingWindowTests
{
    /// <summary>The page point where a view draws the model point (x, y) of its plane.</summary>
    private static Point2d PathPage(TechnicalDrawingView view,double x,double y)=>
        DrawingViewMap.Create(view)!.ToPage(DrawingProjectionAxes.Of(view).Project(new(x,y,0)));
    /// <summary>A corner of a cutting line as <paramref name="view"/> draws it, rounded to a micrometre.</summary>
    private static Point2d PathCorner(TechnicalDrawingView view,Vector3d corner)
    {var p=DrawingProjectionAxes.Of(view).Project(corner);return new(Math.Round(p.X,6)+0,Math.Round(p.Y,6)+0);}

    /// <summary>
    /// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, as Cadoryx.Tests.Window's EditorWindowTests): a stepped section is a
    /// kind of view drawn on the selected view a corner at a click, each new segment kept square to the one before; Enter or a
    /// double-click ends the line and a click on its side places the section; a line that cannot cut is refused with the reason and
    /// stays to be corrected, Backspace and Ctrl+Z take back its end and its corners, Esc gives it up; a section's line is drawn again in
    /// place as an aligned one.
    /// </summary>
    [AvaloniaFact]
    public async Task ASteppedSectionIsDrawnACornerAtAClickAndItsLineIsDrawnAgainAligned()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            Press(drawing.StandardViewsButton);
            await Until(()=>OnlySheet(document).Views.Length==3,drawing);
            var top=OnlySheet(document).Views[1];Assert.Equal(DrawingViewKind.Top,top.Kind);
            // The stepped and aligned sections follow the section in the kinds of view.
            var kinds=drawing.KindChoice.Items.OfType<ViewChoice>().ToArray();int section=Array.FindIndex(kinds,c=>c is {Kind:DrawingViewKind.Section,Path:null});
            Assert.Equal(new[]{(Strings.DrawingViewSteppedSection,(DrawingSectionPathKind?)DrawingSectionPathKind.Stepped),(Strings.DrawingViewAlignedSection,DrawingSectionPathKind.Aligned)},
                kinds[(section+1)..(section+3)].Select(c=>(c.Name,c.Path)));
            Assert.False(drawing.RedrawSectionLineButton.IsEffectivelyEnabled);

            drawing.ViewList.SelectedItem=top;drawing.KindChoice.SelectedIndex=section+1;Dispatcher.UIThread.RunJobs();
            Press(drawing.AddViewButton);Assert.Equal(Strings.DrawingLineStartHint,drawing.Status.Text);
            // The first cut along y = 10; a step clicked off square is kept square to it, the next cut parallel to it (this one folds back).
            await drawing.ClickPaperAsync(PathPage(top,-5,10));Assert.Equal(Strings.DrawingPathFirstCutHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,20,10));Assert.Equal(Strings.DrawingPathStepHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,23,20));Assert.Equal(Strings.DrawingPathNextCutHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,8,22));Assert.Equal(Strings.DrawingPathStepOrEndHint,drawing.Status.Text);
            Ui.Key(drawing.ViewList,Key.Enter);Assert.Equal(Strings.DrawingCutViewPlaceHint,drawing.Status.Text);
            // Placed, it is refused with the reason and the line stays: Backspace takes back its end, Ctrl+Z its last corner.
            var place=new Point2d(Math.Max(25,Box(top).TopLeft.X-40),PathPage(top,0,0).Y);
            await drawing.ClickPaperAsync(place);
            await Until(()=>drawing.Status.Text==CadMessageText.Of(CadMessage.Failure("Db.SectionPathFoldsBack","")),drawing);
            Assert.DoesNotContain(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
            Ui.Key(drawing.ViewList,Key.Back);Assert.Equal(Strings.DrawingPathStepOrEndHint,drawing.Status.Text);
            Ui.Key(drawing.ViewList,Key.Z,RawInputModifiers.Control);Assert.Equal(Strings.DrawingPathNextCutHint,drawing.Status.Text);
            // A double-click on the last corner ends the line too.
            await drawing.ClickPaperAsync(PathPage(top,45,22));await drawing.ClickPaperAsync(PathPage(top,45,22));
            Assert.Equal(Strings.DrawingCutViewPlaceHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(place);
            await Until(()=>OnlySheet(document).Views.Any(v=>v.Kind==DrawingViewKind.Section),drawing);
            var stepped=OnlySheet(document).Views.Single(v=>v.Kind==DrawingViewKind.Section);
            Assert.Equal("A-A",stepped.Name);Assert.Equal(top.Id,stepped.ParentView);Assert.Null(stepped.StaleReason);Assert.False(stepped.Strokes.IsDefaultOrEmpty);
            Assert.Equal(DrawingSectionPathKind.Stepped,stepped.SectionPath!.Kind);
            Assert.Equal(new Point2d[]{new(-5,10),new(20,10),new(20,20),new(45,20)},stepped.SectionPath.Points.Select(p=>PathCorner(top,p)));

            // Chosen, the section shows its kind and no depth of its own; its line drawn again as an aligned one keeps it, its name and place.
            drawing.ViewList.SelectedItem=stepped;Dispatcher.UIThread.RunJobs();
            Assert.Equal(section+1,drawing.KindChoice.SelectedIndex);Assert.False(drawing.SectionOptions.IsVisible);
            drawing.KindChoice.SelectedIndex=section+2;Dispatcher.UIThread.RunJobs();
            Press(drawing.RedrawSectionLineButton);Assert.Equal(Strings.DrawingLineStartHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,45,15));Assert.Equal(Strings.DrawingAlignedCentreHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,20,15));Assert.Equal(Strings.DrawingAlignedEndHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(PathPage(top,20,35));Assert.Equal(Strings.DrawingRedrawSideHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(place);
            await Until(()=>OnlySheet(document).Views.Single(v=>v.Id==stepped.Id).SectionPath?.Kind==DrawingSectionPathKind.Aligned,drawing);
            var aligned=OnlySheet(document).Views.Single(v=>v.Id==stepped.Id);
            Assert.Equal(("A-A",stepped.CenterMm),(aligned.Name,aligned.CenterMm));Assert.Null(aligned.StaleReason);
            Assert.Single(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
            await document.Session.UndoAsync();
            await Until(()=>OnlySheet(document).Views.Single(v=>v.Id==stepped.Id).SectionPath?.Kind==DrawingSectionPathKind.Stepped,drawing);

            // Esc gives a line up.
            drawing.ViewList.SelectedItem=OnlySheet(document).Views[1];drawing.KindChoice.SelectedIndex=section+1;Dispatcher.UIThread.RunJobs();
            Press(drawing.AddViewButton);await drawing.ClickPaperAsync(PathPage(top,-5,5));await drawing.ClickPaperAsync(PathPage(top,10,5));
            Ui.Key(drawing.ViewList,Key.Escape);Assert.Equal(Strings.CanceledStatus,drawing.Status.Text);
            await drawing.ClickPaperAsync(place);
            Assert.Single(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
        }
        finally{await CloseAsync(services,window,drawing);}
    }
}
