using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>What a click draws while sketching in the viewport.</summary>
public enum ViewportSketchShape { Line, Arc, Circle, Rectangle, Ellipse, Spline }

/// <summary>
/// Sketching straight in the 3D viewport, as other CAD applications sketch on a plane in place. Clicks on the work plane (snapped
/// to the grid like viewport primitives) draw the chosen shape. Lines chain from point to point; a three-point arc (start, end,
/// then a point on the arc) and a spline (its control points, ended by choosing another shape or keeping the sketch) continue the
/// same chain, so lines, arcs and splines make one outline; clicking the first point closes it. A line drawn nearly horizontal or
/// vertical is snapped straight and keeps that relation as a constraint. Circles (centre, then a point on the circle), ellipses
/// (centre, end of the major axis, then a point giving the minor radius) and rectangles (two corners) stand on their own.
/// Switching the shape keeps what is drawn. Enter or a double-click keeps everything as one new sketch of the target part (one
/// undo step), Esc drops it.
/// </summary>
public partial class CadDocumentViewModel
{
    public const string ViewportSketchKind="ViewportSketch";
    private const int ArcSegments=48;
    private const int SplineSegments=64;

    /// <summary>One piece of a chain from point i to point i+1: straight (with an inferred "Horizontal"/"Vertical" relation),
    /// an arc through a point, or a spline through interior control points.</summary>
    private sealed record SketchSegment(Vector3d? Through,Vector3d[]? Controls,string? Relation);
    private sealed class SketchChain
    {
        public List<Vector3d> Points {get;}=[];
        public List<SketchSegment> Segments {get;}=[];
        public bool Closed {get;set;}
    }
    private readonly List<SketchChain> viewportSketchChains=[];
    private readonly List<(ViewportSketchShape Shape,Vector3d A,Vector3d B,Vector3d C)> viewportSketchShapes=[];
    private readonly List<Vector3d> viewportSketchPending=[];
    private SketchChain? viewportSketchChain;
    private RigidTransform3d viewportSketchPlane=RigidTransform3d.Identity;
    private ViewportSketchShape viewportSketchShape;

