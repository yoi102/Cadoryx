using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Drawings;
using Cadoryx.Db;
using Cadoryx.Db.Assemblies;
using Cadoryx.Db.Drawings;
using Cadoryx.Db.Features;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>What a click on the sheet does in the drawing window.</summary>
public enum DrawingSheetTool { None,Place,Projected,Line,Detail,Dimension,Continue,Note,Leader,PickTopology }

/// <summary>
/// 2026-12-09: working on the drawing sheet with the pointer, as other CAD drawings do (comparison D1, D2, D5), shared by the WPF
/// and Avalonia drawing windows: a view or a size's text is dragged to its place (a view lined up with its parent only along its
/// row or column), a new view is placed by a click, a projected view by a click beside its parent, a section or auxiliary view by
/// drawing its line on the parent (ends and circle centres snap, the line snaps square to the page) and a click on the side it is
/// seen from, a detail by its centre and radius, and a size by clicking the lines it measures and then where its text goes. Esc
/// stops a tool; what a step makes is one command, undone as one.
/// </summary>
public sealed partial class DrawingSheetInteraction(CadDocumentViewModel document)
{
    /// <summary>How near a point or line a click snaps or picks, on paper.</summary>
    public const double SnapMm=2;
    /// <summary>A press that moves less than this is a click.</summary>
    public const double DragMm=.5;
    private readonly List<Point2d> clicks=[];
    private Func<Point2d,ICadDocumentCommand>? place;
    private Func<Point2d,double,Point2d,ICadDocumentCommand>? detail;
    private Guid? parent;private DrawingViewKind lineKind;
    private DrawingMeasureKind measure;private bool chamfer;private uint argb=0xFF202020;private TechnicalDrawingDimension? replacing,member;
    private Point2d? pointer;
    private Point2d grabbedAt;private Guid? grabbedView,grabbedDimension,grabbedAnnotation,grabbedHoleTable,grabbedBendTable;
    private bool grabbedPartsTable,grabbedRevisionTable,dragging;
    private Func<Guid,DrawingTopologyReference,Point2d,Task>? onTopologyPicked;
    private ImmutableArray<DrawingPageLine> picked=[];
    // 2026-12-10: the lines picked on a flat-pattern view for a size measured on its blank.
    private DrawingFlatPick? flatFirst,flatSecond;private Guid? flatView;

    public DrawingSheetTool Tool {get;private set;}
    public AssemblyDatumReference? First {get;private set;}
    public AssemblyDatumReference? Second {get;private set;}
    /// <summary>The view the picked datums belong to.</summary>
    public Guid? DatumView {get;private set;}
    /// <summary>2026-12-10: the first line picked on a flat-pattern view for a size, and that view.</summary>
    public DrawingFlatPick? FlatFirst=>flatFirst;
    public Guid? FlatView=>flatView;
    public bool IsDragging=>dragging;
    public bool IsBusy=>Tool!=DrawingSheetTool.None||grabbedView is not null||grabbedDimension is not null||grabbedNote is not null||
        grabbedAnnotation is not null||grabbedHoleTable is not null||grabbedBendTable is not null||grabbedPartsTable||grabbedRevisionTable;

    /// <summary>What the current step asks for, or null without a tool.</summary>
    public string? Hint=>Tool switch
    {
        DrawingSheetTool.Place=>Strings.DrawingPlaceViewHint,
        DrawingSheetTool.Projected=>Strings.DrawingProjectedViewHint,
        DrawingSheetTool.Line=>LineHint(),
        DrawingSheetTool.Detail=>clicks.Count==0?Strings.DrawingDetailCentreHint:clicks.Count==1?Strings.DrawingDetailRadiusHint:Strings.DrawingPlaceViewHint,
        DrawingSheetTool.Dimension=>First is null&&flatFirst is null?(chamfer?Strings.DrawingPickChamferNeighbourHint:Strings.DrawingPickFirstLineHint):
            NeedsSecond(measure)&&Second is null&&flatSecond is null?(chamfer?Strings.DrawingPickChamferHint:Strings.DrawingPickSecondLineHint):Strings.DrawingPlaceDimensionTextHint,
        DrawingSheetTool.Continue=>Strings.DrawingContinueSetPickHint,
        DrawingSheetTool.Note=>Strings.DrawingNotePlaceHint,
        DrawingSheetTool.Leader=>LeaderHint,
        DrawingSheetTool.PickTopology=>Strings.DrawingPickFirstLineHint,
        _=>null
    };

    public static bool NeedsSecond(DrawingMeasureKind kind)=>kind is DrawingMeasureKind.Length or DrawingMeasureKind.Angle||DrawingLinearDimensions.IsDirectional(kind);

    /// <summary>Stops the tool or the drag; the picked datums stay for the next size.</summary>
    public void Cancel()
    {
        Tool=DrawingSheetTool.None;clicks.Clear();place=null;detail=null;parent=null;replacing=null;member=null;picked=[];chamfer=false;flatFirst=null;flatSecond=null;flatView=null;
        grabbedView=null;grabbedDimension=null;grabbedAnnotation=null;grabbedHoleTable=null;grabbedBendTable=null;
        grabbedPartsTable=false;grabbedRevisionTable=false;onTopologyPicked=null;dragging=false;ResetPath();
        CancelNotes();
    }

