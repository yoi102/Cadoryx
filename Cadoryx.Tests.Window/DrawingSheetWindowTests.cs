using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Controls;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>A press at <paramref name="from"/> on the drawing window's sheet, dragged to <paramref name="to"/> and released (sheet millimetres).</summary>
    private static Task DragPaper(Window window,Point2d from,Point2d to)=>
        (Task)typeof(TechnicalDrawingWindow).GetMethod("DragPaperAsync",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,[from,to])!;
    /// <summary>A key pressed with the focus on <paramref name="at"/>: down the window first (its PreviewKeyDown), as the keyboard routes it.</summary>
    private static async Task SendKey(UIElement at,Key key)
    {
        at.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(at)!,0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        await HiddenDesktop.Settle();
    }
    private static TechnicalDrawingSheet OnlySheet(Cadoryx.ViewModels.CadDocumentViewModel document)=>document.Session.Snapshot.DrawingSheets.Values.Single();
    private static bool Near(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y)<1e-6;
    /// <summary>Where a view is drawn on the page: its top left and bottom right corners and the height of its middle.</summary>
    private static (Point2d TopLeft,Point2d BottomRight,double Middle) Box(TechnicalDrawingView view)
    {
        var map=DrawingViewMap.Create(view)!;var a=map.ToPage(map.Minimum);var b=map.ToPage(map.Maximum);
        return(new(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y)),new(Math.Max(a.X,b.X),Math.Max(a.Y,b.Y)),(a.Y+b.Y)/2);
    }

    /// <summary>
    /// 2026-12-09 (comparison D1–D5, as Cadoryx.Tests.Avalonia's DrawingWindowTests): the sheet is worked with the pointer and the fields
    /// take effect at once. The three standard views in one step; a click chooses a view, a drag moves it with the views lined up with it;
    /// a typed place is shown before Enter keeps it, Esc gives it up and Undo goes back; a projected view is a click beside its parent,
    /// until Esc; a section is a line drawn across a view and a click on its side; a size is its two lines clicked on the sheet and the
    /// place of its text; the parts list comes from the bill of materials and the automatic balloons take their numbers from it.
    /// </summary>
    [Fact]
    public Task TheDrawingSheetIsWorkedWithThePointerAndItsFieldsTakeEffectAtOnce()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,document)=>
    {
        var status=Find<TextBlock>(window,"Status");var views=Find<ListBox>(window,"ViewList");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        Assert.False(Find<Button>(window,"ProjectedViewButton").IsEnabled);

        // The three standard views in one step, lined up with the front view.
        await Press(Find<Button>(window,"StandardViewsButton"));await Until(()=>OnlySheet(document).Views.Length==3,()=>status.Text);await HiddenDesktop.Settle(100);
        var sheet=OnlySheet(document);bool third=DrawingViewAlignment.Method(sheet)==DrawingProjectionMethod.ThirdAngle;
        Assert.Equal(new[]{DrawingViewKind.Front,DrawingViewKind.Top,third?DrawingViewKind.Right:DrawingViewKind.Left},sheet.Views.Select(v=>v.Kind));
        var front=sheet.Views[0];var top=sheet.Views[1];var side=sheet.Views[2];
        Assert.True(top.AlignedToParent&&side.AlignedToParent);Assert.Equal(front.CenterMm.X,top.CenterMm.X,9);Assert.Equal(front.CenterMm.Y,side.CenterMm.Y,9);

        // A click chooses the view; a drag moves it with the views lined up with it, and an aligned view moves only along its column.
        await ClickPaper(window,front.CenterMm);await HiddenDesktop.Settle();
        Assert.Equal(front.Id,(views.SelectedItem as TechnicalDrawingView)?.Id);
        await DragPaper(window,front.CenterMm,new(front.CenterMm.X+10,front.CenterMm.Y+5));
        await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,new(front.CenterMm.X+10,front.CenterMm.Y+5)),()=>status.Text);
        sheet=OnlySheet(document);
        Assert.True(Near(sheet.Views[1].CenterMm,new(top.CenterMm.X+10,top.CenterMm.Y+5))&&Near(sheet.Views[2].CenterMm,new(side.CenterMm.X+10,side.CenterMm.Y+5)));
        top=sheet.Views[1];double down=third?-6:6;
        await DragPaper(window,top.CenterMm,new(top.CenterMm.X+25,top.CenterMm.Y+down));
        await Until(()=>Math.Abs(OnlySheet(document).Views[1].CenterMm.Y-top.CenterMm.Y-down)<1e-6,()=>status.Text);
        Assert.Equal(OnlySheet(document).Views[0].CenterMm.X,OnlySheet(document).Views[1].CenterMm.X,9);

        // A typed place: shown, given up with Esc, kept with Enter, and Undo goes back.
        front=OnlySheet(document).Views[0];views.SelectedItem=front;Find<TabControl>(window,"InspectorTabs").SelectedIndex=1;await HiddenDesktop.Settle(50);
        var x=Find<TextBox>(window,"ViewX");Assert.True(x.Focus());Keyboard.Focus(x);await HiddenDesktop.Settle();
        string typedBefore=x.Text;var kept=DrawingPageLayout.Create(OnlySheet(document),1,1).Lines;
        x.Text=(front.CenterMm.X+30).ToString(CultureInfo.CurrentCulture);await HiddenDesktop.Settle();
        Assert.False(((DrawingSheetCanvas)Find<Border>(window,"PaperHost").Child).Page!.Lines.SequenceEqual(kept),"The typed place is not shown.");
        Assert.Equal(front.CenterMm,OnlySheet(document).Views[0].CenterMm);
        await SendKey(x,Key.Escape);
        Assert.Equal(typedBefore,x.Text);Assert.True(((DrawingSheetCanvas)Find<Border>(window,"PaperHost").Child).Page!.Lines.SequenceEqual(kept));
        x.Text=(front.CenterMm.X+30).ToString(CultureInfo.CurrentCulture);await SendKey(x,Key.Enter);
        await Until(()=>Math.Abs(OnlySheet(document).Views[0].CenterMm.X-front.CenterMm.X-30)<1e-6,()=>status.Text);
        await document.Session.UndoAsync();await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,front.CenterMm));await HiddenDesktop.Settle();

        // A projected view above the front view, until Esc.
        front=OnlySheet(document).Views[0];views.SelectedItem=front;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"ProjectedViewButton"));Assert.Equal(Strings.DrawingProjectedViewHint,status.Text);
        await ClickPaper(window,new(front.CenterMm.X+1,Box(front).TopLeft.Y-25));
        await Until(()=>OnlySheet(document).Views.Length==4,()=>status.Text);
        var projected=OnlySheet(document).Views[3];
        Assert.Equal(third?DrawingViewKind.Top:DrawingViewKind.Bottom,projected.Kind);Assert.True(projected.AlignedToParent);Assert.Equal(front.CenterMm.X,projected.CenterMm.X,9);
        await SendKey(views,Key.Escape);Assert.Equal(Strings.CanceledStatus,status.Text);
        await ClickPaper(window,new(front.CenterMm.X+1,Box(front).TopLeft.Y-60));await HiddenDesktop.Settle();
        Assert.Equal(4,OnlySheet(document).Views.Length);

        // A section drawn across the front view.
        front=OnlySheet(document).Views[0];views.SelectedItem=front;Find<ComboBox>(window,"KindChoice").SelectedIndex=(int)DrawingViewKind.Section;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"AddViewButton"));Assert.Equal(Strings.DrawingLineStartHint,status.Text);
        var box=Box(front);
        await ClickPaper(window,new(box.TopLeft.X-5,box.Middle));await ClickPaper(window,new(box.BottomRight.X+5,box.Middle+.1));
        Assert.Equal(Strings.DrawingCutViewPlaceHint,status.Text);
        await ClickPaper(window,new(Math.Max(25,box.TopLeft.X-50),box.Middle-30));
        await Until(()=>OnlySheet(document).Views.Any(v=>v.Kind==DrawingViewKind.Section),()=>status.Text);
        var section=OnlySheet(document).Views.Single(v=>v.Kind==DrawingViewKind.Section);
        Assert.Equal("A-A",section.Name);Assert.Equal(front.Id,section.ParentView);Assert.Null(section.StaleReason);
        Assert.Equal(1,Math.Abs(section.SectionNormal!.Value.Dot(DrawingProjectionAxes.Of(front).Up)),9);

        // A size picked on the sheet: the two lines, then the place of its text.
        Find<ComboBox>(window,"MeasureChoice").SelectedIndex=(int)DrawingMeasureKind.Length;await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"AddDimensionButton"));Assert.Equal(Strings.DrawingPickFirstLineHint,status.Text);
        front=OnlySheet(document).Views[0];box=Box(front);var map=DrawingViewMap.Create(front)!;
        await ClickPaper(window,new(box.TopLeft.X,box.Middle));await Until(()=>status.Text==Strings.DrawingPickSecondLineHint,()=>status.Text);
        Assert.NotEqual("—",Find<TextBlock>(window,"FirstEvidence").Text);
        await ClickPaper(window,new(box.BottomRight.X,box.Middle));await Until(()=>status.Text==Strings.DrawingPlaceDimensionTextHint,()=>status.Text);
        await ClickPaper(window,new((box.TopLeft.X+box.BottomRight.X)/2,box.BottomRight.Y+12));
        await Until(()=>OnlySheet(document).Dimensions.Length==1,()=>status.Text);
        var size=OnlySheet(document).Dimensions[0];
        Assert.Equal(front.Id,size.ViewId);Assert.Null(size.StaleReason);Assert.Equal(map.Maximum.X-map.Minimum.X,size.Value,6);
        // 2026-12-09 (item 6): an arc length takes one arc, and a straight line is refused; the chamfer, last of the kinds, asks
        // for the face beside the chamfer first.
        var measures=Find<ComboBox>(window,"MeasureChoice");
        measures.SelectedIndex=(int)DrawingMeasureKind.ArcLength;await HiddenDesktop.Settle();
        Assert.Equal(Visibility.Collapsed,Find<TextBlock>(window,"SecondEvidence").Visibility);
        await Press(Find<Button>(window,"AddDimensionButton"));Assert.Equal(Strings.DrawingPickFirstLineHint,status.Text);
        await ClickPaper(window,new(box.TopLeft.X,box.Middle));
        await Until(()=>status.Text==Cadoryx.ViewModels.CadMessageText.Of(CadMessage.Failure("Commands.SheetPickArcNeedsEdge","")),()=>status.Text);
        Assert.Single(OnlySheet(document).Dimensions);
        measures.SelectedIndex=measures.Items.Count-1;await HiddenDesktop.Settle();
        Assert.Equal(Strings.DrawingMeasureChamfer,measures.Text);Assert.Equal(Visibility.Visible,Find<TextBlock>(window,"SecondEvidence").Visibility);
        Assert.Equal(Strings.DrawingPickChamferNeighbourHint,status.Text);
        await SendKey(views,Key.Escape);Assert.Equal(Strings.CanceledStatus,status.Text);

        // The parts list and the automatic balloons numbered from it; no balloon number is typed then.
        Assert.False(Find<Button>(window,"AutoBalloonButton").IsEnabled);
        await Press(Find<Button>(window,"PartsTableButton"));Assert.Equal(Strings.DrawingPlaceViewHint,status.Text);await ClickPaper(window,new(40,40));
        await Until(()=>OnlySheet(document).PartsList.Length==1,()=>status.Text);
        Assert.Equal(new Point2d(40,40),OnlySheet(document).PartsTablePositionMm);Assert.Equal(1,OnlySheet(document).PartsList[0].Quantity);
        Find<ComboBox>(window,"AnnotationType").SelectedIndex=2;await HiddenDesktop.Settle();
        Assert.Equal(Visibility.Collapsed,Find<StackPanel>(window,"AnnotationNamePanel").Visibility);
        views.SelectedItem=OnlySheet(document).Views[0];await HiddenDesktop.Settle();
        await Press(Find<Button>(window,"AutoBalloonButton"));
        await Until(()=>OnlySheet(document).Balloons.Length==1,()=>status.Text);
        Assert.Equal(1,OnlySheet(document).Balloons[0].ItemNumber);Assert.Null(OnlySheet(document).Balloons[0].StaleReason);
        await document.Session.UndoAsync();await Until(()=>OnlySheet(document).Balloons.IsEmpty);
        await document.Session.UndoAsync();await Until(()=>OnlySheet(document).PartsList.IsEmpty);await HiddenDesktop.Settle();
    });
}
