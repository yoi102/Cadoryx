using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using MessagePack;

namespace Cadoryx.IO.Sections;

/// <summary>2026-12-10: a sheet note, kept as key 18 of its sheet (<see cref="PackDrawingSheet.Notes"/>).</summary>
[MessagePackObject] public sealed record PackSheetNote([property:Key(0)] Guid Id,[property:Key(1)] string Text,[property:Key(2)] double[] Position,
    [property:Key(3)] double TextHeight,[property:Key(4)] int Border,[property:Key(5)] PackNoteLeader[]? Leaders=null);
/// <summary>2026-12-10: a leader of a sheet note: its view, the face or edge it ends on (as balloons attach), where on it, and how it is drawn.</summary>
[MessagePackObject] public sealed record PackNoteLeader([property:Key(0)] Guid Id,[property:Key(1)] Guid View,[property:Key(2)] PackDrawingAttachment Target,
    [property:Key(3)] int End,[property:Key(4)] double U,[property:Key(5)] double V,[property:Key(6)] double[] Point,[property:Key(7)] int Arrowhead,
    [property:Key(8)] double[]? Bend=null,[property:Key(9)] string? Stale=null);

/// <summary>
/// Reader capability for the notes with leaders of step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (drawings and data): a reader
/// without it would drop the notes of key 18 of a sheet, so it refuses the file. Written as <see cref="ExtendedModelingCapability.DrawingDataVersion"/>.
/// </summary>
public static class DrawingLeaderNotesCapability
{
    public const string Name="cadoryx.drawing-leader-notes.1";
    public static bool Uses(DocumentSnapshot snapshot)=>snapshot.DrawingSheets.Values.Any(s=>!s.SheetNotes.IsDefaultOrEmpty);
}

internal static partial class MessagePackSections
{
    private static PackSheetNote[]? SheetNotes(TechnicalDrawingSheet sheet)=>sheet.SheetNotes.IsDefaultOrEmpty?null:
        [..sheet.SheetNotes.Select(n=>new PackSheetNote(n.Id,n.Text,DrawingPoint(n.PositionMm),n.TextHeightMm,(int)n.Border,
            n.Leaders.IsEmpty?null:[..n.Leaders.Select(l=>new PackNoteLeader(l.Id,l.ViewId,Attachment(l.Target),(int)l.End,l.U,l.V,DrawingPoint(l.PointMm),
                (int)l.Arrowhead,l.BendMm is {} bend?DrawingPoint(bend):null,l.StaleReason))]))];

    private static System.Collections.Immutable.ImmutableArray<DrawingSheetNote> SheetNotes(PackSheetNote[]? notes,DocumentId document)
    {
        if(notes is null)return[];
        if(notes.Length>256||notes.Any(n=>n is null||n.Text is null||n.Leaders is {Length:>DrawingSheetNote.MaximumLeaders}||n.Leaders?.Any(l=>l is null)==true))
            throw new CadMessage("IO.MalformedSheetNotes","Malformed sheet notes.").Corrupt();
        return[..notes.Select(n=>new DrawingSheetNote(n.Id,n.Text,DrawingPoint(n.Position),n.TextHeight,(DrawingNoteBorder)n.Border)
        {
            Leaders=n.Leaders is null?[]:[..n.Leaders.Select(l=>new DrawingNoteLeader(l.Id,l.View,Attachment(l.Target,document),(DrawingLeaderEnd)l.End,l.U,l.V,
                DrawingVector(l.Point),(DrawingLeaderArrowhead)l.Arrowhead,l.Bend is null?null:DrawingPoint(l.Bend),l.Stale))]
        })];
    }
}