    /// <summary>Starts 2D direct topology picking on the drawing sheet (no forced jump to the 3D window).</summary>
    public void StartTopologyPick(Func<Guid,DrawingTopologyReference,Point2d,Task> onPicked)
    {
        Cancel();Tool=DrawingSheetTool.PickTopology;onTopologyPicked=onPicked;
    }

    /// <summary>The next click places what <paramref name="make"/> makes there (a view, the parts list).</summary>
    public void StartPlace(Func<Point2d,ICadDocumentCommand> make){Cancel();Tool=DrawingSheetTool.Place;place=make;}

    /// <summary>Clicks beside <paramref name="from"/> add the views seen from those sides.</summary>
    public void StartProjected(TechnicalDrawingView from)
    {
        if(!DrawingProjectionAxes.IsOrthographic(from.Kind))throw CadMessage.Failure("Commands.ProjectedViewNeedsBoxView","Project from a front, top, side, bottom or back view.");
        Cancel();Tool=DrawingSheetTool.Projected;parent=from.Id;
    }

    /// <summary>Two clicks draw the line of a section or auxiliary view on <paramref name="from"/>, a third places the view. 2026-12-10: with
    /// <paramref name="path"/> a click per corner draws a stepped or aligned line (see <see cref="FinishLine"/>); with <paramref name="redrawSection"/> the line
    /// is that section's new cutting line and the last click only gives the side it is seen from.</summary>
    public void StartLine(TechnicalDrawingView from,DrawingViewKind kind,DrawingSectionPathKind? path=null,Guid? redrawSection=null)
    {
        if(from.Kind==DrawingViewKind.FlatPattern)throw CadMessage.Failure("Commands.FlatPatternViewNoChildren","A flat-pattern view has no section, detail or projected views; add them from a view of the folded body.");
        if(from.Kind is DrawingViewKind.Detail or DrawingViewKind.Isometric)
            throw CadMessage.Failure("Db.SectionLineNeedsFlatView","Draw the cutting line on a flat view (front, top, side, section or auxiliary).");
        if(kind is not (DrawingViewKind.Section or DrawingViewKind.Auxiliary))throw CadMessage.Failure("Commands.CutViewKind","Only a section or an auxiliary view is made from a line.");
        Cancel();Tool=DrawingSheetTool.Line;parent=from.Id;lineKind=kind;StartPath(kind,path,redrawSection);
    }

    /// <summary>A click on <paramref name="from"/> sets a detail's centre, a second its radius and a third places it.</summary>
    public void StartDetail(TechnicalDrawingView from,Func<Point2d,double,Point2d,ICadDocumentCommand> make)
    {
        if(from.Kind==DrawingViewKind.FlatPattern)throw CadMessage.Failure("Commands.FlatPatternViewNoChildren","A flat-pattern view has no section, detail or projected views; add them from a view of the folded body.");
        if(from.Kind==DrawingViewKind.Detail)throw CadMessage.Failure("Commands.DetailViewsRequireCurrent","Detail views require a current base projection.");
        Cancel();Tool=DrawingSheetTool.Detail;parent=from.Id;detail=make;
    }

    /// <summary>
    /// Clicks on the lines a size of <paramref name="kind"/> measures, then where its text goes; with <paramref name="replace"/> the
    /// picks replace its datums at once. 2026-12-09: with <paramref name="chamferSize"/> (an angle) the face beside a chamfer and then
    /// the chamfer are clicked, and the size gives the chamfer's legs too.
    /// </summary>
    public void StartDimension(DrawingMeasureKind kind,uint color,TechnicalDrawingDimension? replace=null,bool chamferSize=false)
    {
        if(chamferSize&&kind!=DrawingMeasureKind.Angle)throw CadMessage.Failure("Db.AngleDimensionGivesChamferLength","Only an angle dimension gives a chamfer length.");
        Cancel();Tool=DrawingSheetTool.Dimension;measure=replace?.Kind??kind;chamfer=replace?.Chamfer??chamferSize;argb=color;replacing=replace;First=null;Second=null;DatumView=null;
    }

    /// <summary>Each click on a line adds the next size of <paramref name="from"/>'s baseline or ordinate set, measured to that line.</summary>
    public void StartContinue(TechnicalDrawingDimension from)
    {
        if(!DrawingLinearDimensions.IsDirectional(from.Kind))throw CadMessage.Failure("Commands.ChooseHorizontalVerticalOrdinate","Choose a horizontal, vertical or ordinate dimension to continue from.");
        Cancel();Tool=DrawingSheetTool.Continue;member=from;measure=from.Kind;
    }

