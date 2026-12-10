using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>
/// 2026-12-10: stepped and aligned cutting lines drawn on the sheet (step 3 of docs/CAD_WORKFLOW_COMPARISON.md 5.5), shared by both
/// drawing windows. Each click is a corner (ends and circle centres snap as for a straight line); on a stepped line every new segment is
/// kept square to the one before (a step across the cut, then a cut parallel to the first), an aligned line ends at its third corner.
/// Enter or a double-click ends a stepped line, then a click on the side it is seen from places the section; Backspace (or Ctrl+Z)
/// takes back the last corner and Esc gives up. A line that cannot cut exactly is refused at once and stays to be corrected.
/// </summary>
public sealed partial class DrawingSheetInteraction
{
    private DrawingSectionPathKind? pathKind;private Guid? redraw;private bool lineEnded;private Point2d? lastClick;

    /// <summary>The shape of the cutting line being drawn: null for a straight one.</summary>
    public DrawingSectionPathKind? LineShape=>Tool==DrawingSheetTool.Line?pathKind:null;
    /// <summary>The section whose cutting line is being drawn again, if any.</summary>
    public Guid? RedrawnSection=>Tool==DrawingSheetTool.Line?redraw:null;
    /// <summary>The corners clicked so far, in page millimetres.</summary>
    public IReadOnlyList<Point2d> LineCorners=>Tool==DrawingSheetTool.Line?[..clicks]:[];
    /// <summary>Whether the line is complete and the next click gives its side.</summary>
    public bool LineEnded=>Tool==DrawingSheetTool.Line&&(pathKind is null?clicks.Count>=2:lineEnded);

    private void ResetPath(){pathKind=null;redraw=null;lineEnded=false;lastClick=null;}

    private void StartPath(DrawingViewKind kind,DrawingSectionPathKind? path,Guid? redrawSection)
    {
        if((path is not null||redrawSection is not null)&&kind!=DrawingViewKind.Section)
            throw CadMessage.Failure("Commands.CutViewKind","Only a section or an auxiliary view is made from a line.");
        pathKind=path;redraw=redrawSection;
    }

    private string LineHint()
    {
        if(pathKind is not {} shape)
            return clicks.Count==0?Strings.DrawingLineStartHint:clicks.Count==1?Strings.DrawingLineEndHint:redraw is null?Strings.DrawingCutViewPlaceHint:Strings.DrawingRedrawSideHint;
        if(lineEnded)return redraw is null?Strings.DrawingCutViewPlaceHint:Strings.DrawingRedrawSideHint;
        if(clicks.Count==0)return Strings.DrawingLineStartHint;
        if(shape==DrawingSectionPathKind.Aligned)return clicks.Count==1?Strings.DrawingAlignedCentreHint:Strings.DrawingAlignedEndHint;
        return clicks.Count==1?Strings.DrawingPathFirstCutHint:clicks.Count%2==1?Strings.DrawingPathNextCutHint:
            clicks.Count==2?Strings.DrawingPathStepHint:Strings.DrawingPathStepOrEndHint;
    }

    /// <summary>Ends a stepped line (Enter); refused, with the reason, before its last cutting segment.</summary>
    public void FinishLine()
    {
        if(Tool!=DrawingSheetTool.Line||pathKind is not {} shape||lineEnded)return;
        if(clicks.Count<2)throw CadMessage.Failure("Ui.SectionLineNeedsCorners","Click the corners of the cutting line before ending it.");
        if(shape==DrawingSectionPathKind.Aligned)
        {
            if(clicks.Count!=3)throw CadMessage.Failure("Db.SectionPathAlignedShape","An aligned cutting line is two segments meeting at the centre.");
        }
        else if(clicks.Count<4||clicks.Count%2!=0)throw CadMessage.Failure("Ui.SectionLineEndOnCut","End a stepped cutting line on a cutting segment: cut, step, cut.");
        lineEnded=true;
    }

    /// <summary>Takes back the last step of the line being drawn (Backspace, Ctrl+Z): its end, or the last corner; false with nothing to take back.</summary>
    public bool Back()
    {
        if(Tool!=DrawingSheetTool.Line||clicks.Count==0)return false;
        if(lineEnded)
        {
            lineEnded=false;
            // An aligned line ends itself at its third corner, so going back takes that corner too.
            if(pathKind==DrawingSectionPathKind.Aligned)clicks.RemoveAt(clicks.Count-1);
        }
        else clicks.RemoveAt(clicks.Count-1);
        lastClick=null;return true;
    }

    /// <summary>A straight line drawn again for a section: its two ends, then the side.</summary>
    private static ICadDocumentCommand Redraw(TechnicalDrawingSheet sheet,TechnicalDrawingView from,Guid section,IReadOnlyList<Point2d> ends,Point2d side)
    {
        DrawingSectionPathCommands.CheckLine(from,null,ends,side);
        return DrawingSectionPathCommands.RedrawLine(sheet.Id,section,null,ends,side);
    }

    private ICadDocumentCommand? PathClick(TechnicalDrawingSheet sheet,TechnicalDrawingView from,Point2d at)
    {
        if(lineEnded)
        {
            ImmutableArray<Point2d> corners=[..clicks];
            // Refused here (a side on the line, a fold, a wrong angle), the line stays to be corrected.
            DrawingSectionPathCommands.CheckLine(from,pathKind,corners,at);
            var command=redraw is {} section?DrawingSectionPathCommands.RedrawLine(sheet.Id,section,pathKind,corners,at):
                DrawingSectionPathCommands.AddSection(sheet.Id,from.Id,pathKind!.Value,corners,at);
            Cancel();return command;
        }
        // A second click where the last one was (a double-click) ends the line.
        if(clicks.Count>=2&&lastClick is {} previous&&double.Hypot(at.X-previous.X,at.Y-previous.Y)<DragMm){FinishLine();return null;}
        clicks.Add(Corner(sheet,from,at));lastClick=at;
        if(pathKind==DrawingSectionPathKind.Aligned&&clicks.Count==3)lineEnded=true;
        return null;
    }

    /// <summary>The next corner for a click at <paramref name="at"/>: snapped, and on a stepped line kept square to the segment before.</summary>
    private Point2d Corner(TechnicalDrawingSheet sheet,TechnicalDrawingView from,Point2d at)
    {
        var snapped=Snap(sheet,from,at,clicks.Count>=1?clicks[^1]:null);
        if(pathKind!=DrawingSectionPathKind.Stepped||clicks.Count<2)return snapped;
        var a=clicks[0];var b=clicks[1];double dx=b.X-a.X,dy=b.Y-a.Y,length=double.Hypot(dx,dy);
        if(length<1e-9)return snapped;
        // After a cut comes a step across it; after a step, a cut along the first.
        var along=clicks.Count%2==0?new Point2d(-dy/length,dx/length):new Point2d(dx/length,dy/length);
        var last=clicks[^1];double t=(snapped.X-last.X)*along.X+(snapped.Y-last.Y)*along.Y;
        return new(last.X+along.X*t,last.Y+along.Y*t);
    }

    private void PathPreview(TechnicalDrawingSheet sheet,TechnicalDrawingView from,Point2d at,ImmutableArray<DrawingPageLine>.Builder lines,Action<Point2d> mark)
    {
        var corners=new List<Point2d>(clicks);
        if(lineEnded)mark(at);
        else{var next=Corner(sheet,from,at);corners.Add(next);mark(next);}
        for(int i=1;i<corners.Count;i++)lines.Add(new(corners[i-1],corners[i],false,.35,true));
    }
}
