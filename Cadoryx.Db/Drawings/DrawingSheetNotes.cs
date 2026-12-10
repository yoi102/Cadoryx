using System.Collections.Immutable;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;

namespace Cadoryx.Db.Drawings;

/// <summary>2026-12-10: the frame drawn round the text of a sheet note.</summary>
public enum DrawingNoteBorder { None,Rectangle,Circle }
/// <summary>
/// 2026-12-10: how a leader ends on the model (ISO 128-22, ASME Y14.2): an arrow on an outline or edge, a dot within the face it
/// points at, or nothing.
/// </summary>
public enum DrawingLeaderArrowhead { FilledArrow,OpenArrow,Dot,None }
/// <summary>2026-12-10: what of the model a leader ends on: a vertex (one end of an edge), a point along an edge, a point within a face.</summary>
public enum DrawingLeaderEnd { Vertex,Edge,Face }

/// <summary>
/// 2026-12-10: one leader of a sheet note. It ends on the face or edge <see cref="Target"/> of a part drawn in view
/// <see cref="ViewId"/>, attached as balloons are (the BRep topology and, after the model changes, its history): at an end of the
/// edge (<see cref="U"/> 0 or 1), at the fraction <see cref="U"/> of the edge's parameter range, or at the fractions
/// <see cref="U"/> and <see cref="V"/> of the face's parameter ranges. <see cref="PointMm"/> is that point in the body's own
/// coordinates as the kernel last evaluated it on the BRep; the drawing refresh evaluates it again, and a leader whose geometry
/// is gone, or whose point is no longer on its face, keeps its last point and is stale (<see cref="StaleReason"/>, one of
/// <see cref="DrawingSheetNotes.StaleMessages"/>). <see cref="BendMm"/> is an optional bend on the sheet.
/// </summary>
public sealed record DrawingNoteLeader(Guid Id,Guid ViewId,DrawingTopologyReference Target,DrawingLeaderEnd End,double U,double V,
    Vector3d PointMm,DrawingLeaderArrowhead Arrowhead,Point2d? BendMm=null,string? StaleReason=null)
{
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||ViewId==Guid.Empty||Target is null||!Enum.IsDefined(End)||!Enum.IsDefined(Arrowhead)||
           !double.IsFinite(U)||!double.IsFinite(V)||U is <0 or >1||V is <0 or >1||
           End==DrawingLeaderEnd.Vertex&&U is not (0 or 1)||End!=DrawingLeaderEnd.Face&&V!=0||
           (End==DrawingLeaderEnd.Face)!=(Target.Kind==TopologyKind.Face)||
           BendMm is {} bend&&(!double.IsFinite(bend.X)||!double.IsFinite(bend.Y)||Math.Abs(bend.X)>1e6||Math.Abs(bend.Y)>1e6)||
           StaleReason is {Length:0 or >2048})
            throw CadMessage.Failure("Db.InvalidNoteLeader","Invalid note leader.");
        Target.Validate(document);PointMm.Validate();
    }
}

/// <summary>
/// 2026-12-10: a note placed on the sheet (not a note of the template): lines of text <see cref="TextHeightMm"/> high (the height
/// of a capital, as ISO 3098 gives lettering), its top left corner at <see cref="PositionMm"/>, with an optional border and any
/// number of leaders to the model. A note with leaders hangs on the view of its first leader and moves with it.
/// </summary>
public sealed record DrawingSheetNote(Guid Id,string Text,Point2d PositionMm,double TextHeightMm,DrawingNoteBorder Border=DrawingNoteBorder.None)
{
    public const int MaximumLength=2000;
    public const int MaximumLines=32;
    public const int MaximumLeaders=16;
    public const double MinimumTextHeightMm=1.8;
    public const double MaximumTextHeightMm=20;
    public ImmutableArray<DrawingNoteLeader> Leaders {get;init;}=[];
    /// <summary>The view the note hangs on (that of its first leader), or null for a note without leaders.</summary>
    public Guid? ViewId=>Leaders.IsDefaultOrEmpty?null:Leaders[0].ViewId;
    public bool IsStale=>!Leaders.IsDefaultOrEmpty&&Leaders.Any(l=>l.StaleReason is not null);
    public void Validate(DocumentId document)
    {
        if(Id==Guid.Empty||Text is null||!Enum.IsDefined(Border)||!double.IsFinite(TextHeightMm)||
           TextHeightMm is <MinimumTextHeightMm or >MaximumTextHeightMm||!double.IsFinite(PositionMm.X)||!double.IsFinite(PositionMm.Y)||
           Leaders.IsDefault||Leaders.Length>MaximumLeaders)
            throw CadMessage.Failure("Db.InvalidSheetNote","Invalid sheet note.");
        DrawingSheetNotes.CheckText(Text);
        var ids=new HashSet<Guid>();
        foreach(var leader in Leaders)
        {
            (leader??throw CadMessage.Failure("Db.InvalidNoteLeader","Invalid note leader.")).Validate(document);
            if(!ids.Add(leader.Id))throw CadMessage.Failure("Db.InvalidNoteLeader","Invalid note leader.");
        }
    }
}