    /// <summary>A press on the sheet without a tool: grabs any note, annotation, table, size text or view under the pointer.</summary>
    public bool Press(TechnicalDrawingSheet sheet,DrawingPageLayout page,Point2d at)
    {
        if(Tool!=DrawingSheetTool.None)return false;
        grabbedAt=at;dragging=false;
        grabbedNote=null;grabbedAnnotation=null;grabbedHoleTable=null;grabbedBendTable=null;
        grabbedPartsTable=false;grabbedRevisionTable=false;grabbedDimension=null;grabbedView=null;
        // 2026-12-10: a sheet note lies over the views and sizes, and is taken first.
        grabbedNote=NoteUnder(sheet,at);
        if(grabbedNote is not null)return true;
        grabbedAnnotation=AnnotationUnder(sheet,at);
        if(grabbedAnnotation is not null)return true;
        if(InPartsTable(sheet,at)){grabbedPartsTable=true;return true;}
        if(InRevisionTable(sheet,at)){grabbedRevisionTable=true;return true;}
        grabbedHoleTable=HoleTableUnder(sheet,at);
        if(grabbedHoleTable is not null)return true;
        grabbedBendTable=BendTableUnder(sheet,at);
        if(grabbedBendTable is not null)return true;
        grabbedDimension=DimensionAt(page,at);
        if(grabbedDimension is not null)return true;
        grabbedView=DrawingSheetPicks.ViewAt(sheet,at)?.Id;
        return grabbedView is not null;
    }

    /// <summary>The pointer moved (pressed or not).</summary>
    public void Move(Point2d at)
    {
        pointer=at;
        bool hasGrab=grabbedView is not null||grabbedDimension is not null||grabbedNote is not null||
            grabbedAnnotation is not null||grabbedHoleTable is not null||grabbedBendTable is not null||grabbedPartsTable||grabbedRevisionTable;
        if(hasGrab&&!dragging&&double.Hypot(at.X-grabbedAt.X,at.Y-grabbedAt.Y)>=DragMm)dragging=true;
    }

    /// <summary>
    /// The press ended: a drag moves the view, size, note, annotation or table; a click chooses what it was on.
    /// </summary>
    public (Guid? View,Guid? Dimension,ICadDocumentCommand? Command) Release(TechnicalDrawingSheet sheet,Point2d at)
    {
        var (view,dimension,moved)=(grabbedView,grabbedDimension,dragging);
        var note=grabbedNote;grabbedNote=null;
        var annotation=grabbedAnnotation;grabbedAnnotation=null;
        var holeTable=grabbedHoleTable;grabbedHoleTable=null;
        var bendTable=grabbedBendTable;grabbedBendTable=null;
        bool partsTable=grabbedPartsTable;grabbedPartsTable=false;
        bool revisionTable=grabbedRevisionTable;grabbedRevisionTable=false;
        grabbedView=null;grabbedDimension=null;dragging=false;pointer=at;
        if(note!=SelectedNote)SelectedLeader=null;SelectedNote=note;
        if(!moved)return(view,dimension,null);
        var delta=new Point2d(at.X-grabbedAt.X,at.Y-grabbedAt.Y);
        if(note is {} n)return(null,null,MoveNote(sheet,n,delta));
        if(annotation is {} a&&AnnotationPosition(sheet,a) is {} pos)
            return(null,null,DrawingAnnotationCommands.Move(sheet.Id,a,ClampToSheet(sheet,new(pos.X+delta.X,pos.Y+delta.Y))));
        if(partsTable&&sheet.PartsTablePositionMm is {} pt)
            return(null,null,DrawingAnnotationCommands.SetPartsTable(sheet.Id,ClampToSheet(sheet,new(pt.X+delta.X,pt.Y+delta.Y),DrawingPartsListColumns.Width(sheet),7*(sheet.PartsTableRows+1))));
        if(revisionTable&&sheet.RevisionTablePositionMm is {} rt)
            return(null,null,DrawingAnnotationCommands.SetRevisions(sheet.Id,sheet.Revisions,ClampToSheet(sheet,new(rt.X+delta.X,rt.Y+delta.Y),TechnicalDrawingSheet.RevisionTableWidthMm,sheet.RevisionTableHeightMm)));
        if(holeTable is {} ht&&sheet.HoleTables.FirstOrDefault(t=>t.Id==ht) is {} hole)
            return(null,null,DrawingHoleTableCommands.Move(sheet.Id,ht,ClampToSheet(sheet,new(hole.PositionMm.X+delta.X,hole.PositionMm.Y+delta.Y))));
        if(bendTable is {} bt&&sheet.BendTables.FirstOrDefault(t=>t.Id==bt) is {} bend)
            return(null,null,SheetMetalFlatViewCommands.MoveBendTable(sheet.Id,bt,ClampToSheet(sheet,new(bend.PositionMm.X+delta.X,bend.PositionMm.Y+delta.Y))));
        if(dimension is {} f&&sheet.FlatSizes.FirstOrDefault(x=>x.Id==f) is {} flatSize)
            return(null,f,SheetMetalFlatViewCommands.MoveSize(sheet.Id,f,new(flatSize.TextPositionMm.X+delta.X,flatSize.TextPositionMm.Y+delta.Y)));
        if(dimension is {} d&&sheet.Dimensions.FirstOrDefault(x=>x.Id==d) is {} size)
            return(null,d,TechnicalDrawingCommands.MoveDimension(sheet.Id,d,new(size.TextPositionMm.X+delta.X,size.TextPositionMm.Y+delta.Y)));
        if(view is {} v&&sheet.Views.FirstOrDefault(x=>x.Id==v) is {} drawn)
            return(v,null,TechnicalDrawingCommands.EditView(sheet.Id,v,new(drawn.CenterMm.X+delta.X,drawn.CenterMm.Y+delta.Y),drawn.Scale));
        return(view,dimension,null);
    }

