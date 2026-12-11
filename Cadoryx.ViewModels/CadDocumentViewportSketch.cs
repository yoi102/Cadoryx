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
/// same chain, so lines, arcs and splines make one outline; clicking the first point closes it. Relations are inferred while
/// drawing, as in the sketch editor, and kept as constraints: a line nearly horizontal or vertical, nearly square to the line
/// before it or nearly parallel to another line drawn is snapped so and gets that relation; a line, arc or spline leaving the end
/// of a curve nearly along it is made tangent to it; a click near the end of another outline, a rectangle corner or a circle
/// centre lands on it and is kept coincident with it. Circles (centre, then a point on the circle), ellipses (centre, end of the
/// major axis, then a point giving the minor radius) and rectangles (two corners) stand on their own. Spline control points can be
/// dragged to reshape the spline while sketching (a tangent start or end slides along its tangent). Switching the shape keeps what
/// is drawn. Enter or a double-click keeps everything as one new sketch of the target part (one undo step), Esc drops it.
/// </summary>
public partial class CadDocumentViewModel
{
    public const string ViewportSketchKind="ViewportSketch";
    private const int ArcSegments=48;
    private const int SplineSegments=64;
    /// <summary>A three-point arc whose start runs within this angle of the curve it continues is made tangent to it (5°).</summary>
    private const double ArcTangentToleranceRadians=5*Math.PI/180;

    /// <summary>One piece of a chain from point i to point i+1: straight, an arc through a point, or a spline through interior
    /// control points; with the relation inferred for it ("Horizontal", "Vertical", "Perpendicular" to the segment before,
    /// "Parallel" to another straight segment, "Tangent" to the segment before).</summary>
    private sealed record SketchSegment(Vector3d? Through,Vector3d[]? Controls,string? Relation,(SketchChain Chain,int Segment)? Parallel=null);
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
    /// <summary>The spline being drawn leaves the chain tangent to the segment before it.</summary>
    private bool viewportSketchSplineTangent;
    private (SketchChain Chain,int Segment,int Control)? viewportSketchDrag;
    private int? viewportSketchDragPending;