/// <summary>
/// 2026-12-10: the rules and the drawing of sheet notes (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3): the text a note shows, its
/// size on the sheet, where its leaders meet it and how a note follows its view.
/// </summary>
public static class DrawingSheetNotes
{
    /// <summary>The short horizontal line at the text where a leader meets it (ASME Y14.2 shoulder).</summary>
    public const double ShoulderMm=3;
    /// <summary>The space between the text and a leader or border.</summary>
    public const double GapMm=1;
    public const double ArrowLengthMm=2.5;
    /// <summary>Half the opening of an arrowhead: ISO 128-22 arrowheads open 15° to 90°; 30° in all is the usual one.</summary>
    public const double ArrowHalfAngleDegrees=15;
    public const double DotRadiusMm=.5;
    /// <summary>Leaders and borders are thin lines (ISO 128-20 type 01.1).</summary>
    public const double LineWidthMm=.25;
    /// <summary>A capital is about 0.7 of the font size; the label of a note is the font size.</summary>
    public const double CapitalToFont=.7;
    /// <summary>Baseline to baseline, in capital heights.</summary>
    public const double LinePitch=1.6;
    /// <summary>
    /// The symbols the note editors offer: diameter, plus-minus, degree, arc, square, perpendicular, counterbore, countersink,
    /// depth and angle. Each has a glyph in the fonts the PDF embeds (Segoe UI and Segoe UI Symbol); DXF writes them as \U+ escapes.
    /// </summary>
    public static readonly ImmutableArray<string> Symbols=["⌀","±","°","⌒","□","⊥","⌴","⌵","↧","∠"];

    /// <summary>The reasons a leader is stale for; the text is stored, the key translates it.</summary>
    public static readonly CadMessage GeometryGone=new CadMessage("Db.NoteLeaderGeometryGone","The model geometry this leader ends on is gone; pick the leader's end again or remove the leader.");
    public static readonly CadMessage PointLeftFace=new CadMessage("Db.NoteLeaderPointLeftFace","The leader's point is no longer on its face; pick the leader's end again or remove the leader.");
    public static readonly CadMessage ViewStale=new CadMessage("Db.NoteLeaderViewStale","The view this leader ends in is out of date; refresh the drawing.");
    public static ImmutableArray<CadMessage> StaleMessages=>[GeometryGone,PointLeftFace,ViewStale];
    /// <summary>The message of a stored stale reason (to show it in the language of the interface), or null for another text.</summary>
    public static CadMessage? StaleMessage(string? reason)=>reason is null?null:StaleMessages.FirstOrDefault(m=>m.Text==reason);

    /// <summary>The usual lettering height: 3.5 mm in ISO and GB drawings, 3 mm (0.12 in) in ASME ones.</summary>
    public static double DefaultTextHeightMm(DrawingStandard standard)=>standard==DrawingStandard.ASME?3:3.5;

    /// <summary>
    /// The text the note shows on the sheet and in every output: its own text. Its property links ($PRP:"Part number") are resolved
    /// before the sheet is laid out, by <see cref="DrawingPropertyText.WithResolvedNotes"/>.
    /// </summary>
    public static string ShownText(TechnicalDrawingSheet sheet,DrawingSheetNote note)=>note.Text;