    /// <summary>The sheet as it is shown while something is dragged: the view, size, note, annotation or table moved.</summary>
    public TechnicalDrawingSheet Shown(TechnicalDrawingSheet sheet)
    {
        if(!dragging||pointer is not {} at)return sheet;
        var delta=new Point2d(at.X-grabbedAt.X,at.Y-grabbedAt.Y);
        if(grabbedNote is not null)return ShownNote(sheet,delta);
        if(grabbedAnnotation is {} a)
        {
            Point2d Shift(Point2d p)=>ClampToSheet(sheet,new(p.X+delta.X,p.Y+delta.Y));
            return sheet with
            {
                DatumSymbols=[..sheet.DatumSymbols.Select(d=>d.Id==a?d with{PositionMm=Shift(d.PositionMm)}:d)],
                ControlFrames=[..sheet.ControlFrames.Select(f=>f.Id==a?f with{PositionMm=Shift(f.PositionMm)}:f)],
                Balloons=[..sheet.Balloons.Select(b=>b.Id==a?b with{PositionMm=Shift(b.PositionMm)}:b)],
                WeldSymbols=[..sheet.WeldSymbols.Select(w=>w.Id==a?w with{PositionMm=Shift(w.PositionMm)}:w)],
                SurfaceFinishSymbols=[..sheet.SurfaceFinishSymbols.Select(s=>s.Id==a?s with{PositionMm=Shift(s.PositionMm)}:s)]
            };
        }
        if(grabbedPartsTable&&sheet.PartsTablePositionMm is {} pt)
            return sheet with{PartsTablePositionMm=ClampToSheet(sheet,new(pt.X+delta.X,pt.Y+delta.Y),DrawingPartsListColumns.Width(sheet),7*(sheet.PartsTableRows+1))};
        if(grabbedRevisionTable&&sheet.RevisionTablePositionMm is {} rt)
            return sheet with{RevisionTablePositionMm=ClampToSheet(sheet,new(rt.X+delta.X,rt.Y+delta.Y),TechnicalDrawingSheet.RevisionTableWidthMm,sheet.RevisionTableHeightMm)};
        if(grabbedHoleTable is {} ht)
            return sheet with{HoleTables=[..sheet.HoleTables.Select(t=>t.Id==ht?t with{PositionMm=ClampToSheet(sheet,new(t.PositionMm.X+delta.X,t.PositionMm.Y+delta.Y))}:t)]};
        if(grabbedBendTable is {} bt)
            return sheet with{BendTables=[..sheet.BendTables.Select(t=>t.Id==bt?t with{PositionMm=ClampToSheet(sheet,new(t.PositionMm.X+delta.X,t.PositionMm.Y+delta.Y))}:t)]};
        if(grabbedDimension is {} d)
            return sheet with{Dimensions=[..sheet.Dimensions.Select(x=>x.Id==d?x with{TextPositionMm=new(x.TextPositionMm.X+delta.X,x.TextPositionMm.Y+delta.Y)}:x)],
                FlatSizes=[..sheet.FlatSizes.Select(x=>x.Id==d?x with{TextPositionMm=new(x.TextPositionMm.X+delta.X,x.TextPositionMm.Y+delta.Y)}:x)]};
        if(grabbedView is not {} v)return sheet;
        var moving=new HashSet<Guid>{v};
        for(bool grew=true;grew;)grew=sheet.Views.Where(x=>x.ParentView is {} p&&moving.Contains(p)).Select(x=>moving.Add(x.Id)).ToArray().Any(added=>added);
        return DrawingViewAlignment.Align(sheet with{Views=[..sheet.Views.Select(x=>moving.Contains(x.Id)?x with{CenterMm=new(x.CenterMm.X+delta.X,x.CenterMm.Y+delta.Y)}:x)]});
    }