    /// <summary>The points of the chain being drawn (empty once it is closed).</summary>
    public IReadOnlyList<Vector3d> ViewportSketchPoints=>viewportSketchChain?.Points??(IReadOnlyList<Vector3d>)[];
    public bool IsViewportSketching=>IsViewportConstructing&&ToolKind==ViewportSketchKind;
    public ViewportSketchShape ViewportSketchShape=>viewportSketchShape;
    /// <summary>Everything drawn so far: closed or open chains, circles, ellipses and rectangles.</summary>
    public int ViewportSketchItemCount=>viewportSketchChains.Count(c=>c.Points.Count>1)+viewportSketchShapes.Count;
    private static string SketchText(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;

    /// <summary>Starts sketching with the given shape ("Line", "Arc", "Circle", "Rectangle", "Ellipse" or "Spline"); while
    /// sketching it only switches the shape (a spline being drawn is kept first).</summary>
    [RelayCommand] public void StartViewportSketch(string? shape=null)
    {
        if(IsReadOnly||IsClosingRequested)return;
        var chosen=Enum.TryParse<ViewportSketchShape>(shape,true,out var parsed)?parsed:ViewportSketchShape.Line;
        if(!IsViewportSketching)
        {
            InvalidatePreview();EditingFeature=null;ClearViewportSketch();constructionStage=0;
            if(Selection.Items.FirstOrDefault() is {} selection)SelectedTargetPart=Session.Snapshot.Bodies[selection.BodyId].PartId;
            var plane=WorkPlaneSettings;viewportSketchPlane=new RigidTransform3d(plane.Origin,plane.Rotation);
            ToolKind=ViewportSketchKind;IsViewportConstructing=true;
        }
        string? dropped=CommitPendingSpline();
        viewportSketchPending.Clear();viewportSketchShape=chosen;
        // Circles, ellipses and rectangles stand alone: an open chain ends where it is.
        if(chosen is ViewportSketchShape.Circle or ViewportSketchShape.Rectangle or ViewportSketchShape.Ellipse)EndChain();
        ToolStatus=dropped??ShapeHint();
        OnPropertyChanged(nameof(IsViewportSketching));OnPropertyChanged(nameof(ViewportSketchShape));
    }

    private string ShapeHint()=>viewportSketchShape switch
    {
        ViewportSketchShape.Arc=>SketchText("ViewportSketchArcHint","Arc: click the start, the end, then a point on the arc. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Circle=>SketchText("ViewportSketchCircleHint","Circle: click the centre, then a point on the circle. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Rectangle=>SketchText("ViewportSketchRectangleHint","Rectangle: click two opposite corners. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Ellipse=>SketchText("ViewportSketchEllipseHint","Ellipse: click the centre, the end of the major axis, then a point giving the minor radius. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Spline=>SketchText("ViewportSketchSplineHint","Spline: click its control points (at least four with the start); choose another shape or press Enter to end it, click the first point to close. Esc cancels."),
        _=>SketchText("ViewportSketchHint","Click points on the work plane; click the first point to close. Enter or double-click keeps the sketch, Esc cancels.")
    };

    private Vector3d Local(Vector3d world){var p=viewportSketchPlane.Inverse().Apply(world);return new(p.X,p.Y,0);}
    private Vector3d World(double x,double y)=>viewportSketchPlane.Apply(new(x,y,0));
    private double CloseTolerance=>Math.Max(1e-6,GridSpacingMm*0.5);
    /// <summary>Ends the chain being drawn; a lone start point (no segment yet) is dropped rather than left on screen.</summary>
    private void EndChain()
    {
        if(viewportSketchChain is {Points.Count:<2} lone)viewportSketchChains.Remove(lone);
        viewportSketchChain=null;
    }

    /// <summary>Adds the spline being drawn to its chain; returns a message when it had too few control points and was dropped.</summary>
    private string? CommitPendingSpline()
    {
        if(viewportSketchShape!=ViewportSketchShape.Spline||viewportSketchChain is not {} chain||viewportSketchPending.Count==0)return null;
        var pending=viewportSketchPending.ToArray();viewportSketchPending.Clear();
        if(pending.Length<3)
        {
            if(chain.Points.Count<2)EndChain();
            return SketchText("ViewportSketchSplineTooShort","A spline needs at least four control points; the last one was dropped.");
        }
        AddSegment(chain,pending[^1],new(null,pending[..^1],null));return null;
    }

    /// <summary>The circle through three points of the sketch plane (local coordinates), or null when they lie on a line.</summary>
    private static (double X,double Y,double R)? Circle3(Vector3d a,Vector3d b,Vector3d c)
    {
        double d=2*(a.X*(b.Y-c.Y)+b.X*(c.Y-a.Y)+c.X*(a.Y-b.Y));
        double scale=Math.Max(1,Math.Max((b-a).Length,(c-a).Length));
        if(Math.Abs(d)<1e-9*scale*scale)return null;
        double a2=a.X*a.X+a.Y*a.Y,b2=b.X*b.X+b.Y*b.Y,c2=c.X*c.X+c.Y*c.Y;
        double x=(a2*(b.Y-c.Y)+b2*(c.Y-a.Y)+c2*(a.Y-b.Y))/d,y=(a2*(c.X-b.X)+b2*(a.X-c.X)+c2*(b.X-a.X))/d;
        return(x,y,double.Hypot(a.X-x,a.Y-y));
    }

    /// <summary>World points along the arc from start through a point to end; a straight segment when the three lie on a line.</summary>
    private IEnumerable<Vector3d> ArcPoints(Vector3d start,Vector3d through,Vector3d end)
    {
        Vector3d s=Local(start),t=Local(through),e=Local(end);
        if(Circle3(s,t,e) is not var (x,y,r)){yield return start;yield return end;yield break;}
        double a0=Math.Atan2(s.Y-y,s.X-x),at=Math.Atan2(t.Y-y,t.X-x),a1=Math.Atan2(e.Y-y,e.X-x);
        static double Ccw(double from,double to){var d=(to-from)%(2*Math.PI);return d<0?d+2*Math.PI:d;}
        // Counter-clockwise from the start, the arc reaches the through point before the end; otherwise it runs clockwise.
        double sweep=Ccw(a0,at)<=Ccw(a0,a1)?Ccw(a0,a1):Ccw(a0,a1)-2*Math.PI;
        for(int i=0;i<=ArcSegments;i++){double angle=a0+sweep*i/ArcSegments;yield return World(x+r*Math.Cos(angle),y+r*Math.Sin(angle));}
    }

    /// <summary>World points along the uniform cubic spline of these controls; the control polygon when there are fewer than four.</summary>
    private IEnumerable<Vector3d> SplinePoints(IReadOnlyList<Vector3d> controls)
    {
        if(controls.Count<4){foreach(var c in controls)yield return c;yield break;}
        var definition=CubicSplineDefinition.Uniform([..controls.Select(c=>{var p=Local(c);return new Point2d(p.X,p.Y);})]);
        for(int i=0;i<=SplineSegments;i++){var p=definition.Evaluate(i/(double)SplineSegments).Point;yield return World(p.X,p.Y);}
    }

    private IEnumerable<Vector3d> CirclePoints(Vector3d center,Vector3d onCircle)
    {
        var c=Local(center);double r=(Local(onCircle)-c).Length;
        for(int i=0;i<=ArcSegments;i++){double angle=2*Math.PI*i/ArcSegments;yield return World(c.X+r*Math.Cos(angle),c.Y+r*Math.Sin(angle));}
    }

    /// <summary>The ellipse in sketch coordinates: centre, major-axis vector and minor-axis vector (null when it collapses).</summary>
    private (Point2d Center,Point2d Major,Point2d Minor)? EllipseAxes(Vector3d center,Vector3d majorEnd,Vector3d minorPoint)
    {
        var c=Local(center);var major=Local(majorEnd)-c;var q=Local(minorPoint)-c;
        double length=major.Length;if(length<=1e-6)return null;
        var unit=major/length;var normal=new Vector3d(-unit.Y,unit.X,0);
        double minor=Math.Abs(q.Dot(normal));if(minor<=1e-6)return null;
        return(new(c.X,c.Y),new(major.X,major.Y),new(normal.X*minor,normal.Y*minor));
    }

    private IEnumerable<Vector3d> EllipsePoints(Vector3d center,Vector3d majorEnd,Vector3d minorPoint)
    {
        if(EllipseAxes(center,majorEnd,minorPoint) is not var (c,major,minor)){yield return center;yield return majorEnd;yield break;}
        for(int i=0;i<=ArcSegments;i++)
        {
            double angle=2*Math.PI*i/ArcSegments,cos=Math.Cos(angle),sin=Math.Sin(angle);
            yield return World(c.X+major.X*cos+minor.X*sin,c.Y+major.Y*cos+minor.Y*sin);
        }
    }

    private IEnumerable<Vector3d> RectanglePoints(Vector3d a,Vector3d b)
    {
        var p=Local(a);var q=Local(b);
        return[World(p.X,p.Y),World(q.X,p.Y),World(q.X,q.Y),World(p.X,q.Y),World(p.X,p.Y)];
    }

    private List<Vector3d> ChainPoints(SketchChain chain)
    {
        var result=new List<Vector3d>();if(chain.Points.Count>0)result.Add(chain.Points[0]);
        for(int i=0;i<chain.Segments.Count;i++)
        {
            var segment=chain.Segments[i];
            if(segment.Through is {} through)result.AddRange(ArcPoints(chain.Points[i],through,chain.Points[i+1]).Skip(1));
            else if(segment.Controls is {} controls)result.AddRange(SplinePoints([chain.Points[i],..controls,chain.Points[i+1]]).Skip(1));
            else result.Add(chain.Points[i+1]);
        }
        return result;
    }

    private IReadOnlyList<Vector3d> ShapePoints(ViewportSketchShape shape,Vector3d a,Vector3d b,Vector3d c)=>shape switch
    {
        ViewportSketchShape.Circle=>CirclePoints(a,b).ToArray(),
        ViewportSketchShape.Ellipse=>EllipsePoints(a,b,c).ToArray(),
        _=>RectanglePoints(a,b).ToArray()
    };

    /// <summary>A pointer sample on the work plane: a click adds to the sketch. Returns the polylines to show, the pointer's preview last.</summary>
    public IReadOnlyList<IReadOnlyList<Vector3d>> ViewportSketchPointer(Vector3d point,bool click)
    {
        if(!IsViewportSketching)return[];
        if(click)Click(point);
        var lines=new List<IReadOnlyList<Vector3d>>();
        foreach(var chain in viewportSketchChains)if(chain.Points.Count>0)lines.Add(ChainPoints(chain));
        foreach(var (shape,a,b,c) in viewportSketchShapes)lines.Add(ShapePoints(shape,a,b,c));
        // The spline being drawn stays on screen between clicks.
        if(click&&viewportSketchShape==ViewportSketchShape.Spline&&viewportSketchChain is {Points.Count:>0} drawing&&viewportSketchPending.Count>0)
            lines.Add(SplinePoints([drawing.Points[^1],..viewportSketchPending]).ToArray());
        if(!click)lines.Add(PointerPreview(point));
        return lines;
    }

    private IReadOnlyList<Vector3d> PointerPreview(Vector3d point)
    {
        var last=viewportSketchChain is {Points.Count:>0} chain?chain.Points[^1]:(Vector3d?)null;
        return viewportSketchShape switch
        {
            ViewportSketchShape.Circle when viewportSketchPending.Count==1=>CirclePoints(viewportSketchPending[0],point).ToArray(),
            ViewportSketchShape.Rectangle when viewportSketchPending.Count==1=>RectanglePoints(viewportSketchPending[0],point).ToArray(),
            ViewportSketchShape.Ellipse when viewportSketchPending.Count==1=>[viewportSketchPending[0],point],
            ViewportSketchShape.Ellipse when viewportSketchPending.Count==2=>EllipsePoints(viewportSketchPending[0],viewportSketchPending[1],point).ToArray(),
            ViewportSketchShape.Arc when last is {} start&&viewportSketchPending.Count==1=>ArcPoints(start,point,viewportSketchPending[0]).ToArray(),
            ViewportSketchShape.Spline when last is {} start=>SplinePoints([start,..viewportSketchPending,point]).ToArray(),
            ViewportSketchShape.Line when last is {} start=>[start,InferEnd(viewportSketchChain!,point).End],
            ViewportSketchShape.Arc when last is {} start=>[start,point],
            _=>[point]
        };
    }

    /// <summary>Where a line from the chain's last point to the pointer ends: on the first point when that closes the chain, otherwise
    /// snapped horizontal or vertical (with the relation) when it nearly is, as in the sketch editor.</summary>
    private (Vector3d End,string? Relation,bool Closes) InferEnd(SketchChain chain,Vector3d point)
    {
        var last=chain.Points[^1];
        bool closes=Closable(chain,false)&&(point-chain.Points[0]).Length<CloseTolerance;
        var target=closes?chain.Points[0]:point;
        Vector3d from=Local(last),to=Local(target);
        var (end,relation)=SketchEditorViewModel.InferLine(new(from.X,from.Y),new(to.X,to.Y),closes);
        return(closes?target:World(end.X,end.Y),relation,closes);
    }

    private static bool Closable(SketchChain chain,bool curved)=>
        chain.Points.Count>=3||chain.Points.Count>=2&&(curved||chain.Segments.Any(s=>s.Through is not null||s.Controls is not null));

    private void Click(Vector3d point)
    {
        switch(viewportSketchShape)
        {
            case ViewportSketchShape.Circle or ViewportSketchShape.Rectangle:
                if(viewportSketchPending.Count==0){viewportSketchPending.Add(point);return;}
                var first=viewportSketchPending[0];var (p,q)=(Local(first),Local(point));
                bool usable=viewportSketchShape==ViewportSketchShape.Circle?(q-p).Length>1e-6:Math.Abs(q.X-p.X)>1e-6&&Math.Abs(q.Y-p.Y)>1e-6;
                if(!usable)return; // A repeated click (a double-click) adds nothing.
                viewportSketchShapes.Add((viewportSketchShape,first,point,point));viewportSketchPending.Clear();return;
            case ViewportSketchShape.Ellipse:
                if(viewportSketchPending.Count<2)
                {
                    if(viewportSketchPending.Count==0||(Local(point)-Local(viewportSketchPending[0])).Length>1e-6)viewportSketchPending.Add(point);
                    return;
                }
                if(EllipseAxes(viewportSketchPending[0],viewportSketchPending[1],point) is null)return;
                viewportSketchShapes.Add((ViewportSketchShape.Ellipse,viewportSketchPending[0],viewportSketchPending[1],point));
                viewportSketchPending.Clear();return;
        }
        if(viewportSketchChain is not {} chain)
        {
            chain=new SketchChain();chain.Points.Add(point);viewportSketchChains.Add(chain);viewportSketchChain=chain;return;
        }
        var last=chain.Points[^1];
        if(viewportSketchShape==ViewportSketchShape.Arc)
        {
            // The end first, then a point the arc passes through.
            if(viewportSketchPending.Count==0){if((point-last).Length>1e-6)viewportSketchPending.Add(point);return;}
            var end=viewportSketchPending[0];
            if(Circle3(Local(last),Local(point),Local(end)) is null)
            {ToolStatus=SketchText("ViewportSketchArcStraight","The three arc points lie on a line; click a point off the line.");return;}
            viewportSketchPending.Clear();AddSegment(chain,end,new(point,null,null));ToolStatus=ShapeHint();return;
        }
        if(viewportSketchShape==ViewportSketchShape.Spline)
        {
            var previous=viewportSketchPending.Count>0?viewportSketchPending[^1]:last;
            if((point-previous).Length<=1e-6)return; // A repeated click (a double-click) adds nothing.
            // Clicking the first point closes the outline with the spline: after other segments with at least two control points
            // in between, or as a loop of its own with at least three.
            if((point-chain.Points[0]).Length<CloseTolerance&&(viewportSketchPending.Count>=2&&Closable(chain,true)||viewportSketchPending.Count>=3))
            {var controls=viewportSketchPending.ToArray();viewportSketchPending.Clear();AddSegment(chain,chain.Points[0],new(null,controls,null));return;}
            viewportSketchPending.Add(point);return;
        }
        if((point-last).Length<=1e-6)return;
        var (target,relation,_)=InferEnd(chain,point);
        if((target-last).Length<=1e-6)return;
        AddSegment(chain,target,new(null,null,relation));
    }

    private void AddSegment(SketchChain chain,Vector3d end,SketchSegment segment)
    {
        // Ending on the first point closes the outline (at least three points, or two when a curve is part of the loop, or a spline
        // with three control points in between making the loop on its own).
        bool curved=segment.Through is not null||segment.Controls is not null;
        bool closes=(Closable(chain,curved)||segment.Controls is {Length:>=3})&&(end-chain.Points[0]).Length<CloseTolerance;
        chain.Points.Add(closes?chain.Points[0]:end);chain.Segments.Add(segment);
        if(closes){chain.Closed=true;EndChain();}
    }

    /// <summary>Keeps what was drawn as a new sketch on the work plane; false (and nothing changes) when nothing complete was drawn.</summary>
    public async Task<bool> FinishViewportSketchAsync()
    {
        if(!IsViewportSketching)return false;
        CommitPendingSpline();
        var chains=viewportSketchChains.Where(c=>c.Points.Count>1).Select(c=>(Points:c.Points.ToArray(),Segments:c.Segments.ToArray(),c.Closed)).ToArray();
        var shapes=viewportSketchShapes.ToArray();var plane=viewportSketchPlane;
        CancelViewportSketch();
        if(chains.Length==0&&shapes.Length==0){ToolStatus=SketchText("ViewportSketchTooShort","Click at least two points to draw a line.");return false;}
        try
        {
            var snapshot=Session.Snapshot;
            var parts=snapshot.Definitions.Values.OfType<PartDefinition>().ToArray();
            var part=SelectedTargetPart is {} chosen&&snapshot.Definitions.ContainsKey(chosen)?chosen:
                parts.Length==1?parts[0].Id:throw new CadValidationException(Strings.SelectTargetPart);
            var draft=new SketchDraft(CadSketch.Create(part,Strings.Sketch+" "+(snapshot.Sketches.Count+1),plane));
            var toLocal=plane.Inverse();
            Point2d P(Vector3d world){var p=toLocal.Apply(world);return new(p.X,p.Y);}
            foreach(var (points,segments,closed) in chains)
            {
                SketchEntityId? first=null,last=null;
                for(int i=0;i<segments.Length;i++)
                {
                    // The closing segment ends on the chain's own first point.
                    SketchEntityId? end=closed&&i==segments.Length-1?first:null;
                    var segment=segments[i];
                    if(segment.Through is {} on)
                    {
                        draft.AddArc(P(points[i]),P(on),P(points[i+1]),last,null,end);
                        var arc=draft.Value.Arcs[^1];first??=arc.Start;last=arc.End;
                    }
                    else if(segment.Controls is {} controls)
                    {
                        // A spline cannot start and end on the same point: a loop made of one spline ends on its own point,
                        // held on the start by a coincident constraint.
                        bool loop=closed&&segments.Length==1;
                        draft.AddSpline([P(points[i]),..controls.Select(P),P(points[i+1])],false,last,end);
                        var spline=draft.Value.Splines[^1];first??=spline.Controls[0];last=spline.Controls[^1];
                        if(loop)draft.Change(s=>s with{Constraints=s.Constraints.Add(new CoincidentConstraint(SketchConstraintId.New(),spline.Controls[0],spline.Controls[^1]))});
                    }
                    else
                    {
                        draft.AddLine(P(points[i]),P(points[i+1]),last,end);
                        var line=draft.Value.Lines[^1];first??=line.Start;last=line.End;
                        SketchConstraint? relation=segment.Relation switch
                        {
                            "Horizontal"=>new HorizontalConstraint(SketchConstraintId.New(),line.Id),
                            "Vertical"=>new VerticalConstraint(SketchConstraintId.New(),line.Id),
                            _=>null
                        };
                        if(relation is not null)draft.Change(s=>s with{Constraints=s.Constraints.Add(relation)});
                    }
                }
            }
            foreach(var (shape,a,b,c) in shapes)
            {
                if(shape==ViewportSketchShape.Circle){var center=P(a);var r=P(b);draft.AddCircle(center,double.Hypot(r.X-center.X,r.Y-center.Y));}
                else if(shape==ViewportSketchShape.Ellipse)
                {
                    var (center,major,minor)=EllipseAxes(a,b,c)!.Value;
                    draft.AddEllipse(new SketchEllipseGeometry(center,major,minor,0,Math.Tau));
                }
                else draft.AddRectangle(P(a),P(b));
            }
            await Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new Cadoryx.Sketching.ManagedSketchConstraintSolver()));
            ToolStatus=SketchText("ViewportSketchDone","Sketch added. Open it in the sketch editor to add constraints and dimensions.");
            return true;
        }
        catch(Exception ex){Report(ex);return false;}
    }


    private void ClearViewportSketch()
    {
        viewportSketchChains.Clear();viewportSketchShapes.Clear();viewportSketchPending.Clear();viewportSketchChain=null;
    }

    public void CancelViewportSketch()
    {
        ClearViewportSketch();
        if(ToolKind==ViewportSketchKind){CancelViewportConstruction();ToolKind="Box";}
        OnPropertyChanged(nameof(IsViewportSketching));
    }
}
