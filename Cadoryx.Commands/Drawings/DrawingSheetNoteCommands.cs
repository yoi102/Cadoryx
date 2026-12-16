using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Abstractions.Drawings;

namespace Cadoryx.Commands.Drawings;

/// <summary>2026-12-10: where a click on a view puts a leader's end: the view and the kernel's pick there.</summary>
public sealed record DrawingLeaderEndPick(Guid ViewId,DrawingLeaderPick Pick);

/// <summary>
/// 2026-12-10: sheet notes with leaders (docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 3). A note is placed, edited, moved and deleted
/// as one command each; a leader's end is picked on a view of the sheet (<see cref="PickLeaderEndAsync"/>), proved on the BRep
/// when it is added, and followed by the drawing refresh (<see cref="RefreshAsync"/>) as the model changes.
/// </summary>
public static class DrawingSheetNoteCommands
{
    private static (TechnicalDrawingSheet Sheet,int Index) Find(DocumentSnapshot document,Guid sheetId,Guid noteId)
    {
        if(!document.DrawingSheets.TryGetValue(sheetId,out var sheet))throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");
        int index=sheet.SheetNotes.FindIndex(n=>n.Id==noteId);
        if(index<0)throw CadMessage.Failure("Commands.SheetNoteMissing","The note is no longer on the sheet.");
        return(sheet,index);
    }
    private static DocumentSnapshot With(DocumentSnapshot document,TechnicalDrawingSheet sheet)
    {
        sheet.Validate(document.Id);return document with{DrawingSheets=document.DrawingSheets.SetItem(sheet.Id,sheet)};
    }