    private static Point2d ClampToSheet(TechnicalDrawingSheet sheet,Point2d p,double width=6,double height=6)=>
        new(Math.Clamp(p.X,2,Math.Max(2,sheet.WidthMm-width-2)),Math.Clamp(p.Y,2,Math.Max(2,sheet.HeightMm-height-2)));
    private static Point2d? AnnotationPosition(TechnicalDrawingSheet sheet,Guid id)
    {
        if(sheet.DatumSymbols.FirstOrDefault(x=>x.Id==id) is {} d)return d.PositionMm;
        if(sheet.ControlFrames.FirstOrDefault(x=>x.Id==id) is {} f)return f.PositionMm;
        if(sheet.Balloons.FirstOrDefault(x=>x.Id==id) is {} b)return b.PositionMm;
        if(sheet.WeldSymbols.FirstOrDefault(x=>x.Id==id) is {} w)return w.PositionMm;
        if(sheet.SurfaceFinishSymbols.FirstOrDefault(x=>x.Id==id) is {} s)return s.PositionMm;
        return null;
    }
    private static Guid? AnnotationUnder(TechnicalDrawingSheet sheet,Point2d at)
    {
        const double hit=7;
        foreach(var f in sheet.ControlFrames)if(at.X>=f.PositionMm.X-2&&at.X<=f.PositionMm.X+42&&at.Y>=f.PositionMm.Y-8&&at.Y<=f.PositionMm.Y+4)return f.Id;
        foreach(var d in sheet.DatumSymbols)if(double.Hypot(d.PositionMm.X-at.X,d.PositionMm.Y-at.Y)<=hit)return d.Id;
        foreach(var b in sheet.Balloons)if(double.Hypot(b.PositionMm.X-at.X,b.PositionMm.Y-at.Y)<=hit)return b.Id;
        foreach(var w in sheet.WeldSymbols)if(at.X>=w.PositionMm.X-4&&at.X<=w.PositionMm.X+28&&at.Y>=w.PositionMm.Y-8&&at.Y<=w.PositionMm.Y+8)return w.Id;
        foreach(var s in sheet.SurfaceFinishSymbols)if(double.Hypot(s.PositionMm.X-at.X,s.PositionMm.Y-at.Y)<=hit)return s.Id;
        return null;
    }
    private static bool InPartsTable(TechnicalDrawingSheet sheet,Point2d at)
    {
        if(sheet.PartsTablePositionMm is not {} p)return false;
        double w=DrawingPartsListColumns.Width(sheet),h=Math.Max(14,7*(sheet.PartsTableRows+1));
        return at.X>=p.X&&at.X<=p.X+w&&at.Y>=p.Y&&at.Y<=p.Y+h;
    }
    private static bool InRevisionTable(TechnicalDrawingSheet sheet,Point2d at)
    {
        if(sheet.Revisions.IsEmpty||sheet.RevisionTablePositionMm is not {} p)return false;
        return at.X>=p.X&&at.X<=p.X+TechnicalDrawingSheet.RevisionTableWidthMm&&at.Y>=p.Y&&at.Y<=p.Y+sheet.RevisionTableHeightMm;
    }
    /// <summary>The hole table under the pointer, over all of it as drawn (2026-12-14: it was taken only over its left 88 of 150 mm).</summary>
    internal static Guid? HoleTableUnder(TechnicalDrawingSheet sheet,Point2d at)
    {
        foreach(var t in sheet.HoleTables)
        {
            double w=DrawingHoleTable.WidthMm,h=DrawingHoleTable.HeightMm(t.Rows.Length);
            if(at.X>=t.PositionMm.X&&at.X<=t.PositionMm.X+w&&at.Y>=t.PositionMm.Y&&at.Y<=t.PositionMm.Y+h)return t.Id;
        }
        return null;
    }
    /// <summary>The bend table under the pointer, with the rows of its view's bends as drawn (2026-12-14: it was taken over two rows, whatever it had).</summary>
    internal static Guid? BendTableUnder(TechnicalDrawingSheet sheet,Point2d at)
    {
        foreach(var t in sheet.BendTables)
        {
            var view=sheet.Views.FirstOrDefault(v=>v.Id==t.ViewId);int rows=view is null?0:SheetMetalFlatViews.Shown(view)?.Bends.Length??0;
            double w=DrawingBendTable.WidthMm,h=DrawingBendTable.HeightMm(rows);
            if(at.X>=t.PositionMm.X&&at.X<=t.PositionMm.X+w&&at.Y>=t.PositionMm.Y&&at.Y<=t.PositionMm.Y+h)return t.Id;
        }
        return null;
    }