    /// <summary>The points of the chain being drawn (empty once it is closed).</summary>
    public IReadOnlyList<Vector3d> ViewportSketchPoints=>viewportSketchChain?.Points??(IReadOnlyList<Vector3d>)[];
    public bool IsViewportSketching=>IsViewportConstructing&&ToolKind==ViewportSketchKind;
    public ViewportSketchShape ViewportSketchShape=>viewportSketchShape;
    /// <summary>Everything drawn so far: closed or open chains, circles, ellipses and rectangles.</summary>
    public int ViewportSketchItemCount=>viewportSketchChains.Count(c=>c.Points.Count>1)+viewportSketchShapes.Count;
    /// <summary>The spline control points that can be dragged: interior controls of drawn splines and of the spline being drawn.</summary>
    public IReadOnlyList<Vector3d> ViewportSketchHandles=>
        [..viewportSketchChains.SelectMany(c=>c.Segments).SelectMany(s=>s.Controls??[]),
         ..viewportSketchShape==ViewportSketchShape.Spline?viewportSketchPending:[]];
    public bool IsViewportSketchDragging=>viewportSketchDrag is not null||viewportSketchDragPending is not null;
    private static string SketchText(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;

    /// <summary>Starts sketching with the given shape ("Line", "Arc", "Circle", "Rectangle", "Ellipse" or "Spline"); while
    /// sketching it only switches the shape (a spline being drawn is kept first).</summary>
    [RelayCommand] public void StartViewportSketch(string? shape=null)
    {
        if(RefuseEdit()||IsReadOnly||IsClosingRequested)return;
        var chosen=Enum.TryParse<ViewportSketchShape>(shape,true,out var parsed)?parsed:ViewportSketchShape.Line;
        if(!IsViewportSketching)
        {
            DeactivateOtherPanelTools(this);
            InvalidatePreview();EditingFeature=null;ModelingMode=CadModelingMode.None;ClearViewportSketch();constructionStage=0;
            if(Selection.Items.FirstOrDefault() is {} selection)SelectedTargetPart=Session.Snapshot.Bodies[selection.BodyId].PartId;
            var plane=WorkPlaneSettings;viewportSketchPlane=new RigidTransform3d(plane.Origin,plane.Rotation);
            ToolKind=ViewportSketchKind;EndSelectionShape();EndWalk(true);IsViewportConstructing=true;
        }
        string? dropped=CommitPendingSpline();
        viewportSketchPending.Clear();viewportSketchSplineTangent=false;viewportSketchShape=chosen;
        viewportSketchDrag=null;viewportSketchDragPending=null;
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
        ViewportSketchShape.Spline=>SketchText("ViewportSketchSplineHint","Spline: click its control points (at least four with the start); choose another shape or press Enter to end it, click the first point to close. Drag a control point (marked with a cross) to reshape it. Esc cancels."),
        _=>SketchText("ViewportSketchHint","Click points on the work plane; click the first point to close. Enter or double-click keeps the sketch, Esc cancels.")
    };

    private Vector3d Local(Vector3d world){var p=viewportSketchPlane.Inverse().Apply(world);return new(p.X,p.Y,0);}
    private Vector3d World(double x,double y)=>viewportSketchPlane.Apply(new(x,y,0));
    private Vector3d World(Vector3d local)=>World(local.X,local.Y);
    private double CloseTolerance=>Math.Max(1e-6,GridSpacingMm*0.5);
    private static Vector3d? Unit(Vector3d v){double length=v.Length;return length>1e-12?v*(1/length):null;}
    private static double Between(Vector3d a,Vector3d b)=>Math.Acos(Math.Clamp(a.Dot(b),-1,1));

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
        bool tangent=viewportSketchSplineTangent;viewportSketchSplineTangent=false;
        if(pending.Length<3)
        {
            if(chain.Points.Count<2)EndChain();
            return SketchText("ViewportSketchSplineTooShort","A spline needs at least four control points; the last one was dropped.");
        }
        AddSegment(chain,pending[^1],new(null,pending[..^1],tangent?"Tangent":null));return null;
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

    /// <summary>The unit directions (local) an arc from s through t to e leaves s and reaches e along.</summary>
    private static (Vector3d Start,Vector3d End)? ArcDirections(Vector3d s,Vector3d t,Vector3d e)
    {
        if(Circle3(s,t,e) is not var (x,y,r)||r<1e-12)return null;
        double sign=(t.X-s.X)*(e.Y-t.Y)-(t.Y-s.Y)*(e.X-t.X)>0?1:-1;
        Vector3d At(Vector3d p)=>new(-(p.Y-y)*sign/r,(p.X-x)*sign/r,0);
        return(At(s),At(e));
    }

    /// <summary>The point halfway along the arc that leaves s along a unit direction and ends at e (local); null when e lies on
    /// that line.</summary>
    private static Vector3d? TangentArcMiddle(Vector3d s,Vector3d direction,Vector3d e)
    {
        var normal=new Vector3d(-direction.Y,direction.X,0);var d=e-s;double across=d.Dot(normal);
        if(Math.Abs(across)<1e-9*Math.Max(1,d.Length))return null;
        double t=d.Dot(d)/(2*across);var c=s+normal*t;double r=Math.Abs(t);
        double a0=Math.Atan2(s.Y-c.Y,s.X-c.X),a1=Math.Atan2(e.Y-c.Y,e.X-c.X),sweep=a1-a0;
        // The centre on the left of the direction turns the arc counter-clockwise.
        if(t>0)while(sweep<=0)sweep+=Math.Tau;else while(sweep>=0)sweep-=Math.Tau;
        double middle=a0+sweep/2;
        return new(c.X+r*Math.Cos(middle),c.Y+r*Math.Sin(middle),0);
    }

    /// <summary>The unit directions (local) segment i of a chain leaves its start and reaches its end along.</summary>
    private (Vector3d Start,Vector3d End)? SegmentDirections(SketchChain chain,int index)
    {
        var s=Local(chain.Points[index]);var e=Local(chain.Points[index+1]);var segment=chain.Segments[index];
        if(segment.Through is {} through)return ArcDirections(s,Local(through),e);
        if(segment.Controls is {Length:>0} controls)
            return Unit(Local(controls[0])-s) is {} start&&Unit(e-Local(controls[^1])) is {} end?(start,end):null;
        return Unit(e-s) is {} along?(along,along):null;
    }
    /// <summary>The direction the chain arrives at its last point along, when it has a segment.</summary>
    private Vector3d? EndDirection(SketchChain chain)=>chain.Segments.Count>0?SegmentDirections(chain,chain.Segments.Count-1)?.End:null;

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
        return Overlay(click?null:point);
    }

