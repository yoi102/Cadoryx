using System.Collections.Immutable;
using Cadoryx.Db.Features;

namespace Cadoryx.Db.Drawings;

/// <summary>
/// 2026-12-10: a filled shape of the page: a closed arrowhead (a triangle) or a leader's dot, a disc of <see cref="RadiusMm"/>
/// about <see cref="Centre"/> drawn exactly where an output can (its points are then a polygon round it for those that cannot).
/// </summary>
public sealed record DrawingPageFill(ImmutableArray<Point2d> Points,Point2d? Centre=null,double RadiusMm=0)
{
    public Guid? Note {get;init;}
    public Guid? Leader {get;init;}
}

/// <summary>
/// 2026-12-10: sheet notes on the page: their lines of text, their border, and their leaders, each a line from the shoulder at the
/// text through its bend (if any) to where it ends on the model, and the arrowhead there. The lines and labels carry the note they
/// belong to; the lines of a leader's path carry the leader too, so that an output can write the path as one polyline.
/// </summary>
internal static class DrawingSheetNoteLayout
{
    internal static void Add(TechnicalDrawingSheet sheet,ImmutableArray<DrawingPageLine>.Builder lines,
        ImmutableArray<DrawingPageLabel>.Builder labels,ImmutableArray<DrawingPageFill>.Builder fills)
    {
        if(sheet.SheetNotes.IsDefaultOrEmpty)return;
        string stale=DrawingCaptions.StaleTag(sheet);
        foreach(var note in sheet.SheetNotes)
        {
            var box=DrawingSheetNotes.Box(sheet,note);var text=DrawingSheetNotes.Lines(DrawingSheetNotes.ShownText(sheet,note));
            double h=note.TextHeightMm;
            for(int i=0;i<text.Length;i++)
                if(text[i].Length>0)labels.Add(new DrawingPageLabel(new(box.Left,box.Top+h+i*DrawingSheetNotes.LinePitch*h),text[i],box.FontMm){Note=note.Id});
            void Line(Point2d a,Point2d b,Guid? leader=null,bool arrow=false)=>
                lines.Add(new DrawingPageLine(a,b,false,DrawingSheetNotes.LineWidthMm){Note=note.Id,Leader=leader,Arrow=arrow});
            var (min,max)=DrawingSheetNotes.Outline(sheet,note);
            if(note.Border==DrawingNoteBorder.Rectangle)
            {
                Point2d a=min,b=new(max.X,min.Y),c=max,d=new(min.X,max.Y);Line(a,b);Line(b,c);Line(c,d);Line(d,a);
            }
            else if(note.Border==DrawingNoteBorder.Circle)
            {
                var centre=box.Centre;double r=(max.X-min.X)/2;
                for(int i=0;i<72;i++)
                {
                    double s=i*Math.Tau/72,t=(i+1)*Math.Tau/72;
                    Line(new(centre.X+r*Math.Cos(s),centre.Y+r*Math.Sin(s)),new(centre.X+r*Math.Cos(t),centre.Y+r*Math.Sin(t)));
                }
            }
            foreach(var leader in note.Leaders)
            {
                if(DrawingSheetNotes.Anchor(sheet,leader) is not {} anchor)continue;
                var (attach,shoulder)=DrawingSheetNotes.Attachment(sheet,note,leader.BendMm??anchor);
                var path=new List<Point2d>{attach,shoulder};if(leader.BendMm is {} bend)path.Add(bend);path.Add(anchor);
                for(int i=1;i<path.Count;i++)if(path[i]!=path[i-1])Line(path[i-1],path[i],leader.Id);
                var from=path[^2];double dx=anchor.X-from.X,dy=anchor.Y-from.Y,length=double.Hypot(dx,dy);
                if(length>1e-9)
                {
                    dx/=length;dy/=length;double spread=Math.Tan(DrawingSheetNotes.ArrowHalfAngleDegrees*Math.PI/180)*DrawingSheetNotes.ArrowLengthMm;
                    var foot=new Point2d(anchor.X-dx*DrawingSheetNotes.ArrowLengthMm,anchor.Y-dy*DrawingSheetNotes.ArrowLengthMm);
                    Point2d left=new(foot.X-dy*spread,foot.Y+dx*spread),right=new(foot.X+dy*spread,foot.Y-dx*spread);
                    switch(leader.Arrowhead)
                    {
                        case DrawingLeaderArrowhead.FilledArrow:fills.Add(new DrawingPageFill([anchor,left,right]){Note=note.Id,Leader=leader.Id});break;
                        case DrawingLeaderArrowhead.OpenArrow:Line(anchor,left,leader.Id,true);Line(anchor,right,leader.Id,true);break;
                    }
                }
                if(leader.Arrowhead==DrawingLeaderArrowhead.Dot)
                {
                    double r=DrawingSheetNotes.DotRadiusMm;
                    fills.Add(new DrawingPageFill([..Enumerable.Range(0,24).Select(i=>new Point2d(anchor.X+r*Math.Cos(i*Math.Tau/24),anchor.Y+r*Math.Sin(i*Math.Tau/24)))],anchor,r)
                    {Note=note.Id,Leader=leader.Id});
                }
                if(leader.StaleReason is not null)labels.Add(new DrawingPageLabel(new(anchor.X+1,anchor.Y-1),stale,2){Note=note.Id});
            }
        }
    }
}