    /// <summary>A click with a tool. Returns the command its last step makes, or null while more clicks are needed.</summary>
    public async Task<ICadDocumentCommand?> ClickAsync(TechnicalDrawingSheet sheet,Point2d at,CancellationToken token)
    {
        pointer=at;
        switch(Tool)
        {
            case DrawingSheetTool.Place:
            {
                var make=place!;Cancel();return make(at);
            }
            case DrawingSheetTool.Projected:
                return DrawingViewWorkflow.AddProjectedView(sheet.Id,parent!.Value,at);
            case DrawingSheetTool.Line:
            {
                var from=Parent(sheet);
                if(pathKind is not null)return PathClick(sheet,from,at);
                clicks.Add(clicks.Count==2?at:Snap(sheet,from,at,clicks.Count==1?clicks[0]:null));
                if(clicks.Count<3)return null;
                // A place that is refused (on the line itself) is clicked again; the line stays.
                ICadDocumentCommand command;
                try{command=redraw is {} section?Redraw(sheet,from,section,[clicks[0],clicks[1]],clicks[2]):DrawingViewWorkflow.AddCutView(sheet.Id,from.Id,lineKind,clicks[0],clicks[1],clicks[2]);}
                catch{clicks.RemoveAt(2);throw;}
                Cancel();return command;
            }
            case DrawingSheetTool.Detail:
            {
                var from=Parent(sheet);var map=DrawingViewMap.Create(from)??throw CadMessage.Failure("Commands.ProjectedViewNeedsCurrentParent","Refresh the parent view before projecting from it.");
                clicks.Add(clicks.Count==0?Snap(sheet,from,at,null):at);
                if(clicks.Count<3)return null;
                var centre=map.ToView(clicks[0]);var edge=map.ToView(clicks[1]);
                ICadDocumentCommand command;
                try{command=detail!(centre,double.Hypot(edge.X-centre.X,edge.Y-centre.Y),clicks[2]);}
                catch{clicks.RemoveAt(2);throw;}
                Cancel();return command;
            }
            case DrawingSheetTool.Dimension:
            {
                if(flatView is not null||First is null&&DrawingSheetPicks.ViewAt(sheet,at) is {Kind:DrawingViewKind.FlatPattern})return FlatSizeClick(sheet,at);
                if(First is not null&&(!NeedsSecond(measure)||Second is not null))
                {
                    var made=new TechnicalDrawingDimension(Guid.NewGuid(),DatumView!.Value,measure,First,Second,at,0,argb){Chamfer=chamfer};
                    First=null;Second=null;picked=[];
                    return TechnicalDrawingCommands.AddDimension(sheet.Id,made);
                }
                var pick=await document.PickDrawingDatumOnSheetAsync(sheet.Id,at,measure,token).ConfigureAwait(true);
                if(First is null){First=pick.Datum;DatumView=pick.ViewId;Second=null;picked=PickedLines(sheet,at);}
                else
                {
                    if(pick.ViewId!=DatumView)throw CadMessage.Failure("Ui.DrawingSecondLineSameView","Pick the second line in the same view.");
                    if(measure==DrawingMeasureKind.Length)DrawingSheetPicks.CheckLength(document.Session.Snapshot,First,pick.Datum,sheet,pick.ViewId);
                    Second=pick.Datum;picked=picked.AddRange(PickedLines(sheet,at));
                }
                if(replacing is {} old&&(!NeedsSecond(measure)||Second is not null))
                {
                    var command=TechnicalDrawingCommands.ReselectDimension(sheet.Id,old with{ViewId=DatumView!.Value,First=First,Second=Second});
                    Cancel();return command;
                }
                return null;
            }
            case DrawingSheetTool.Leader:
                return await LeaderClickAsync(sheet,at,token).ConfigureAwait(true);
            case DrawingSheetTool.Continue:
            {
                var pick=await document.PickDrawingDatumOnSheetAsync(sheet.Id,at,measure,token).ConfigureAwait(true);
                if(pick.ViewId!=member!.ViewId)throw CadMessage.Failure("Ui.DrawingSecondLineSameView","Pick the second line in the same view.");
                Second=pick.Datum;
                var next=TechnicalDrawingCommands.NextInSet(sheet,member,pick.Datum,DrawingLinearDimensions.IsAlongX(member.Kind)?at.X:at.Y);
                member=next;return TechnicalDrawingCommands.AddDimension(sheet.Id,next);
            }
            case DrawingSheetTool.PickTopology:
            {
                var callback=onTopologyPicked;
                var (viewId,reference)=await document.PickDrawingTopologyOnSheetAsync(sheet.Id,at,token).ConfigureAwait(true);
                Cancel();
                if(callback is not null)await callback(viewId,reference,at).ConfigureAwait(true);
                return null;
            }
            default:return null;
        }
    }

    /// <summary>
    /// 2026-12-10: a click of the size tool on a flat-pattern view: the lines are picked on the developed blank (one for a radius or
    /// diameter, two otherwise; the same line twice gives its length), a size the blank cannot give is refused at once, and the next
    /// click places its text.
    /// </summary>
    private ICadDocumentCommand? FlatSizeClick(TechnicalDrawingSheet sheet,Point2d at)
    {
        var kind=SheetMetalFlatViewCommands.SizeKind(measure);
        if(chamfer)throw CadMessage.Failure("Commands.FlatSizeKindUnsupported","On a flat pattern choose a length, horizontal, vertical, radius or diameter size.");
        if(flatFirst is {} first&&(!NeedsSecond(measure)||flatSecond is not null))
        {
            var size=new DrawingFlatSize(Guid.NewGuid(),flatView!.Value,kind,first,flatSecond,at,0);
            flatFirst=null;flatSecond=null;flatView=null;picked=[];
            return SheetMetalFlatViewCommands.AddSize(sheet.Id,size);
        }
        var under=DrawingSheetPicks.ViewAt(sheet,at);
        var view=flatView is {} id?sheet.Views.First(v=>v.Id==id):under!;
        if(under?.Id!=view.Id)throw CadMessage.Failure("Ui.DrawingSecondLineSameView","Pick the second line in the same view.");
        if(view.StaleReason is not null||SheetMetalFlatViews.Shown(view) is not {} shown||DrawingViewMap.Create(view) is not {} map)
            throw CadMessage.Failure("Commands.FlatViewStale","Refresh the flat-pattern view before adding sizes to it.");
        var pick=SheetMetalFlatViews.Pick(shown,map.ToView(at),SnapMm/view.Scale)??throw CadMessage.Failure("Commands.SheetPickNoLine","Click on a line of a view.");
        bool second=flatFirst is not null;
        if(second)flatSecond=pick;else{flatFirst=pick;flatView=view.Id;}
        // A size the picked lines cannot give is refused now, not once its text is placed.
        if(!NeedsSecond(measure)||second)
            try{_=SheetMetalFlatViews.Measure(shown,new DrawingFlatSize(Guid.NewGuid(),view.Id,kind,flatFirst,flatSecond,at,0));}
            catch{if(second)flatSecond=null;else{flatFirst=null;flatView=null;}throw;}
        picked=second?picked.AddRange(PickedLines(sheet,at)):PickedLines(sheet,at);
        return null;
    }

