using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Tests.Ava.Dialogs;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Ava.Drawings;

public sealed partial class DrawingWindowTests
{
    private static Point2d NoteMiddle(TechnicalDrawingSheet sheet)=>DrawingSheetNotes.Box(sheet,sheet.SheetNotes.Single()).Centre;

    /// <summary>
    /// 2026-12-10 (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3, as Cadoryx.Tests.Window's SheetNotesWithLeadersArePlacedTypedInPlaceAndEdited):
    /// a note is placed with a click and typed in place, Shift+Enter starts a new line and Enter keeps it; its text, symbols, height and
    /// border are edited in the Annotation tab; a leader ends on a face (dot) or on an edge (arrow, bent where the second click was), its
    /// arrowhead is chosen and its bend taken away; the note is dragged, follows its view, is edited in place with a double-click, let go
    /// with Esc and removed with Delete, and Undo brings it back.
    /// </summary>
    [AvaloniaFact]
    public async Task SheetNotesWithLeadersArePlacedTypedInPlaceAndEdited()
    {
        using var data=new TestUserData();
        var (services,window,_,document,drawing)=await OpenAsync();
        try
        {
            Press(drawing.AddSheetButton);
            await Until(()=>document.Session.Snapshot.DrawingSheets.Count==1,drawing);
            var viewId=Guid.NewGuid();
            await document.Session.ExecuteAsync(TechnicalDrawingCommands.AddView(OnlySheet(document).Id,viewId,"Top",DrawingViewKind.Top,new(150,100),1));
            await Until(()=>OnlySheet(document).Views.Length==1,drawing);
            Point2d Page(double x,double y)=>DrawingViewMap.Create(OnlySheet(document).Views.Single())!.ToPage(new(x,y));

            // Note, a click, the text typed in place: Shift+Enter starts a new line, Enter keeps it.
            Assert.False(drawing.NotePanel.IsVisible);
            Press(drawing.NoteButton);Assert.Equal(Strings.DrawingNotePlaceHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(new(230,50));Render();
            Assert.True(drawing.NoteEditor.IsVisible);Assert.Equal(Strings.DrawingNoteTypeHint,drawing.Status.Text);
            Assert.True(drawing.NotePanel.IsVisible);Assert.False(drawing.NoteText.IsVisible);Assert.Equal("3.5",drawing.NoteHeight.Text);
            drawing.NoteEditor.Text="2 HOLES";drawing.NoteEditor.CaretIndex=7;
            Ui.Key(drawing.NoteEditor,Key.Enter,RawInputModifiers.Shift);
            Assert.Equal("2 HOLES\n",drawing.NoteEditor.Text);Assert.Empty(OnlySheet(document).SheetNotes);
            drawing.NoteEditor.Text+="⌀5 THRU";Ui.Key(drawing.NoteEditor,Key.Enter);
            await Until(()=>OnlySheet(document).SheetNotes.Length==1,drawing);
            var note=OnlySheet(document).SheetNotes[0];
            Assert.Equal("2 HOLES\n⌀5 THRU",note.Text);Assert.Equal(new Point2d(230,50),note.PositionMm);Assert.Equal(3.5,note.TextHeightMm);
            Assert.False(drawing.NoteEditor.IsVisible);Assert.True(drawing.NoteText.IsVisible);

            // A symbol into the text, a height and a border, each one step.
            drawing.NoteText.CaretIndex=drawing.NoteText.Text!.Length;
            Press(drawing.NoteSymbols.Children.OfType<Button>().Single(b=>(string?)b.Content=="±"));
            await Until(()=>OnlySheet(document).SheetNotes[0].Text=="2 HOLES\n⌀5 THRU±",drawing);
            drawing.NoteHeight.Focus();Dispatcher.UIThread.RunJobs();drawing.NoteHeight.Text="5";Ui.Key(drawing.NoteHeight,Key.Enter);
            await Until(()=>OnlySheet(document).SheetNotes[0].TextHeightMm==5,drawing);
            drawing.NoteBorder.SelectedIndex=(int)DrawingNoteBorder.Rectangle;
            await Until(()=>OnlySheet(document).SheetNotes[0].Border==DrawingNoteBorder.Rectangle,drawing);

            // A leader onto the top face, straight (the second click on the note): a dot.
            Press(drawing.NoteAddLeaderButton);Assert.Equal(Strings.DrawingLeaderEndHint,drawing.Status.Text);
            await drawing.ClickPaperAsync(Page(20,15));await Until(()=>drawing.Status.Text==Strings.DrawingLeaderBendHint,drawing);
            await drawing.ClickPaperAsync(NoteMiddle(OnlySheet(document)));
            await Until(()=>OnlySheet(document).SheetNotes[0].Leaders.Length==1,drawing);
            var dot=OnlySheet(document).SheetNotes[0].Leaders[0];
            Assert.Equal(DrawingLeaderEnd.Face,dot.End);Assert.Equal(DrawingLeaderArrowhead.Dot,dot.Arrowhead);Assert.Null(dot.BendMm);Assert.Equal(viewId,dot.ViewId);
            // A leader onto the right edge, bent where the second click was: an arrow.
            Press(drawing.NoteAddLeaderButton);
            await drawing.ClickPaperAsync(Page(40,15));await Until(()=>drawing.Status.Text==Strings.DrawingLeaderBendHint,drawing);
            await drawing.ClickPaperAsync(new(205,60));
            await Until(()=>OnlySheet(document).SheetNotes[0].Leaders.Length==2,drawing);
            var arrow=OnlySheet(document).SheetNotes[0].Leaders[1];
            Assert.Equal(DrawingLeaderEnd.Edge,arrow.End);Assert.Equal(DrawingLeaderArrowhead.FilledArrow,arrow.Arrowhead);Assert.Equal(new Point2d(205,60),arrow.BendMm);
            // The filled arrowhead and the dot are drawn on the sheet.
            Assert.Equal(2,Assert.IsType<Cadoryx.Ava.Controls.DrawingSheetCanvas>(drawing.PaperHost.Child).Page!.Fills.Length);
            // Its arrowhead chosen, then its bend taken away.
            drawing.NoteLeaderList.SelectedIndex=1;Dispatcher.UIThread.RunJobs();
            drawing.NoteArrowhead.SelectedIndex=(int)DrawingLeaderArrowhead.OpenArrow;
            await Until(()=>OnlySheet(document).SheetNotes[0].Leaders[1].Arrowhead==DrawingLeaderArrowhead.OpenArrow,drawing);
            Press(drawing.NoteStraightenLeaderButton);
            await Until(()=>OnlySheet(document).SheetNotes[0].Leaders[1].BendMm is null,drawing);

            // Dragged; then the view moved takes the note with it.
            var from=NoteMiddle(OnlySheet(document));
            await drawing.DragPaperAsync(from,new(from.X+10,from.Y+5));
            await Until(()=>Near(OnlySheet(document).SheetNotes[0].PositionMm,new(240,55)),drawing);
            await drawing.DragPaperAsync(new(150,100),new(155,100));
            await Until(()=>Near(OnlySheet(document).Views[0].CenterMm,new(155,100)),drawing);
            Assert.True(Near(OnlySheet(document).SheetNotes[0].PositionMm,new(245,55)));

            // A double-click edits the text in place; Esc lets the note go; a click chooses it again and Delete removes it; Undo brings it back.
            await drawing.DoubleClickPaperAsync(NoteMiddle(OnlySheet(document)));Render();
            Assert.True(drawing.NoteEditor.IsVisible);Assert.Equal("2 HOLES\n⌀5 THRU±",drawing.NoteEditor.Text);
            drawing.NoteEditor.Text="EDITED";Ui.Key(drawing.NoteEditor,Key.Enter);
            await Until(()=>OnlySheet(document).SheetNotes[0].Text=="EDITED",drawing);
            Ui.Key(drawing.ViewList,Key.Escape);Assert.False(drawing.NotePanel.IsVisible);
            await drawing.ClickPaperAsync(NoteMiddle(OnlySheet(document)));Render();Assert.True(drawing.NotePanel.IsVisible);
            Ui.Key(drawing.ViewList,Key.Delete);
            await Until(()=>OnlySheet(document).SheetNotes.IsEmpty,drawing);Assert.False(drawing.NotePanel.IsVisible);
            await document.Session.UndoAsync();await Until(()=>OnlySheet(document).SheetNotes.Length==1,drawing);
            Assert.Equal(2,OnlySheet(document).SheetNotes[0].Leaders.Length);
        }
        finally{await CloseAsync(services,window,drawing);}
    }
}