    private IReadOnlyList<IReadOnlyList<Vector3d>> Overlay(Vector3d? pointer)
    {
        var lines=new List<IReadOnlyList<Vector3d>>();
        foreach(var chain in viewportSketchChains)if(chain.Points.Count>0)lines.Add(ChainPoints(chain));
        foreach(var (shape,a,b,c) in viewportSketchShapes)lines.Add(ShapePoints(shape,a,b,c));
        // The spline being drawn stays on screen between clicks.
        if(pointer is null&&viewportSketchShape==ViewportSketchShape.Spline&&viewportSketchChain is {Points.Count:>0} drawing&&viewportSketchPending.Count>0)
            lines.Add(SplinePoints([drawing.Points[^1],..viewportSketchPending]).ToArray());
        if(pointer is {} point)lines.Add(PointerPreview(point));
        return lines;
    }

    /// <summary>
    /// Starts dragging the spline control point nearest a press on the work plane, when one lies within the tolerance (the window
    /// passes a few pixels in millimetres). False when nothing is there, so the press stays an ordinary click.
    /// </summary>
    public bool BeginViewportSketchDrag(Vector3d point,double toleranceMm)
    {
        if(!IsViewportSketching)return false;
        double best=Math.Max(1e-9,toleranceMm);(SketchChain,int,int)? found=null;int? pending=null;
        foreach(var chain in viewportSketchChains)
            for(int i=0;i<chain.Segments.Count;i++)
                if(chain.Segments[i].Controls is {} controls)
                    for(int k=0;k<controls.Length;k++)
                        if((controls[k]-point).Length is var distance&&distance<=best){best=distance;found=(chain,i,k);pending=null;}
        if(viewportSketchShape==ViewportSketchShape.Spline)
            for(int k=0;k<viewportSketchPending.Count;k++)
                if((viewportSketchPending[k]-point).Length is var distance&&distance<=best){best=distance;pending=k;found=null;}
        viewportSketchDrag=found;viewportSketchDragPending=pending;
        return IsViewportSketchDragging;
    }

    /// <summary>Moves the dragged control point to the pointer (a tangent start or end slides along its tangent); the release ends
    /// the drag. Returns the polylines to show.</summary>
    public IReadOnlyList<IReadOnlyList<Vector3d>> ViewportSketchDrag(Vector3d point,bool release)
    {
        if(!IsViewportSketching)return[];
        if(viewportSketchDrag is var (chain,index,control))
        {
            var segment=chain.Segments[index];var controls=segment.Controls!.ToArray();
            controls[control]=Constrained(chain,index,control,controls.Length,point);
            chain.Segments[index]=segment with{Controls=controls};
            // The spline being drawn on from this one keeps starting along its (new) end tangent.
            if(ReferenceEquals(chain,viewportSketchChain)&&index==chain.Segments.Count-1&&viewportSketchSplineTangent&&
               viewportSketchPending.Count>0&&EndDirection(chain) is {} end)
                viewportSketchPending[0]=AlongTangent(chain.Points[^1],end,viewportSketchPending[0]);
        }
        else if(viewportSketchDragPending is {} k&&k<viewportSketchPending.Count)
        {
            var target=point;
            if(k==0&&viewportSketchSplineTangent&&viewportSketchChain is {} drawing&&EndDirection(drawing) is {} along)
                target=AlongTangent(drawing.Points[^1],along,point);
            viewportSketchPending[k]=target;
        }
        if(release)EndViewportSketchDrag();
        return Overlay(null);
    }
    /// <summary>Ends a drag where the point is (a release away from the work plane).</summary>
    public void EndViewportSketchDrag(){viewportSketchDrag=null;viewportSketchDragPending=null;}