    /// <summary>What the tool draws over the sheet: the line being drawn, the detail circle, the lines picked for a size, or hover highlight.</summary>
    public ImmutableArray<DrawingPageLine> Preview(TechnicalDrawingSheet sheet)
    {
        var lines=ImmutableArray.CreateBuilder<DrawingPageLine>();lines.AddRange(picked);
        NotePreview(sheet,lines);
        // Subtle stroke highlight under pointer when hovering in pick/dimension tools.
        if(pointer is {} hoverAt&&Tool is DrawingSheetTool.Dimension or DrawingSheetTool.Continue or DrawingSheetTool.PickTopology or DrawingSheetTool.Leader)
            lines.AddRange(PickedLines(sheet,hoverAt));
        void Mark(Point2d p){lines.Add(new(new(p.X-1.2,p.Y),new(p.X+1.2,p.Y),false,.25));lines.Add(new(new(p.X,p.Y-1.2),new(p.X,p.Y+1.2),false,.25));}
        if(pointer is not {} at||sheet.Views.FirstOrDefault(v=>v.Id==parent) is not {} from)return lines.ToImmutable();
        if(Tool==DrawingSheetTool.Line&&pathKind is not null)PathPreview(sheet,from,at,lines,Mark);
        else if(Tool==DrawingSheetTool.Line)
        {
            var next=clicks.Count<2?Snap(sheet,from,at,clicks.Count==1?clicks[0]:null):at;
            if(clicks.Count==0)Mark(next);
            if(clicks.Count>=1)lines.Add(new(clicks[0],clicks.Count==1?next:clicks[1],false,.35,true));
            if(clicks.Count==2)Mark(at);
        }
        else if(Tool==DrawingSheetTool.Detail)
        {
            var centre=clicks.Count>0?clicks[0]:Snap(sheet,from,at,null);Mark(centre);
            if(clicks.Count>=1)
            {
                var edge=clicks.Count>=2?clicks[1]:at;double r=double.Hypot(edge.X-centre.X,edge.Y-centre.Y);
                for(int i=0;i<48;i++){double a=i*Math.Tau/48,b=(i+1)*Math.Tau/48;lines.Add(new(new(centre.X+r*Math.Cos(a),centre.Y+r*Math.Sin(a)),new(centre.X+r*Math.Cos(b),centre.Y+r*Math.Sin(b)),false,.25));}
            }
        }
        return lines.ToImmutable();
    }

    private TechnicalDrawingView Parent(TechnicalDrawingSheet sheet)=>sheet.Views.FirstOrDefault(v=>v.Id==parent)??
        throw CadMessage.Failure("Commands.DrawingViewMissing","Drawing view is missing.");

    /// <summary>The stroke under the click, in page coordinates, to show what was picked.</summary>
    private static ImmutableArray<DrawingPageLine> PickedLines(TechnicalDrawingSheet sheet,Point2d at)
    {
        if(DrawingSheetPicks.StrokeAt(sheet,at) is not {} hit||DrawingViewMap.Create(hit.View) is not {} map)return[];
        var points=hit.Stroke.Points.Select(map.ToPage).ToArray();
        var lines=ImmutableArray.CreateBuilder<DrawingPageLine>();
        for(int i=1;i<points.Length;i++)lines.Add(new(points[i-1],points[i],false,.6));
        if(hit.Stroke.Closed)lines.Add(new(points[^1],points[0],false,.6));
        return lines.ToImmutable();
    }

    /// <summary>
    /// A point of a line drawn on <paramref name="view"/>: the nearest end of a drawn line or centre of a drawn circle or arc within
    /// <see cref="SnapMm"/>; otherwise, for the second point of a line, square to the page when within 1° of it.
    /// </summary>
    public static Point2d Snap(TechnicalDrawingSheet sheet,TechnicalDrawingView view,Point2d at,Point2d? from)
    {
        if(DrawingViewMap.Create(view) is not {} map)return at;
        Point2d? best=null;double nearest=SnapMm;
        void Try(Point2d projected){var p=map.ToPage(projected);double d=double.Hypot(p.X-at.X,p.Y-at.Y);if(d<nearest){nearest=d;best=p;}}
        foreach(var stroke in view.Strokes.Where(s=>s.Kind!=DrawingLineKind.SectionHatch))
        {
            if(!stroke.Closed){Try(stroke.Points[0]);Try(stroke.Points[^1]);}
            if(Centre(stroke.Points) is {} centre)Try(centre);
        }
        if(best is {} snapped)return snapped;
        if(from is {} a)
        {
            double dx=at.X-a.X,dy=at.Y-a.Y,slope=Math.Tan(Math.PI/180);
            if(Math.Abs(dy)<=slope*Math.Abs(dx))return new(at.X,a.Y);
            if(Math.Abs(dx)<=slope*Math.Abs(dy))return new(a.X,at.Y);
        }
        return at;
    }