    /// <summary>One line feed between lines, whatever the text came with.</summary>
    public static string Normalize(string text)=>(text??"").Replace("\r\n","\n").Replace('\r','\n');
    public static void CheckText(string text)
    {
        if(string.IsNullOrWhiteSpace(text))throw CadMessage.Failure("Db.SheetNoteNeedsText","A note needs some text.");
        if(text.Length>DrawingSheetNote.MaximumLength||text.Split('\n').Length>DrawingSheetNote.MaximumLines||text.Any(c=>char.IsControl(c)&&c!='\n'))
            throw CadMessage.Failure("Db.SheetNoteTextTooLong","A note holds at most 32 lines and 2000 characters of printable text.",DrawingSheetNote.MaximumLines,DrawingSheetNote.MaximumLength);
    }

    public static string[] Lines(string text)=>Normalize(text).Split('\n');
    /// <summary>The width a line takes, estimated from its characters: about 0.6 of the font size each, a whole one for CJK.</summary>
    public static double Width(string line,double fontMm)=>line.EnumerateRunes().Sum(r=>r.Value>=0x2E80?fontMm:fontMm*.6);

    /// <summary>Where a note's text, and its border, lie on the sheet.</summary>
    public readonly record struct NoteBox(double Left,double Top,double Right,double Bottom,double FontMm,double FirstMiddle,double LastMiddle)
    {
        public Point2d Centre=>new((Left+Right)/2,(Top+Bottom)/2);
    }
    public static NoteBox Box(TechnicalDrawingSheet sheet,DrawingSheetNote note)
    {
        var lines=Lines(ShownText(sheet,note));double h=note.TextHeightMm,font=h/CapitalToFont;
        double width=Math.Max(h,lines.Max(l=>Width(l,font)));
        double left=note.PositionMm.X,top=note.PositionMm.Y,bottom=top+h+(lines.Length-1)*LinePitch*h+.35*h;
        return new(left,top,left+width,bottom,font,top+h/2,top+h/2+(lines.Length-1)*LinePitch*h);
    }
    /// <summary>The outline a click selects the note by: the border, or the text with a small margin.</summary>
    public static (Point2d Min,Point2d Max) Outline(TechnicalDrawingSheet sheet,DrawingSheetNote note)
    {
        var box=Box(sheet,note);
        switch(note.Border)
        {
            case DrawingNoteBorder.Rectangle:
            {
                double pad=Padding(note);return(new(box.Left-pad,box.Top-pad),new(box.Right+pad,box.Bottom+pad));
            }
            case DrawingNoteBorder.Circle:
            {
                double r=Radius(box,note);var c=box.Centre;return(new(c.X-r,c.Y-r),new(c.X+r,c.Y+r));
            }
            default:return(new(box.Left-GapMm,box.Top-GapMm),new(box.Right+GapMm,box.Bottom+GapMm));
        }
    }
    private static double Padding(DrawingSheetNote note)=>Math.Max(GapMm,.5*note.TextHeightMm);
    private static double Radius(NoteBox box,DrawingSheetNote note)=>double.Hypot(box.Right-box.Left,box.Bottom-box.Top)/2+GapMm;

    /// <summary>The note under a point of the sheet, the one drawn last first.</summary>
    public static DrawingSheetNote? NoteAt(TechnicalDrawingSheet sheet,Point2d at)
    {
        for(int i=sheet.SheetNotes.Length-1;i>=0;i--)
        {
            var (min,max)=Outline(sheet,sheet.SheetNotes[i]);
            if(at.X>=min.X-.5&&at.X<=max.X+.5&&at.Y>=min.Y-.5&&at.Y<=max.Y+.5)return sheet.SheetNotes[i];
        }
        return null;
    }

    /// <summary>
    /// Where a leader that comes from <paramref name="from"/> meets the note: on the side it comes from, at the middle of the first
    /// line on the left and of the last line on the right (ASME Y14.2), on the border when there is one; and the end of the shoulder.
    /// </summary>
    public static (Point2d Attach,Point2d Shoulder) Attachment(TechnicalDrawingSheet sheet,DrawingSheetNote note,Point2d from)
    {
        var box=Box(sheet,note);bool left=from.X<box.Centre.X;double side=left?-1:1;Point2d attach;
        switch(note.Border)
        {
            case DrawingNoteBorder.Circle:
            {
                double r=Radius(box,note);var c=box.Centre;attach=new(c.X+side*r,c.Y);break;
            }
            case DrawingNoteBorder.Rectangle:
            {
                double pad=Padding(note);attach=new(left?box.Left-pad:box.Right+pad,left?box.FirstMiddle:box.LastMiddle);break;
            }
            default:attach=new(left?box.Left-GapMm:box.Right+GapMm,left?box.FirstMiddle:box.LastMiddle);break;
        }
        return(attach,new(attach.X+side*ShoulderMm,attach.Y));
    }

