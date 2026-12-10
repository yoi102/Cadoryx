using System.Globalization;
using Cadoryx.Db.Drawings;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>2026-12-10: a border a sheet note can have, with its name in the interface's language.</summary>
public sealed record DrawingNoteBorderOption(DrawingNoteBorder Border,string Name);
/// <summary>2026-12-10: an arrowhead a note's leader can end in, with its name.</summary>
public sealed record DrawingLeaderArrowheadOption(DrawingLeaderArrowhead Arrowhead,string Name);
/// <summary>2026-12-10: a leader of the chosen note as its list shows it.</summary>
public sealed record DrawingLeaderRow(Guid Id,string Name);

/// <summary>
/// 2026-12-10: what the note fields of both drawing windows offer (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3): the borders, the
/// arrowheads, the rows of a note's leaders, and the symbols put into a note's text.
/// </summary>
public static class DrawingNoteOptions
{
    public static IReadOnlyList<DrawingNoteBorderOption> Borders=>
    [
        new(DrawingNoteBorder.None,Strings.DrawingNoteBorderNone),
        new(DrawingNoteBorder.Rectangle,Strings.DrawingNoteBorderRectangle),
        new(DrawingNoteBorder.Circle,Strings.DrawingNoteBorderCircle)
    ];
    public static IReadOnlyList<DrawingLeaderArrowheadOption> Arrowheads=>
    [
        new(DrawingLeaderArrowhead.FilledArrow,Strings.DrawingArrowheadFilledArrow),
        new(DrawingLeaderArrowhead.OpenArrow,Strings.DrawingArrowheadOpenArrow),
        new(DrawingLeaderArrowhead.Dot,Strings.DrawingArrowheadDot),
        new(DrawingLeaderArrowhead.None,Strings.DrawingArrowheadNone)
    ];
    /// <summary>The symbols offered for a note's text: each is drawn by the sheet's fonts and written by every output (<see cref="DrawingSheetNotes.Symbols"/>).</summary>
    public static IReadOnlyList<string> Symbols=>DrawingSheetNotes.Symbols;

    /// <summary>"Leader 1: on a face", with "out of date" after a stale one.</summary>
    public static IReadOnlyList<DrawingLeaderRow> Leaders(DrawingSheetNote note)=>
    [
        ..note.Leaders.Select((leader,index)=>new DrawingLeaderRow(leader.Id,
            string.Format(CultureInfo.CurrentCulture,Strings.DrawingLeaderItem,index+1,leader.End switch
            {
                DrawingLeaderEnd.Face=>Strings.DrawingLeaderOnFace,
                DrawingLeaderEnd.Edge=>Strings.DrawingLeaderOnEdge,
                _=>Strings.DrawingLeaderOnVertex
            })+(leader.StaleReason is null?"":" · "+Strings.DrawingLeaderStale)))
    ];

    /// <summary>Why the first out-of-date leader on the sheet is out of date, in the interface's language; null when none is.</summary>
    public static string? StaleText(TechnicalDrawingSheet sheet)=>sheet.SheetNotes.SelectMany(n=>n.Leaders).FirstOrDefault(l=>l.StaleReason is not null)?.StaleReason is {} reason?
        DrawingSheetNotes.StaleMessage(reason) is {} message?CadMessageText.Of(message):reason:null;

    /// <summary>The text with <paramref name="symbol"/> put in at <paramref name="caret"/> (kept within the text), and the caret after it.</summary>
    public static (string Text,int Caret) Insert(string? text,int caret,string symbol)
    {
        text??="";caret=Math.Clamp(caret,0,text.Length);
        return(text.Insert(caret,symbol),caret+symbol.Length);
    }

    /// <summary>The text height typed in a field, in millimetres, or the reason it is refused.</summary>
    public static double TextHeight(string? typed)
    {
        if(!double.TryParse(typed,NumberStyles.Float,CultureInfo.CurrentCulture,out var height)||!double.IsFinite(height)||
           height<DrawingSheetNote.MinimumTextHeightMm||height>DrawingSheetNote.MaximumTextHeightMm)
            throw Cadoryx.Db.CadMessage.Failure("Ui.NoteTextHeightRange",
                $"Enter a text height from {DrawingSheetNote.MinimumTextHeightMm} to {DrawingSheetNote.MaximumTextHeightMm} mm.",
                DrawingSheetNote.MinimumTextHeightMm,DrawingSheetNote.MaximumTextHeightMm);
        return height;
    }
}
