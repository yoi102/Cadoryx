using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>The page point where a view draws the model point (x, y) of its plane.</summary>
    private static Point2d PathPage(TechnicalDrawingView view,double x,double y)=>
        DrawingViewMap.Create(view)!.ToPage(DrawingProjectionAxes.Of(view).Project(new(x,y,0)));
    /// <summary>A corner of a cutting line as <paramref name="view"/> draws it, rounded to a micrometre.</summary>
    private static Point2d PathCorner(TechnicalDrawingView view,Vector3d corner)
    {var p=DrawingProjectionAxes.Of(view).Project(corner);return new(Math.Round(p.X,6)+0,Math.Round(p.Y,6)+0);}

    /// <summary>
    /// 2026-12-10 (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, as Cadoryx.Tests.Avalonia's DrawingWindowTests): a stepped section is
    /// a kind of view drawn on the selected view a corner at a click, each new segment kept square to the one before; Enter or a
    /// double-click ends the line and a click on its side places the section; a line that cannot cut is refused with the reason and
    /// stays to be corrected, Backspace takes back its end and its corners, Esc gives it up; a section's line is drawn again in place as
    /// an aligned one.
    /// </summary>
    [Fact]
    public Task ASteppedSectionIsDrawnACornerAtAClickAndItsLineIsDrawnAgainAligned()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,document)=>
    {
        var status=Find<TextBlock>(window,"Status");var views=Find<ListBox>(window,"ViewList");var kinds=Find<ComboBox>(window,"KindChoice");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        await Press(Find<Button>(window,"StandardViewsButton"));await Until(()=>OnlySheet(document).Views.Length==3,()=>status.Text);await HiddenDesktop.Settle(100);
        var top=OnlySheet(document).Views[1];Assert.Equal(DrawingViewKind.Top,top.Kind);
        // The stepped and aligned sections follow the section in the kinds of view.
        var names=kinds.Items.Cast<object>().Select(i=>(string)i.GetType().GetProperty("Name")!.GetValue(i)!).ToArray();
        int section=Array.IndexOf(names,Strings.DrawingViewSection);
        Assert.Equal(new[]{Strings.DrawingViewSteppedSection,Strings.DrawingViewAlignedSection},names[(section+1)..(section+3)]);
        Assert.Equal(Enum.GetValues<DrawingViewKind>().Length+2,names.Length);
        Assert.False(Find<Button>(window,"RedrawSectionLineButton").IsEnabled);

        views.SelectedItem=top;kinds.SelectedIndex=section+1;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"AddViewButton"));Assert.Equal(Strings.DrawingLineStartHint,status.Text);
        // The first cut along y = 10; a step clicked off square is kept square to it, the next cut parallel to it (this one folds back).
        await ClickPaper(window,PathPage(top,-5,10));Assert.Equal(Strings.DrawingPathFirstCutHint,status.Text);
        await ClickPaper(window,PathPage(top,20,10));Assert.Equal(Strings.DrawingPathStepHint,status.Text);
        await ClickPaper(window,PathPage(top,23,20));Assert.Equal(Strings.DrawingPathNextCutHint,status.Text);
        await ClickPaper(window,PathPage(top,8,22));Assert.Equal(Strings.DrawingPathStepOrEndHint,status.Text);
        await SendKey(views,Key.Enter);Assert.Equal(Strings.DrawingCutViewPlaceHint,status.Text);
        // Placed, it is refused with the reason and the line stays: Backspace takes back its end, then its last corner.
        var place=new Point2d(Math.Max(25,Box(top).TopLeft.X-40),PathPage(top,0,0).Y);
        await ClickPaper(window,place);await HiddenDesktop.Settle();
        Assert.Equal(Cadoryx.ViewModels.CadMessageText.Of(CadMessage.Failure("Db.SectionPathFoldsBack","")),status.Text);
        Assert.DoesNotContain(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
        await SendKey(views,Key.Back);Assert.Equal(Strings.DrawingPathStepOrEndHint,status.Text);
        await SendKey(views,Key.Back);Assert.Equal(Strings.DrawingPathNextCutHint,status.Text);
        // A double-click on the last corner ends the line too.
        await ClickPaper(window,PathPage(top,45,22));await ClickPaper(window,PathPage(top,45,22));Assert.Equal(Strings.DrawingCutViewPlaceHint,status.Text);
        await ClickPaper(window,place);
        await Until(()=>OnlySheet(document).Views.Any(v=>v.Kind==DrawingViewKind.Section),()=>status.Text);
        var stepped=OnlySheet(document).Views.Single(v=>v.Kind==DrawingViewKind.Section);
        Assert.Equal("A-A",stepped.Name);Assert.Equal(top.Id,stepped.ParentView);Assert.Null(stepped.StaleReason);Assert.False(stepped.Strokes.IsDefaultOrEmpty);
        Assert.Equal(DrawingSectionPathKind.Stepped,stepped.SectionPath!.Kind);
        Assert.Equal(new Point2d[]{new(-5,10),new(20,10),new(20,20),new(45,20)},stepped.SectionPath.Points.Select(p=>PathCorner(top,p)));

        // Chosen, the section shows its kind and no depth of its own; its line drawn again as an aligned one keeps it, its name and place.
        views.SelectedItem=stepped;await HiddenDesktop.Settle();
        Assert.Equal(section+1,kinds.SelectedIndex);Assert.Equal(Visibility.Collapsed,Find<Expander>(window,"SectionOptions").Visibility);
        kinds.SelectedIndex=section+2;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"RedrawSectionLineButton"));Assert.Equal(Strings.DrawingLineStartHint,status.Text);
        await ClickPaper(window,PathPage(top,45,15));Assert.Equal(Strings.DrawingAlignedCentreHint,status.Text);
        await ClickPaper(window,PathPage(top,20,15));Assert.Equal(Strings.DrawingAlignedEndHint,status.Text);
        await ClickPaper(window,PathPage(top,20,35));Assert.Equal(Strings.DrawingRedrawSideHint,status.Text);
        await ClickPaper(window,place);
        await Until(()=>OnlySheet(document).Views.Single(v=>v.Id==stepped.Id).SectionPath?.Kind==DrawingSectionPathKind.Aligned,()=>status.Text);
        var aligned=OnlySheet(document).Views.Single(v=>v.Id==stepped.Id);
        Assert.Equal(("A-A",stepped.CenterMm),(aligned.Name,aligned.CenterMm));Assert.Null(aligned.StaleReason);
        Assert.Single(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
        await document.Session.UndoAsync();await Until(()=>OnlySheet(document).Views.Single(v=>v.Id==stepped.Id).SectionPath?.Kind==DrawingSectionPathKind.Stepped);

        // Esc gives a line up.
        views.SelectedItem=OnlySheet(document).Views[1];kinds.SelectedIndex=section+1;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"AddViewButton"));await ClickPaper(window,PathPage(top,-5,5));await ClickPaper(window,PathPage(top,10,5));
        await SendKey(views,Key.Escape);Assert.Equal(Strings.CanceledStatus,status.Text);
        await ClickPaper(window,place);await HiddenDesktop.Settle();
        Assert.Single(OnlySheet(document).Views,v=>v.Kind==DrawingViewKind.Section);
    });
}