    /// <summary>A note without leaders at <paramref name="position"/> (its top left corner).</summary>
    public static ICadDocumentCommand AddNote(Guid sheetId,Guid noteId,string text,Point2d position,double textHeightMm,DrawingNoteBorder border=DrawingNoteBorder.None)=>
        new EditDocumentCommand(CommandText.Of("DrawingAddNoteStep","Add sheet note"),document=>
        {
            if(!document.DrawingSheets.TryGetValue(sheetId,out var sheet))throw CadMessage.Failure("Commands.DrawingSheetMissing","The drawing sheet is missing.");
            if(sheet.SheetNotes.Any(n=>n.Id==noteId))throw CadMessage.Failure("Commands.SheetNoteMissing","The note is no longer on the sheet.");
            var note=new DrawingSheetNote(noteId,DrawingSheetNotes.Normalize(text),position,textHeightMm,border);note.Validate(document.Id);
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.Add(note)});
        });

    /// <summary>The text, height and border of a note; nothing changes when they are the same.</summary>
    public static ICadDocumentCommand EditNote(Guid sheetId,Guid noteId,string text,double textHeightMm,DrawingNoteBorder border)=>
        new EditDocumentCommand(CommandText.Of("DrawingEditNoteStep","Edit sheet note"),document=>
        {
            var (sheet,index)=Find(document,sheetId,noteId);var old=sheet.SheetNotes[index];
            var next=old with{Text=DrawingSheetNotes.Normalize(text),TextHeightMm=textHeightMm,Border=border};
            if(next==old)return document;
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.SetItem(index,next)});
        });

    /// <summary>A note moved to <paramref name="position"/>; its leaders stay on the model and their bends where they are.</summary>
    public static ICadDocumentCommand MoveNote(Guid sheetId,Guid noteId,Point2d position)=>
        new EditDocumentCommand(CommandText.Of("DrawingMoveNoteStep","Move sheet note"),document=>
        {
            var (sheet,index)=Find(document,sheetId,noteId);var old=sheet.SheetNotes[index];
            if(old.PositionMm==position)return document;
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.SetItem(index,old with{PositionMm=position})});
        });

    public static ICadDocumentCommand DeleteNote(Guid sheetId,Guid noteId)=>
        new EditDocumentCommand(CommandText.Of("DrawingDeleteNoteStep","Delete sheet note"),document=>
        {
            var (sheet,index)=Find(document,sheetId,noteId);
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.RemoveAt(index)});
        });

    public static ICadDocumentCommand RemoveLeader(Guid sheetId,Guid noteId,Guid leaderId)=>
        new EditDocumentCommand(CommandText.Of("DrawingRemoveLeaderStep","Remove note leader"),document=>
        {
            var (sheet,index)=Find(document,sheetId,noteId);var note=sheet.SheetNotes[index];
            if(note.Leaders.All(l=>l.Id!=leaderId))throw CadMessage.Failure("Commands.NoteLeaderMissing","The leader is no longer on the note.");
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.SetItem(index,note with{Leaders=[..note.Leaders.Where(l=>l.Id!=leaderId)]})});
        });

    /// <summary>A leader's arrowhead and bend (null for a straight leader).</summary>
    public static ICadDocumentCommand EditLeader(Guid sheetId,Guid noteId,Guid leaderId,DrawingLeaderArrowhead arrowhead,Point2d? bend)=>
        new EditDocumentCommand(CommandText.Of("DrawingEditLeaderStep","Edit note leader"),document=>
        {
            var (sheet,index)=Find(document,sheetId,noteId);var note=sheet.SheetNotes[index];
            int at=note.Leaders.FindIndex(l=>l.Id==leaderId);
            if(at<0)throw CadMessage.Failure("Commands.NoteLeaderMissing","The leader is no longer on the note.");
            var next=note.Leaders[at] with{Arrowhead=arrowhead,BendMm=bend};
            if(next==note.Leaders[at])return document;
            return With(document,sheet with{SheetNotes=sheet.SheetNotes.SetItem(index,note with{Leaders=note.Leaders.SetItem(at,next)})});
        });

    /// <summary>
    /// A leader from the note to the end picked on a view (or, with <paramref name="replace"/>, the same leader to a newly picked
    /// end, keeping its arrowhead and bend). The end is proved on the current BRep before it is kept.
    /// </summary>
    public static ICadDocumentCommand AddLeader(Guid sheetId,Guid noteId,DrawingNoteLeader leader,bool replace=false)=>new AddLeaderCommand(sheetId,noteId,leader,replace);

    private sealed class AddLeaderCommand(Guid sheetId,Guid noteId,DrawingNoteLeader leader,bool replace):ICadDocumentCommand
    {
        public string Name=>replace?CommandText.Of("DrawingReselectLeaderStep","Reselect note leader"):CommandText.Of("DrawingAddLeaderStep","Add note leader");
        public async Task<PreparedDocumentEdit> PrepareAsync(DocumentCommandContext context,CancellationToken token)
        {
            var document=context.Snapshot;var (sheet,index)=Find(document,sheetId,noteId);var note=sheet.SheetNotes[index];
            int at=note.Leaders.FindIndex(l=>l.Id==leader.Id);
            if(replace?at<0:at>=0)throw CadMessage.Failure("Commands.NoteLeaderMissing","The leader is no longer on the note.");
            if(!replace&&note.Leaders.Length>=DrawingSheetNote.MaximumLeaders)
                throw CadMessage.Failure("Commands.NoteLeadersMost16",$"A note has at most {DrawingSheetNote.MaximumLeaders} leaders.",DrawingSheetNote.MaximumLeaders);
            leader.Validate(document.Id);
            var view=sheet.Views.FirstOrDefault(v=>v.Id==leader.ViewId)??throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");
            await DrawingAnnotationCommands.VerifyAsync(context,view,leader.Target,token).ConfigureAwait(false);
            var resolver=context.Kernel as IDrawingLeaderResolver??throw new NotSupportedException("Drawing leader resolver unavailable.");
            var point=await resolver.EvaluateDrawingLeaderEndAsync(document,leader.Target,leader.End,leader.U,leader.V,context.Assets,token).ConfigureAwait(false);
            var kept=leader with{PointMm=point,StaleReason=null};
            if(replace)kept=kept with{Arrowhead=note.Leaders[at].Arrowhead,BendMm=note.Leaders[at].BendMm};
            var next=note with{Leaders=replace?note.Leaders.SetItem(at,kept):note.Leaders.Add(kept)};
            return new(With(document,sheet with{SheetNotes=sheet.SheetNotes.SetItem(index,next)}).WithNewState());
        }
    }

    /// <summary>
    /// The end of a leader under a click on a view of the sheet: on a drawn line the edge (or vertex) or the outline of a face
    /// there, within the view the face in front, on a section's cut the face that was cut. Refused beside every view, in a stale
    /// or broken-out view, and where nothing of the model is.
    /// </summary>
    public static async Task<DrawingLeaderEndPick> PickLeaderEndAsync(DocumentSnapshot document,IGeometryKernel kernel,IAssetStore assets,
        TechnicalDrawingSheet sheet,Point2d page,CancellationToken token)
    {
        var resolver=kernel as IDrawingLeaderResolver??throw new NotSupportedException("Drawing leader resolver unavailable.");
        var line=DrawingSheetPicks.StrokeAt(sheet,page,DrawingSheetPicks.ReachMm/2);
        var view=line?.View??DrawingSheetPicks.ViewAt(sheet,page,0)??
            throw CadMessage.Failure("Commands.LeaderEndOutsideViews","End the leader on a line or a face of a view.");
        if(view.StaleReason is not null)throw CadMessage.Failure("Commands.LeaderEndStaleView","Refresh the view before ending a leader in it.");
        if(view.Kind==DrawingViewKind.BrokenOut)throw CadMessage.Failure("Commands.LeaderEndBrokenOutView","End the leader in a view that is not broken out.");
        var map=DrawingViewMap.Create(view)??throw CadMessage.Failure("Commands.LeaderEndOutsideViews","End the leader on a line or a face of a view.");
        var projection=view.Kind==DrawingViewKind.Detail?sheet.Views.First(v=>v.Id==view.ParentView):view;
        var axes=DrawingProjectionAxes.Of(projection);bool cut=projection.Kind==DrawingViewKind.Section;
        if(cut&&line is null)throw CadMessage.Failure("Commands.LeaderEndSectionLine","On a section, end the leader on a line of the cut.");
        var mode=cut?DrawingLeaderPickMode.Cut:line is not null?DrawingLeaderPickMode.Line:DrawingLeaderPickMode.Area;
        var projected=map.ToView(page);
        // The click is a line through the model along the view's direction; a section's clicks lie on its cutting plane.
        var world=axes.Unproject(projected)+(cut?axes.Direction*projection.SectionOffsetMm:Vector3d.Zero);
        double reach=DrawingSheetPicks.ReachMm/2/view.Scale;
        DrawingLeaderEndPick? best=null;
        foreach(var source in view.Sources)
        {
            var local=source.WorldTransform.Inverse();
            var pick=await resolver.PickDrawingLeaderEndAsync(document,source,local.Apply(world),local.Rotation.Rotate(axes.Direction),reach,mode,assets,token).ConfigureAwait(false);
            if(pick is not null&&(best is null||pick.Depth>best.Pick.Depth))best=new(view.Id,pick);
        }
        return best??throw CadMessage.Failure("Commands.LeaderEndNothingThere","Nothing of the model is there: end the leader on a line or a face of the part.");
    }

    /// <summary>
    /// The sheet's leaders after the model changed: a leader whose geometry is unchanged keeps its point; one whose geometry
    /// changed follows it through the model's history and is evaluated again; one whose geometry is gone, or whose point is no
    /// longer on its face, keeps its last point and is stale.
    /// </summary>
    internal static async Task<TechnicalDrawingSheet> RefreshAsync(DocumentCommandContext context,TechnicalDrawingSheet sheet,CancellationToken token)
    {
        if(sheet.SheetNotes.IsDefaultOrEmpty||sheet.SheetNotes.All(n=>n.Leaders.IsDefaultOrEmpty))return sheet;
        var resolver=context.Kernel as IDrawingLeaderResolver;
        var notes=sheet.SheetNotes.ToBuilder();
        for(int i=0;i<notes.Count;i++)
        {
            var leaders=notes[i].Leaders.ToBuilder();
            for(int j=0;j<leaders.Count;j++)
            {
                token.ThrowIfCancellationRequested();
                var leader=leaders[j];var view=sheet.Views.First(v=>v.Id==leader.ViewId);
                if(view.StaleReason is not null){leaders[j]=leader with{StaleReason=DrawingSheetNotes.ViewStale.Text};continue;}
                if(leader.StaleReason is null&&leader.Target.IsCurrent(context.Snapshot)&&
                   view.Sources.Any(s=>s.Path.Equals(leader.Target.Path)&&s.Body==leader.Target.BodyId&&s.Asset==leader.Target.Asset&&s.Revision==leader.Target.Revision))continue;
                try
                {
                    if(resolver is null)throw new NotSupportedException("Drawing leader resolver unavailable.");
                    var current=await DrawingAttachmentContinuation.ResolveAsync(context,view,leader.Target,token).ConfigureAwait(false);
                    Vector3d point;
                    try{point=await resolver.EvaluateDrawingLeaderEndAsync(context.Snapshot,current,leader.End,leader.U,leader.V,context.Assets,token).ConfigureAwait(false);}
                    catch(CadValidationException error) when(error.Data[CadMessage.DataKey] is CadMessage{Key:"Kernel.LeaderPointOffFace"})
                    {leaders[j]=leader with{StaleReason=DrawingSheetNotes.PointLeftFace.Text};continue;}
                    leaders[j]=leader with{Target=current,PointMm=point,StaleReason=null};
                }
                catch(Exception error) when(error is not OperationCanceledException)
                {leaders[j]=leader with{StaleReason=DrawingSheetNotes.GeometryGone.Text};}
            }
            notes[i]=notes[i] with{Leaders=leaders.ToImmutable()};
        }
        return sheet with{SheetNotes=notes.ToImmutable()};
    }
}