    /// <summary>How near (in screen pixels) a press must be to a spline control point to drag it, and how wide its cross is.</summary>
    public const double ViewportSketchGripPixels=8,ViewportSketchMarkPixels=6;
    /// <summary>A press on the work plane while sketching, at the given screen scale: drags the control point under it (within
    /// <see cref="ViewportSketchGripPixels"/>); false when there is none or the scale is unknown, so the press stays a click.</summary>
    public bool ViewportSketchPress(Vector3d point,double pixelsPerMillimeter)=>
        pixelsPerMillimeter>0&&double.IsFinite(pixelsPerMillimeter)&&BeginViewportSketchDrag(point,ViewportSketchGripPixels/pixelsPerMillimeter);
    /// <summary>
    /// A pointer move or release while sketching (null: the pointer is off the work plane). Drags the pressed control point or
    /// draws as usual, and returns what to show with the crosses on the control points; off the plane a release still ends the
    /// drag (so the point does not follow the pointer afterwards) and the status says to change the view, and null is returned.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<Vector3d>>? ViewportSketchSample(Vector3d? point,bool click,double pixelsPerMillimeter)
    {
        if(point is not {} at)
        {
            if(click)EndViewportSketchDrag();
            ToolStatus=SketchText("ViewportPlaneUnavailable","Switch to a top or axonometric view.");
            return null;
        }
        var lines=IsViewportSketchDragging?ViewportSketchDrag(at,click):ViewportSketchPointer(at,click);
        return[..lines,..ViewportSketchHandleMarks(pixelsPerMillimeter)];
    }
    /// <summary>A small cross on the work plane (<see cref="ViewportSketchMarkPixels"/> across at the given screen scale) on each
    /// control point that can be dragged; none when the scale is unknown.</summary>
    public IReadOnlyList<IReadOnlyList<Vector3d>> ViewportSketchHandleMarks(double pixelsPerMillimeter)
    {
        if(!(pixelsPerMillimeter>0)||!double.IsFinite(pixelsPerMillimeter))return[];
        double half=ViewportSketchMarkPixels/2/pixelsPerMillimeter;var rotation=viewportSketchPlane.Rotation;
        var x=rotation.Rotate(new Vector3d(half,0,0));var y=rotation.Rotate(new Vector3d(0,half,0));
        return[..ViewportSketchHandles.SelectMany(h=>new IReadOnlyList<Vector3d>[]{[h-x,h+x],[h-y,h+y]})];
    }

    /// <summary>Where a dragged spline control may go: the first one of a spline leaving tangent stays on that tangent, and the last
    /// one before a tangent joint stays on the next segment's tangent.</summary>
    private Vector3d Constrained(SketchChain chain,int index,int control,int count,Vector3d point)
    {
        if(control==0&&chain.Segments[index].Relation=="Tangent"&&index>0&&SegmentDirections(chain,index-1)?.End is {} along)
            return AlongTangent(chain.Points[index],along,point);
        if(control==count-1&&index+1<chain.Segments.Count&&chain.Segments[index+1].Relation=="Tangent"&&
           SegmentDirections(chain,index+1)?.Start is {} next)
            return AlongTangent(chain.Points[index+1],next*-1,point);
        return point;
    }
    /// <summary>The pointer moved onto the ray from a joint along a unit direction (kept a little ahead of the joint).</summary>
    private Vector3d AlongTangent(Vector3d joint,Vector3d along,Vector3d point)
    {
        var from=Local(joint);double reach=Math.Max(GridSpacingMm*0.1,(Local(point)-from).Dot(along));
        return World(from+along*reach);
    }