    /// <summary>The centre of a stroke drawn along a circle (every point at one distance from the circle through three of them), else null.</summary>
    private static Point2d? Centre(ImmutableArray<Point2d> points)
    {
        if(points.Length<8)return null;
        Point2d a=points[0],b=points[points.Length/3],c=points[2*points.Length/3];
        double d=2*(a.X*(b.Y-c.Y)+b.X*(c.Y-a.Y)+c.X*(a.Y-b.Y));if(Math.Abs(d)<1e-12)return null;
        double a2=a.X*a.X+a.Y*a.Y,b2=b.X*b.X+b.Y*b.Y,c2=c.X*c.X+c.Y*c.Y;
        var centre=new Point2d((a2*(b.Y-c.Y)+b2*(c.Y-a.Y)+c2*(a.Y-b.Y))/d,(a2*(c.X-b.X)+b2*(a.X-c.X)+c2*(b.X-a.X))/d);
        double r=double.Hypot(a.X-centre.X,a.Y-centre.Y);
        return r>1e-9&&points.All(p=>Math.Abs(double.Hypot(p.X-centre.X,p.Y-centre.Y)-r)<=1e-6*Math.Max(1,r))?centre:null;
    }

    /// <summary>
    /// 2026-12-14: the row of the sheet's right-click menu that deletes what is under <paramref name="at"/>: the size (or flat-pattern size)
    /// whose text or lines are there, else the view there; null over empty paper, where the menu has no such row. The menu used to delete the
    /// size or view chosen in the lists, wherever the click was.
    /// </summary>
    public static (string Header,ICadDocumentCommand Command)? DeleteAt(TechnicalDrawingSheet sheet,DrawingPageLayout page,Point2d at)
    {
        ArgumentNullException.ThrowIfNull(sheet);ArgumentNullException.ThrowIfNull(page);
        var (view,dimension,flatSize)=Under(sheet,page,at);
        if(dimension is {} d)return(Strings.DrawingDeleteDimension,TechnicalDrawingCommands.DeleteDimension(sheet.Id,d));
        if(flatSize is {} f)return(Strings.DrawingDeleteDimension,SheetMetalFlatViewCommands.DeleteSize(sheet.Id,f));
        return view is {} v?(Strings.DrawingDeleteView,TechnicalDrawingCommands.DeleteView(sheet.Id,v)):null;
    }
    /// <summary>
    /// 2026-12-14: the scroll offset (on one axis) that keeps the paper under the pointer still while the mouse wheel zooms by
    /// <paramref name="ratio"/>. <paramref name="paperBefore"/> and <paramref name="paperAfter"/> are where the paper starts in the scroll
    /// viewer before the zoom and once it is laid out again (at <paramref name="offsetAfter"/>), so the margin around the paper and its
    /// centring count; the wheel used to scale the margin with the paper and drift by it.
    /// </summary>
    public static double ZoomScrollOffset(double offsetAfter,double paperAfter,double paperBefore,double pointer,double ratio)=>
        Math.Max(0,offsetAfter+paperAfter+(pointer-paperBefore)*ratio-pointer);

    /// <summary>The size, flat-pattern size or view under <paramref name="at"/>: a size before the view it is drawn on.</summary>
    internal static (Guid? View,Guid? Dimension,Guid? FlatSize) Under(TechnicalDrawingSheet sheet,DrawingPageLayout page,Point2d at)
    {
        if(DimensionAt(page,at) is {} id)
        {
            if(sheet.Dimensions.Any(d=>d.Id==id))return(null,id,null);
            if(sheet.FlatSizes.Any(s=>s.Id==id))return(null,null,id);
        }
        return(DrawingSheetPicks.ViewAt(sheet,at)?.Id,null,null);
    }

    /// <summary>The size whose text or lines are under the pointer.</summary>
    private static Guid? DimensionAt(DrawingPageLayout page,Point2d at)
    {
        foreach(var label in page.Labels.Reverse())
            if(label.Dimension is {} id&&at.X>=label.Position.X-.5&&at.X<=label.Position.X+label.Text.Length*label.SizeMm*.6+.5&&
               at.Y>=label.Position.Y-label.SizeMm-.5&&at.Y<=label.Position.Y+.5)return id;
        foreach(var line in page.Lines)
            if(line.Dimension is {} id)
            {
                double dx=line.B.X-line.A.X,dy=line.B.Y-line.A.Y,length=dx*dx+dy*dy;
                double t=length<1e-24?0:Math.Clamp(((at.X-line.A.X)*dx+(at.Y-line.A.Y)*dy)/length,0,1);
                if(double.Hypot(line.A.X+dx*t-at.X,line.A.Y+dy*t-at.Y)<=.8)return id;
            }
        return null;
    }
}
