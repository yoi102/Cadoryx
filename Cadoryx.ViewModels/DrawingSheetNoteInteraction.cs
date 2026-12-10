using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-10: sheet notes with leaders on the sheet (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3), shared by the WPF and Avalonia
/// drawing windows. The note tool waits for the click where a note goes (the window then opens the text in place); a note is chosen
/// with a click and dragged to move it; the leader tool takes the click on a view's line, edge or face where the leader ends and then
/// a click where it bends, or on its note (or Enter) for a straight leader; reselecting a leader's end takes one click. Esc stops a tool.
/// </summary>
public sealed partial class DrawingSheetInteraction
{
    private Guid? grabbedNote;
    private Guid? leaderNote,leaderReplacing;
    private DrawingLeaderEndPick? leaderEnd;

    /// <summary>The note chosen on the sheet (its properties are shown), or null.</summary>
    public Guid? SelectedNote {get;set;}
    /// <summary>The leader chosen in the chosen note's list, or null.</summary>
    public Guid? SelectedLeader {get;set;}
    /// <summary>The note the leader tool adds a leader to.</summary>
    public Guid? LeaderNote=>leaderNote;
    /// <summary>Whether the leader tool has its end and waits for the bend (or Enter).</summary>
    public bool HasLeaderEnd=>leaderEnd is not null;

    private string LeaderHint=>leaderEnd is null?Strings.DrawingLeaderEndHint:Strings.DrawingLeaderBendHint;

    private void CancelNotes(){leaderNote=null;leaderReplacing=null;leaderEnd=null;grabbedNote=null;}

    /// <summary>The next click is where a new note goes.</summary>
    public void StartNote(){Cancel();Tool=DrawingSheetTool.Note;}

    /// <summary>Clicks add a leader to <paramref name="note"/>, or with <paramref name="replace"/> pick that leader's end again.</summary>
    public void StartLeader(DrawingSheetNote note,Guid? replace=null)
    {
        if(replace is null&&note.Leaders.Length>=DrawingSheetNote.MaximumLeaders)
            throw CadMessage.Failure("Commands.NoteLeadersMost16",$"A note has at most {DrawingSheetNote.MaximumLeaders} leaders.",DrawingSheetNote.MaximumLeaders);
        Cancel();Tool=DrawingSheetTool.Leader;leaderNote=note.Id;leaderReplacing=replace;SelectedNote=note.Id;
    }

    /// <summary>Enter with the leader's end picked: the leader is straight. Null when there is nothing to finish.</summary>
    public ICadDocumentCommand? FinishLeader(TechnicalDrawingSheet sheet)
    {
        if(Tool!=DrawingSheetTool.Leader||leaderEnd is null)return null;
        var command=MakeLeader(sheet,null);Cancel();return command;
    }

    /// <summary>The arrowhead a new leader gets: a dot on a face (within the outline), an arrow on an edge or a corner (ISO 128-22, ASME Y14.2).</summary>
    public static DrawingLeaderArrowhead DefaultArrowhead(DrawingLeaderEnd end)=>end==DrawingLeaderEnd.Face?DrawingLeaderArrowhead.Dot:DrawingLeaderArrowhead.FilledArrow;

    private ICadDocumentCommand MakeLeader(TechnicalDrawingSheet sheet,Point2d? bend)
    {
        var end=leaderEnd!;var pick=end.Pick;
        var leader=new DrawingNoteLeader(leaderReplacing??Guid.NewGuid(),end.ViewId,pick.Target,pick.End,pick.U,pick.V,pick.Point,DefaultArrowhead(pick.End),bend);
        SelectedLeader=leader.Id;
        return DrawingSheetNoteCommands.AddLeader(sheet.Id,leaderNote!.Value,leader,leaderReplacing is not null);
    }