    /// <summary>
    /// A click near the end of another outline, a rectangle corner or a circle centre lands on it (kept coincident when the sketch is
    /// kept); the chain being drawn is left out (its own first point closes it instead).
    /// </summary>
    private Vector3d SnapToJoint(Vector3d point,SketchChain? own)
    {
        double best=CloseTolerance;Vector3d? found=null;
        void Consider(Vector3d candidate){double d=(candidate-point).Length;if(d<best){best=d;found=candidate;}}
        foreach(var chain in viewportSketchChains)
        {
            if(ReferenceEquals(chain,own)||chain.Points.Count==0)continue;
            Consider(chain.Points[0]);Consider(chain.Points[^1]);
            for(int i=1;i<chain.Points.Count-1;i++)Consider(chain.Points[i]);
        }
        foreach(var (shape,a,b,_) in viewportSketchShapes)
        {
            if(shape is ViewportSketchShape.Circle)Consider(a);
            else if(shape is ViewportSketchShape.Rectangle){foreach(var corner in RectanglePoints(a,b).Take(4))Consider(corner);}
        }
        return found??point;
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
            ViewportSketchShape.Arc when last is {} start&&viewportSketchPending.Count==1=>ArcPoints(start,ArcThrough(viewportSketchChain!,point,viewportSketchPending[0]).Through,viewportSketchPending[0]).ToArray(),
            ViewportSketchShape.Spline when last is {} start=>SplinePoints([start,..viewportSketchPending,viewportSketchPending.Count==0?SplineStart(viewportSketchChain!,point).Control:point]).ToArray(),
            ViewportSketchShape.Line when last is {} start=>[start,InferEnd(viewportSketchChain!,point).End],
            ViewportSketchShape.Arc when last is {} start=>[start,point],
            _=>[point]
        };
    }

    /// <summary>
    /// Where a line from the chain's last point to the pointer ends, and the relation it keeps: on the first point when that closes
    /// the chain, otherwise on a nearby joint or snapped as the sketch editor does (horizontal or vertical first), else square to
    /// the line before it, along the curve before it (tangent) or parallel to another line drawn, whichever it is nearest (within
    /// the editor's inference angle). An end that cannot move (the first point, a joint) keeps a relation only when it holds exactly.
    /// </summary>
    private (Vector3d End,SketchSegment Segment,bool Closes) InferEnd(SketchChain chain,Vector3d point,bool forceClose=false)
    {
        var last=chain.Points[^1];
        bool closes=forceClose||Closable(chain,false)&&(point-chain.Points[0]).Length<CloseTolerance;
        // A snapped end that lands by the first point closes the chain there instead (keeping only relations that hold exactly).
        (Vector3d,SketchSegment,bool) Snapped(Vector3d end,SketchSegment segment)=>
            !closes&&Closable(chain,false)&&(end-chain.Points[0]).Length<CloseTolerance?InferEnd(chain,chain.Points[0],true):(end,segment,false);
        var target=closes?chain.Points[0]:SnapToJoint(point,chain);
        bool fixedEnd=closes||!target.Equals(point);
        Vector3d from=Local(last),to=Local(target);
        var (end,relation)=SketchEditorViewModel.InferLine(new(from.X,from.Y),new(to.X,to.Y),fixedEnd);
        if(relation is not null)return fixedEnd?(target,new(null,null,relation),closes):Snapped(World(end.X,end.Y),new(null,null,relation));
        var d=to-from;if(Unit(d) is not {} direction)return(target,new(null,null,null),closes);
        (double Deviation,Vector3d Along,string Relation,(SketchChain,int)? Parallel)? best=null;
        void Consider(Vector3d along,string name,(SketchChain,int)? parallel=null)
        {
            double deviation=Math.Acos(Math.Clamp(Math.Abs(direction.Dot(along)),0,1));
            if(deviation<=SketchEditorViewModel.InferenceToleranceRadians&&(best is null||deviation<best.Value.Deviation))
                best=(deviation,along.Dot(direction)>=0?along:along*-1,name,parallel);
        }
        int previous=chain.Segments.Count-1;
        if(previous>=0&&SegmentDirections(chain,previous) is {} before)
        {
            if(chain.Segments[previous] is {Through:null,Controls:null})Consider(new Vector3d(-before.End.Y,before.End.X,0),"Perpendicular");
            else if(before.End.Dot(direction)>0)Consider(before.End,"Tangent");
        }
        foreach(var other in viewportSketchChains)
            for(int i=0;i<other.Segments.Count;i++)
            {
                if(other.Segments[i] is not {Through:null,Controls:null}||ReferenceEquals(other,chain)&&i==previous)continue;
                if(Unit(Local(other.Points[i+1])-Local(other.Points[i])) is {} along)Consider(along,"Parallel",(other,i));
            }
        if(best is not {} chosen)return(target,new(null,null,null),closes);
        if(fixedEnd)return(target,chosen.Deviation<1e-9?new(null,null,chosen.Relation,chosen.Parallel):new(null,null,null),closes);
        return Snapped(World(from+chosen.Along*d.Dot(chosen.Along)),new(null,null,chosen.Relation,chosen.Parallel));
    }

    /// <summary>The point an arc passes through: the one clicked, or (when the arc then starts within a few degrees of the curve
    /// before it) the middle of the arc tangent to that curve, kept with the relation.</summary>
    private (Vector3d Through,bool Tangent) ArcThrough(SketchChain chain,Vector3d point,Vector3d end)
    {
        var start=Local(chain.Points[^1]);
        if(EndDirection(chain) is {} along&&ArcDirections(start,Local(point),Local(end)) is {} arc&&
           Between(arc.Start,along)<=ArcTangentToleranceRadians&&TangentArcMiddle(start,along,Local(end)) is {} middle)
            return(World(middle),true);
        return(point,false);
    }

    /// <summary>The first control of a spline leaving the chain: on the tangent of the curve before it when nearly along it.</summary>
    private (Vector3d Control,bool Tangent) SplineStart(SketchChain chain,Vector3d point)
    {
        var start=chain.Points[^1];
        if(EndDirection(chain) is {} along&&Unit(Local(point)-Local(start)) is {} direction&&
           Between(direction,along)<=SketchEditorViewModel.InferenceToleranceRadians)
            return(AlongTangent(start,along,point),true);
        return(point,false);
    }

    private static bool Closable(SketchChain chain,bool curved)=>
        chain.Points.Count>=3||chain.Points.Count>=2&&(curved||chain.Segments.Any(s=>s.Through is not null||s.Controls is not null));

    private void Click(Vector3d point)
    {
        switch(viewportSketchShape)
        {
            case ViewportSketchShape.Circle or ViewportSketchShape.Rectangle:
                point=SnapToJoint(point,null);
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
            chain=new SketchChain();chain.Points.Add(SnapToJoint(point,null));viewportSketchChains.Add(chain);viewportSketchChain=chain;return;
        }
        var last=chain.Points[^1];
        if(viewportSketchShape==ViewportSketchShape.Arc)
        {
            // The end first, then a point the arc passes through.
            if(viewportSketchPending.Count==0)
            {
                bool closing=Closable(chain,true)&&(point-chain.Points[0]).Length<CloseTolerance;
                var end=closing?chain.Points[0]:SnapToJoint(point,chain);
                if((end-last).Length>1e-6)viewportSketchPending.Add(end);
                return;
            }
            var arcEnd=viewportSketchPending[0];
            if(Circle3(Local(last),Local(point),Local(arcEnd)) is null)
            {ToolStatus=SketchText("ViewportSketchArcStraight","The three arc points lie on a line; click a point off the line.");return;}
            var (through,tangent)=ArcThrough(chain,point,arcEnd);
            viewportSketchPending.Clear();AddSegment(chain,arcEnd,new(through,null,tangent?"Tangent":null));ToolStatus=ShapeHint();return;
        }
        if(viewportSketchShape==ViewportSketchShape.Spline)
        {
            var previous=viewportSketchPending.Count>0?viewportSketchPending[^1]:last;
            if((point-previous).Length<=1e-6)return; // A repeated click (a double-click) adds nothing.
            // Clicking the first point closes the outline with the spline: after other segments with at least two control points
            // in between, or as a loop of its own with at least three.
            if((point-chain.Points[0]).Length<CloseTolerance&&(viewportSketchPending.Count>=2&&Closable(chain,true)||viewportSketchPending.Count>=3))
            {
                var controls=viewportSketchPending.ToArray();bool tangent=viewportSketchSplineTangent;
                viewportSketchPending.Clear();viewportSketchSplineTangent=false;
                AddSegment(chain,chain.Points[0],new(null,controls,tangent?"Tangent":null));return;
            }
            if(viewportSketchPending.Count==0)
            {
                var (control,tangent)=SplineStart(chain,point);
                viewportSketchSplineTangent=tangent;viewportSketchPending.Add(tangent?control:SnapToJoint(point,chain));return;
            }
            viewportSketchPending.Add(SnapToJoint(point,chain));return;
        }
        if((point-last).Length<=1e-6)return;
        var (target,segment,_)=InferEnd(chain,point);
        if((target-last).Length<=1e-6)return;
        AddSegment(chain,target,segment);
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

    /// <summary>Keeps what was drawn as a new sketch on the work plane; false (and nothing changes) when nothing complete was drawn, and false with the drawing kept for another try when the sketch cannot be solved.</summary>
    public async Task<bool> FinishViewportSketchAsync()
    {
        if(!IsViewportSketching)return false;
        CommitPendingSpline();
        var chains=viewportSketchChains.Where(c=>c.Points.Count>1).ToArray();
        var shapes=viewportSketchShapes.ToArray();var plane=viewportSketchPlane;
        // What was drawn stays on screen until the sketch is kept, so a sketch the solver refuses can be fixed or dropped with Esc.
        if(chains.Length==0&&shapes.Length==0){CancelViewportSketch();ToolStatus=SketchText("ViewportSketchTooShort","Click at least two points to draw a line.");return false;}
        try
        {
            var snapshot=Session.Snapshot;
            var parts=snapshot.Definitions.Values.OfType<PartDefinition>().ToArray();
            // The first sketch of a new document makes its part, as the sketch editor does (2026-12-06: a new document has no
            // part, and the sketch drawn in the view was refused with "Select a target part" when there was none to select).
            string? newPartName=null;DefinitionId part;
            if(SelectedTargetPart is {} chosen&&snapshot.Definitions.ContainsKey(chosen))part=chosen;
            else if(parts.Length==1)part=parts[0].Id;
            else if(parts.Length==0){part=DefinitionId.New();newPartName=Strings.Part;}
            else throw new CadValidationException(Strings.SelectTargetPart);
            var draft=new SketchDraft(CadSketch.Create(part,Strings.Sketch+" "+(snapshot.Sketches.Count+1),plane));
            var toLocal=plane.Inverse();
            Point2d P(Vector3d world){var p=toLocal.Apply(world);return new(p.X,p.Y);}
            void Constrain(SketchConstraint constraint)=>draft.Change(s=>s with{Constraints=s.Constraints.Add(constraint)});
            // Each segment's entity and its start point, for the relations between segments.
            var entities=new Dictionary<(SketchChain,int),(SketchEntityId Id,SketchEntityId Start)>();
            foreach(var chain in chains)
            {
                var (points,segments,closed)=(chain.Points,chain.Segments,chain.Closed);
                SketchEntityId? first=null,last=null;
                for(int i=0;i<segments.Count;i++)
                {
                    // The closing segment ends on the chain's own first point.
                    SketchEntityId? end=closed&&i==segments.Count-1?first:null;
                    var segment=segments[i];
                    if(segment.Through is {} on)
                    {
                        draft.AddArc(P(points[i]),P(on),P(points[i+1]),last,null,end);
                        var arc=draft.Value.Arcs[^1];first??=arc.Start;last=arc.End;entities[(chain,i)]=(arc.Id,arc.Start);
                    }
                    else if(segment.Controls is {} controls)
                    {
                        // A spline cannot start and end on the same point: a loop made of one spline ends on its own point,
                        // held on the start by a coincident constraint.
                        bool loop=closed&&segments.Count==1;
                        draft.AddSpline([P(points[i]),..controls.Select(P),P(points[i+1])],false,last,end);
                        var spline=draft.Value.Splines[^1];first??=spline.Controls[0];last=spline.Controls[^1];
                        entities[(chain,i)]=(spline.Id,spline.Controls[0]);
                        if(loop)Constrain(new CoincidentConstraint(SketchConstraintId.New(),spline.Controls[0],spline.Controls[^1]));
                    }
                    else
                    {
                        draft.AddLine(P(points[i]),P(points[i+1]),last,end);
                        var line=draft.Value.Lines[^1];first??=line.Start;last=line.End;entities[(chain,i)]=(line.Id,line.Start);
                    }
                }
            }
            // The relations inferred while drawing.
            foreach(var chain in chains)
                for(int i=0;i<chain.Segments.Count;i++)
                {
                    var segment=chain.Segments[i];var self=entities[(chain,i)];
                    // Two segments closing a loop share both ends: no single tangent joint.
                    bool joint=i>0&&!(chain.Closed&&chain.Segments.Count==2);
                    SketchConstraint? relation=segment.Relation switch
                    {
                        "Horizontal"=>new HorizontalConstraint(SketchConstraintId.New(),self.Id),
                        "Vertical"=>new VerticalConstraint(SketchConstraintId.New(),self.Id),
                        "Perpendicular" when i>0=>new PerpendicularConstraint(SketchConstraintId.New(),entities[(chain,i-1)].Id,self.Id),
                        "Parallel" when segment.Parallel is {} other&&entities.TryGetValue(other,out var to)=>
                            new ParallelConstraint(SketchConstraintId.New(),to.Id,self.Id),
                        "Tangent" when joint=>
                            new EndpointTangentConstraint(SketchConstraintId.New(),entities[(chain,i-1)].Id,self.Id,self.Start),
                        _=>null
                    };
                    if(relation is not null)Constrain(relation);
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
            KeepCoincident(draft);
            await Session.ExecuteAsync(new UpsertSketchCommand(draft.Value,new Cadoryx.Sketching.ManagedSketchConstraintSolver(),newPartName:newPartName));
            // The sketch just drawn is the one the sketch commands act on next (Edit sketch, Extrude sketch), as one kept in the
            // sketch editor is: before 2026-12-06 it had to be found and clicked in the model tree first.
            SelectedSketchId=draft.Value.Id;SelectedTargetPart=part;
            CancelViewportSketch();
            ToolStatus=SketchText("ViewportSketchDone","Sketch added. Open it in the sketch editor to add constraints and dimensions.");
            return true;
        }
        catch(Exception ex){Report(ex);return false;}
    }

    /// <summary>
    /// Ends that landed on each other (outline ends, rectangle corners, circle centres) are kept together with coincident
    /// constraints. A rectangle is already held in place, so two rectangle corners are never joined to each other.
    /// </summary>
    private static void KeepCoincident(SketchDraft draft)
    {
        var sketch=draft.Value;
        var position=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        var held=RectangleCorners(sketch);
        var ends=sketch.Lines.SelectMany(l=>new[]{l.Start,l.End}).Concat(sketch.Arcs.SelectMany(a=>new[]{a.Start,a.End}))
            .Concat(sketch.Splines.SelectMany(s=>new[]{s.Controls[0],s.Controls[^1]})).Concat(sketch.Circles.Select(c=>c.Center)).Distinct();
        var joined=sketch.Constraints.OfType<CoincidentConstraint>().SelectMany(c=>new[]{(c.A,c.B),(c.B,c.A)}).ToHashSet();
        // Ends within a micrometre of the first end of a group belong to it.
        var groups=new List<List<SketchEntityId>>();
        foreach(var id in ends)
        {
            var p=position[id];
            var group=groups.FirstOrDefault(g=>double.Hypot(position[g[0]].X-p.X,position[g[0]].Y-p.Y)<=1e-6);
            if(group is null)groups.Add([id]);else group.Add(id);
        }
        foreach(var members in groups.Where(g=>g.Count>1))
        {
            // At most one rectangle corner per place, joined to everything else there.
            var corner=members.FirstOrDefault(held.Contains);
            members.RemoveAll(held.Contains);
            if(corner!=default)members.Insert(0,corner);
            for(int k=1;k<members.Count;k++)
                if(!joined.Contains((members[0],members[k])))
                    draft.Change(s=>s with{Constraints=s.Constraints.Add(new CoincidentConstraint(SketchConstraintId.New(),members[0],members[k]))});
        }
    }
    /// <summary>
    /// The corner points of rectangles: each is held by a fixed corner with x and y offsets to its two neighbours, and the fourth
    /// corner is the far end of the sides from those neighbours (only rectangle sides end on rectangle corners).
    /// </summary>
    private static HashSet<SketchEntityId> RectangleCorners(CadSketch sketch)
    {
        var held=sketch.Constraints.OfType<FixPointConstraint>().Select(f=>f.Point).ToHashSet();
        var neighbours=sketch.Constraints.OfType<OffsetXConstraint>().Where(o=>held.Contains(o.A)).Select(o=>o.B)
            .Concat(sketch.Constraints.OfType<OffsetYConstraint>().Where(o=>held.Contains(o.A)).Select(o=>o.B)).ToHashSet();
        held.UnionWith(neighbours);
        foreach(var line in sketch.Lines.Where(l=>neighbours.Contains(l.Start)||neighbours.Contains(l.End))){held.Add(line.Start);held.Add(line.End);}
        return held;
    }

    private void ClearViewportSketch()
    {
        viewportSketchChains.Clear();viewportSketchShapes.Clear();viewportSketchPending.Clear();viewportSketchChain=null;
        viewportSketchSplineTangent=false;viewportSketchDrag=null;viewportSketchDragPending=null;
    }

    public void CancelViewportSketch()
    {
        ClearViewportSketch();
        if(ToolKind==ViewportSketchKind){CancelViewportConstruction();ToolKind="Box";}
        OnPropertyChanged(nameof(IsViewportSketching));
    }
}
