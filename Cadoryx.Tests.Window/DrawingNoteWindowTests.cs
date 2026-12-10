using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Lang.Strings;
using Cadoryx.wpf.Views;
using Xunit;

namespace Cadoryx.Tests;

public sealed partial class EditorWindowTests
{
    /// <summary>A double-click on the drawing window's sheet at <paramref name="at"/> (sheet millimetres), as the pointer makes it.</summary>
    private static Task DoubleClickPaper(Window window,Point2d at)=>
        (Task)typeof(TechnicalDrawingWindow).GetMethod("DoubleClickPaperAsync",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(window,[at])!;
    private static Point2d NoteMiddle(TechnicalDrawingSheet sheet)=>DrawingSheetNotes.Box(sheet,sheet.SheetNotes.Single()).Centre;

    /// <summary>
    /// 2026-12-10 (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3, as Cadoryx.Tests.Avalonia's DrawingNoteWindowTests): a note is placed with
    /// a click and typed in place, Enter keeps it; its text, symbols, height and border are edited in the Annotation tab; a leader ends on
    /// a face (dot) or on an edge (arrow, bent where the second click was), its arrowhead is chosen and its bend taken away; the note is
    /// dragged, follows its view, is edited in place with a double-click, let go with Esc and removed with Delete, and Undo brings it back.
    /// </summary>
    [Fact]
    public Task SheetNotesWithLeadersArePlacedTypedInPlaceAndEdited()=>Show(async ()=>{var d=await Document((Block,"Block"));return(new TechnicalDrawingWindow(d),d);},async (window,document)=>
    {
        var status=Find<TextBlock>(window,"Status");var views=Find<ListBox>(window,"ViewList");
        await Press(Find<Button>(window,"AddSheetButton"));await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1);await HiddenDesktop.Settle(100);
        var viewId=Guid.NewGuid();
        await document.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(OnlySheet(document).Id,viewId,"Top",DrawingViewKind.Top,new(150,100),1));
        await Until(()=>OnlySheet(document).Views.Length==1);await HiddenDesktop.Settle();
        Point2d Page(double x,double y)=>DrawingViewMap.Create(OnlySheet(document).Views.Single())!.ToPage(new(x,y));

        // Note, a click, the text typed in place and Enter.
        var panel=Find<StackPanel>(window,"NotePanel");var editor=Find<TextBox>(window,"NoteEditor");
        Assert.Equal(Visibility.Collapsed,panel.Visibility);
        await Press(Find<Button>(window,"NoteButton"));Assert.Equal(Strings.DrawingNotePlaceHint,status.Text);
        await ClickPaper(window,new(230,50));await HiddenDesktop.Settle();
        Assert.Equal(Visibility.Visible,editor.Visibility);Assert.Equal(Strings.DrawingNoteTypeHint,status.Text);
        Assert.Equal(Visibility.Visible,panel.Visibility);Assert.Equal(Visibility.Collapsed,Find<TextBox>(window,"NoteText").Visibility);
        Assert.Equal("3.5",Find<TextBox>(window,"NoteHeight").Text);
        editor.Text="2 HOLES"+Environment.NewLine+"⌀5 THRU";await SendKey(editor,Key.Enter);
        await Until(()=>OnlySheet(document).SheetNotes.Length==1,()=>status.Text);
        var note=OnlySheet(document).SheetNotes[0];
        Assert.Equal("2 HOLES\n⌀5 THRU",note.Text);Assert.Equal(new Point2d(230,50),note.PositionMm);Assert.Equal(3.5,note.TextHeightMm);
        Assert.Equal(Visibility.Collapsed,editor.Visibility);Assert.Equal(Visibility.Visible,Find<TextBox>(window,"NoteText").Visibility);

        // A symbol into the text, a height and a border, each one step.
        var text=Find<TextBox>(window,"NoteText");text.CaretIndex=text.Text.Length;
        await Press(Find<WrapPanel>(window,"NoteSymbols").Children.OfType<Button>().Single(b=>(string)b.Content=="±"));
        await Until(()=>OnlySheet(document).SheetNotes[0].Text=="2 HOLES\n⌀5 THRU±",()=>status.Text);
        var height=Find<TextBox>(window,"NoteHeight");Assert.True(height.Focus());Keyboard.Focus(height);height.Text="5";await SendKey(height,Key.Enter);
        await Until(()=>OnlySheet(document).SheetNotes[0].TextHeightMm==5,()=>status.Text);
        Find<ComboBox>(window,"NoteBorder").SelectedIndex=(int)DrawingNoteBorder.Rectangle;
        await Until(()=>OnlySheet(document).SheetNotes[0].Border==DrawingNoteBorder.Rectangle,()=>status.Text);

        // A leader onto the top face, straight (the second click on the note): a dot.
        await Press(Find<Button>(window,"NoteAddLeaderButton"));Assert.Equal(Strings.DrawingLeaderEndHint,status.Text);
        await ClickPaper(window,Page(20,15));await Until(()=>status.Text==Strings.DrawingLeaderBendHint,()=>status.Text);
        await ClickPaper(window,NoteMiddle(OnlySheet(document)));
        await Until(()=>OnlySheet(document).SheetNotes[0].Leaders.Length==1,()=>status.Text);
        var dot=OnlySheet(document).SheetNotes[0].Leaders[0];
        Assert.Equal(DrawingLeaderEnd.Face,dot.End);Assert.Equal(DrawingLeaderArrowhead.Dot,dot.Arrowhead);Assert.Null(dot.BendMm);Assert.Equal(viewId,dot.ViewId);
        // A leader onto the right edge, bent where the second click was: an arrow.
        await Press(Find<Button>(window,"NoteAddLeaderButton"));
        await ClickPaper(window,Page(40,15));await Until(()=>status.Text==Strings.DrawingLeaderBendHint,()=>status.Text);
        await ClickPaper(window,new(205,60));
        await Until(()=>OnlySheet(document).SheetNotes[0].Leaders.Length==2,()=>status.Text);
        var arrow=OnlySheet(document).SheetNotes[0].Leaders[1];
        Assert.Equal(DrawingLeaderEnd.Edge,arrow.End);Assert.Equal(DrawingLeaderArrowhead.FilledArrow,arrow.Arrowhead);Assert.Equal(new Point2d(205,60),arrow.BendMm);
        // Its arrowhead chosen, then its bend taken away.
        Find<ListBox>(window,"NoteLeaderList").SelectedIndex=1;await HiddenDesktop.Settle();
        Find<ComboBox>(window,"NoteArrowhead").SelectedIndex=(int)DrawingLeaderArrowhead.OpenArrow;
        await Until(()=>OnlySheet(document).SheetNotes[0].Leaders[1].Arrowhead==DrawingLeaderArrowhead.OpenArrow,()=>status.Text);
        await Press(Find<Button>(window,"NoteStraightenLeaderButton"));
        await Until(()=>OnlySheet(document).SheetNotes[0].Leaders[1].BendMm is null,()=>status.Text);

        // Dragged; then the view moved takes the note with it.
        var from=NoteMiddle(OnlySheet(document));
        await DragPaper(window,from,new(from.X+10,from.Y+5));
        await Until(()=>Near(OnlySheet(document).SheetNotes[0].PositionMm,new(240,55)),()=>status.Text+" "+OnlySheet(document).SheetNotes[0].PositionMm);
        await DragPaper(window,new(150,100),new(155,100));
        await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,new(155,100)),()=>status.Text);
        Assert.True(Near(OnlySheet(document).SheetNotes[0].PositionMm,new(245,55)));

        // A double-click edits the text in place; Esc lets the note go; a click chooses it again and Delete removes it; Undo brings it back.
        await DoubleClickPaper(window,NoteMiddle(OnlySheet(document)));await HiddenDesktop.Settle();
        Assert.Equal(Visibility.Visible,editor.Visibility);Assert.Equal("2 HOLES"+Environment.NewLine+"⌀5 THRU±",editor.Text);
        editor.Text="EDITED";await SendKey(editor,Key.Enter);
        await Until(()=>OnlySheet(document).SheetNotes[0].Text=="EDITED",()=>status.Text);
        Assert.True(views.Focus());Keyboard.Focus(views);await HiddenDesktop.Settle();
        await SendKey(views,Key.Escape);Assert.Equal(Visibility.Collapsed,panel.Visibility);
        await ClickPaper(window,NoteMiddle(OnlySheet(document)));await HiddenDesktop.Settle();Assert.Equal(Visibility.Visible,panel.Visibility);
        Assert.True(views.Focus());Keyboard.Focus(views);await HiddenDesktop.Settle();
        await SendKey(views,Key.Delete);
        await Until(()=>OnlySheet(document).SheetNotes.IsEmpty,()=>status.Text);Assert.Equal(Visibility.Collapsed,panel.Visibility);
        await document.Session.UndoAsync();await Until(()=>OnlySheet(document).SheetNotes.Length==1);await HiddenDesktop.Settle();
        Assert.Equal(2,OnlySheet(document).SheetNotes[0].Leaders.Length);
    });
}