    private async Task<ICadDocumentCommand?> LeaderClickAsync(TechnicalDrawingSheet sheet,Point2d at,CancellationToken token)
    {
        if(sheet.SheetNotes.All(n=>n.Id!=leaderNote))throw CadMessage.Failure("Commands.SheetNoteMissing","The note is no longer on the sheet.");
        if(leaderEnd is null)
        {
            leaderEnd=await document.PickDrawingLeaderEndOnSheetAsync(sheet.Id,at,token).ConfigureAwait(true);
            // A leader picked again keeps its bend and arrowhead: the end is all that is asked.
            if(leaderReplacing is null)return null;
            var again=MakeLeader(sheet,null);Cancel();return again;
        }
        // The second click bends the leader there; on its own note the leader runs straight.
        var command=MakeLeader(sheet,DrawingSheetNotes.NoteAt(NotesShown(sheet),at)?.Id==leaderNote?null:at);
        Cancel();return command;
    }

    /// <summary>The note under <paramref name="at"/> on the sheet shown, for a press.</summary>
    private Guid? NoteUnder(TechnicalDrawingSheet sheet,Point2d at)=>DrawingSheetNotes.NoteAt(NotesShown(sheet),at)?.Id;
    /// <summary>2026-12-10: the sheet with its notes' property links resolved, as they are drawn, for hitting and framing a note by the text it shows.</summary>
    public TechnicalDrawingSheet NotesShown(TechnicalDrawingSheet sheet)=>DrawingPropertyText.WithResolvedNotes(document.Session.Snapshot,sheet,document.FileStem);

    private TechnicalDrawingSheet ShownNote(TechnicalDrawingSheet sheet,Point2d delta)=>grabbedNote is not {} id?sheet:
        sheet with{SheetNotes=[..sheet.SheetNotes.Select(n=>n.Id==id?n with{PositionMm=new(n.PositionMm.X+delta.X,n.PositionMm.Y+delta.Y)}:n)]};

    private ICadDocumentCommand? MoveNote(TechnicalDrawingSheet sheet,Guid id,Point2d delta)=>
        sheet.SheetNotes.FirstOrDefault(n=>n.Id==id) is {} note?DrawingSheetNoteCommands.MoveNote(sheet.Id,id,new(note.PositionMm.X+delta.X,note.PositionMm.Y+delta.Y)):null;

    /// <summary>The chosen note framed, and while a leader is being made, the line from where it ends to the pointer.</summary>
    private void NotePreview(TechnicalDrawingSheet sheet,ImmutableArray<DrawingPageLine>.Builder lines)
    {
        if(SelectedNote is {} id&&NotesShown(sheet) is var shown&&shown.SheetNotes.FirstOrDefault(n=>n.Id==id) is {} note)
        {
            var outline=DrawingSheetNotes.Box(shown,note);double left=outline.Left-1.5,top=outline.Top-1.5,right=outline.Right+1.5,bottom=outline.Bottom+1.5;
            lines.Add(new(new(left,top),new(right,top),true,.18));lines.Add(new(new(right,top),new(right,bottom),true,.18));
            lines.Add(new(new(right,bottom),new(left,bottom),true,.18));lines.Add(new(new(left,bottom),new(left,top),true,.18));
        }
        if(Tool!=DrawingSheetTool.Leader||leaderEnd is not {} end||pointer is not {} at)return;
        var probe=new DrawingNoteLeader(Guid.Empty,end.ViewId,end.Pick.Target,end.Pick.End,end.Pick.U,end.Pick.V,end.Pick.Point,DrawingLeaderArrowhead.None);
        if(DrawingSheetNotes.Anchor(sheet,probe) is {} anchor)
        {
            lines.Add(new(anchor,at,false,.25));
            lines.Add(new(new(anchor.X-1,anchor.Y),new(anchor.X+1,anchor.Y),false,.35));lines.Add(new(new(anchor.X,anchor.Y-1),new(anchor.X,anchor.Y+1),false,.35));
        }
    }
}