    /// <summary>The page point a leader ends at in its view, or null when the view or its part is not drawn.</summary>
    public static Point2d? Anchor(TechnicalDrawingSheet sheet,DrawingNoteLeader leader)
    {
        var view=sheet.Views.FirstOrDefault(v=>v.Id==leader.ViewId);if(view is null||DrawingViewMap.Create(view) is not {} map)return null;
        // A stale leader whose body was replaced is drawn at its last point on what its occurrence now shows.
        var source=view.Sources.FirstOrDefault(s=>s.Path.Equals(leader.Target.Path)&&s.Body==leader.Target.BodyId)??
            (leader.StaleReason is null?null:view.Sources.FirstOrDefault(s=>s.Path.Equals(leader.Target.Path))??view.Sources.FirstOrDefault());if(source is null)return null;
        var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.FirstOrDefault(v=>v.Id==view.ParentView):view;if(projection is null)return null;
        return map.ToPage(DrawingPageLayout.ProjectDatum(projection,source.WorldTransform.Apply(leader.PointMm)));
    }

    /// <summary>
    /// A sheet after its views moved: each note that hangs on a view (one with leaders) moves with it, bends and all, by as much
    /// as the view's middle moved; notes without leaders stay where they are.
    /// </summary>
    public static TechnicalDrawingSheet FollowViews(TechnicalDrawingSheet before,TechnicalDrawingSheet after)
    {
        if(after.SheetNotes.IsDefaultOrEmpty)return after;
        bool moved=false;
        var notes=after.SheetNotes.Select(note=>
        {
            if(note.ViewId is not {} id||before.Views.FirstOrDefault(v=>v.Id==id) is not {} old||after.Views.FirstOrDefault(v=>v.Id==id) is not {} now||
               old.CenterMm==now.CenterMm)return note;
            moved=true;return Moved(note,new(now.CenterMm.X-old.CenterMm.X,now.CenterMm.Y-old.CenterMm.Y));
        }).ToImmutableArray();
        return moved?after with{SheetNotes=notes}:after;
    }
    public static DrawingSheetNote Moved(DrawingSheetNote note,Point2d delta)=>note with
    {
        PositionMm=new(note.PositionMm.X+delta.X,note.PositionMm.Y+delta.Y),
        Leaders=[..note.Leaders.Select(l=>l.BendMm is {} bend?l with{BendMm=new(bend.X+delta.X,bend.Y+delta.Y)}:l)]
    };

    /// <summary>A sheet without the leaders that end in <paramref name="viewId"/> (a view being deleted); the notes stay.</summary>
    public static TechnicalDrawingSheet WithoutView(TechnicalDrawingSheet sheet,Guid viewId)=>sheet.SheetNotes.IsDefaultOrEmpty||!sheet.SheetNotes.Any(n=>n.Leaders.Any(l=>l.ViewId==viewId))?sheet:
        sheet with{SheetNotes=[..sheet.SheetNotes.Select(n=>n with{Leaders=[..n.Leaders.Where(l=>l.ViewId!=viewId)]})]};

    /// <summary>The checks of <see cref="TechnicalDrawingSheet.Validate"/> for the sheet's notes.</summary>
    internal static void Validate(TechnicalDrawingSheet sheet,DocumentId document,HashSet<Guid> views,HashSet<Guid> annotations)
    {
        if(sheet.SheetNotes.IsDefault||sheet.SheetNotes.Length>256)throw CadMessage.Failure("Db.InvalidSheetNote","Invalid sheet note.");
        foreach(var note in sheet.SheetNotes)
        {
            (note??throw CadMessage.Failure("Db.InvalidSheetNote","Invalid sheet note.")).Validate(document);
            if(!annotations.Add(note.Id)||note.Leaders.Any(l=>!views.Contains(l.ViewId)||!annotations.Add(l.Id)))
                throw CadMessage.Failure("Db.InvalidSheetNote","Invalid sheet note.");
            if(note.PositionMm.X<0||note.PositionMm.Y<0||note.PositionMm.X>sheet.WidthMm||note.PositionMm.Y>sheet.HeightMm)
                throw CadMessage.Failure("Db.SheetNoteOffSheet","Place the note on the sheet.");
        }
    }
}
