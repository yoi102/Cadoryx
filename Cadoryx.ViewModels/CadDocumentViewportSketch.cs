using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Lang.Strings;
using CommunityToolkit.Mvvm.Input;

namespace Cadoryx.ViewModels;

/// <summary>What a click draws while sketching in the viewport.</summary>
public enum ViewportSketchShape { Line, Arc, Circle, Rectangle }

/// <summary>
/// Sketching straight in the 3D viewport, as other CAD applications sketch on a plane in place. Clicks on the work plane (snapped
/// to the grid like viewport primitives) draw the chosen shape: lines chain from point to point, and a three-point arc (start,
/// end, then a point on the arc) continues the same chain, so lines and arcs make one outline; clicking the first point closes
/// it. Circles (centre, then a point on the circle) and rectangles (two corners) stand on their own. Switching the shape keeps
/// what is drawn. Enter or a double-click keeps everything as one new sketch of the target part (one undo step), Esc drops it.
/// </summary>
public partial class CadDocumentViewModel
{
    public const string ViewportSketchKind="ViewportSketch";
    private const int ArcSegments=48;

    /// <summary>One chain of lines and arcs: segment i runs from point i to point i+1, through Through[i] when it is an arc.</summary>
    private sealed class SketchChain
    {
        public List<Vector3d> Points {get;}=[];
        public List<Vector3d?> Through {get;}=[];
        public bool Closed {get;set;}
    }
    private readonly List<SketchChain> viewportSketchChains=[];
    private readonly List<(ViewportSketchShape Shape,Vector3d A,Vector3d B)> viewportSketchShapes=[];
    private readonly List<Vector3d> viewportSketchPending=[];
    private SketchChain? viewportSketchChain;
    private RigidTransform3d viewportSketchPlane=RigidTransform3d.Identity;
    private ViewportSketchShape viewportSketchShape;

    /// <summary>The points of the chain being drawn (empty once it is closed).</summary>
    public IReadOnlyList<Vector3d> ViewportSketchPoints=>viewportSketchChain?.Points??(IReadOnlyList<Vector3d>)[];
    public bool IsViewportSketching=>IsViewportConstructing&&ToolKind==ViewportSketchKind;
    public ViewportSketchShape ViewportSketchShape=>viewportSketchShape;
    /// <summary>Everything drawn so far: closed or open chains, circles and rectangles.</summary>
    public int ViewportSketchItemCount=>viewportSketchChains.Count(c=>c.Points.Count>1)+viewportSketchShapes.Count;
    private static string SketchText(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;

    /// <summary>Starts sketching with the given shape ("Line", "Arc", "Circle" or "Rectangle"); while sketching it only switches the shape.</summary>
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
        viewportSketchPending.Clear();viewportSketchShape=chosen;
        // Circles and rectangles stand alone: an open chain ends where it is.
        if(chosen is ViewportSketchShape.Circle or ViewportSketchShape.Rectangle)EndChain();
        ToolStatus=ShapeHint();
        OnPropertyChanged(nameof(IsViewportSketching));OnPropertyChanged(nameof(ViewportSketchShape));
    }

    private string ShapeHint()=>viewportSketchShape switch
    {
        ViewportSketchShape.Arc=>SketchText("ViewportSketchArcHint","Arc: click the start, the end, then a point on the arc. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Circle=>SketchText("ViewportSketchCircleHint","Circle: click the centre, then a point on the circle. Enter or double-click keeps the sketch, Esc cancels."),
        ViewportSketchShape.Rectangle=>SketchText("ViewportSketchRectangleHint","Rectangle: click two opposite corners. Enter or double-click keeps the sketch, Esc cancels."),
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

    private IEnumerable<Vector3d> CirclePoints(Vector3d center,Vector3d onCircle)
    {
        var c=Local(center);double r=(Local(onCircle)-c).Length;
        for(int i=0;i<=ArcSegments;i++){double angle=2*Math.PI*i/ArcSegments;yield return World(c.X+r*Math.Cos(angle),c.Y+r*Math.Sin(angle));}
    }

    private IEnumerable<Vector3d> RectanglePoints(Vector3d a,Vector3d b)
    {
        var p=Local(a);var q=Local(b);
        return[World(p.X,p.Y),World(q.X,p.Y),World(q.X,q.Y),World(p.X,q.Y),World(p.X,p.Y)];
    }

    private List<Vector3d> ChainPoints(SketchChain chain)
    {
        var result=new List<Vector3d>();if(chain.Points.Count>0)result.Add(chain.Points[0]);
        for(int i=0;i<chain.Through.Count;i++)
        {
            if(chain.Through[i] is {} through)result.AddRange(ArcPoints(chain.Points[i],through,chain.Points[i+1]).Skip(1));
            else result.Add(chain.Points[i+1]);
        }
        return result;
    }

    /// <summary>A pointer sample on the work plane: a click adds to the sketch. Returns the polylines to show, the pointer's preview last.</summary>
    public IReadOnlyList<IReadOnlyList<Vector3d>> ViewportSketchPointer(Vector3d point,bool click)
    {
        if(!IsViewportSketching)return[];
        if(click)Click(point);
        var lines=new List<IReadOnlyList<Vector3d>>();
        foreach(var chain in viewportSketchChains)if(chain.Points.Count>0)lines.Add(ChainPoints(chain));
        foreach(var (shape,a,b) in viewportSketchShapes)
            lines.Add(shape==ViewportSketchShape.Circle?CirclePoints(a,b).ToArray():RectanglePoints(a,b).ToArray());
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
            ViewportSketchShape.Arc when last is {} start&&viewportSketchPending.Count==1=>ArcPoints(start,point,viewportSketchPending[0]).ToArray(),
            ViewportSketchShape.Line or ViewportSketchShape.Arc when last is {} start=>[start,point],
            _=>[point]
        };
    }

    private void Click(Vector3d point)
    {
        switch(viewportSketchShape)
        {
            case ViewportSketchShape.Circle or ViewportSketchShape.Rectangle:
                if(viewportSketchPending.Count==0){viewportSketchPending.Add(point);return;}
                var first=viewportSketchPending[0];var (p,q)=(Local(first),Local(point));
                bool usable=viewportSketchShape==ViewportSketchShape.Circle?(q-p).Length>1e-6:Math.Abs(q.X-p.X)>1e-6&&Math.Abs(q.Y-p.Y)>1e-6;
                if(!usable)return; // A repeated click (a double-click) adds nothing.
                viewportSketchShapes.Add((viewportSketchShape,first,point));viewportSketchPending.Clear();return;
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
            viewportSketchPending.Clear();AddSegment(chain,end,point);ToolStatus=ShapeHint();return;
        }
        if((point-last).Length<=1e-6)return;
        AddSegment(chain,point,null);
    }

    private void AddSegment(SketchChain chain,Vector3d end,Vector3d? through)
    {
        // Ending on the first point closes the outline (at least three points, or two when an arc is part of the loop).
        bool hasArc=through is not null||chain.Through.Any(t=>t is not null);
        bool closes=(chain.Points.Count>=3||hasArc&&chain.Points.Count>=2)&&(end-chain.Points[0]).Length<CloseTolerance;
        chain.Points.Add(closes?chain.Points[0]:end);chain.Through.Add(through);
        if(closes){chain.Closed=true;EndChain();}
    }

    /// <summary>Keeps what was drawn as a new sketch on the work plane; false (and nothing changes) when nothing complete was drawn.</summary>
    public async Task<bool> FinishViewportSketchAsync()
    {
        if(!IsViewportSketching)return false;
        var chains=viewportSketchChains.Where(c=>c.Points.Count>1).Select(c=>(Points:c.Points.ToArray(),Through:c.Through.ToArray(),c.Closed)).ToArray();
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
            foreach(var (points,through,closed) in chains)
            {
                SketchEntityId? first=null,last=null;
                for(int i=0;i<through.Length;i++)
                {
                    // The closing segment ends on the chain's own first point.
                    SketchEntityId? end=closed&&i==through.Length-1?first:null;
                    if(through[i] is {} on)
                    {
                        draft.AddArc(P(points[i]),P(on),P(points[i+1]),last,null,end);
                        var arc=draft.Value.Arcs[^1];first??=arc.Start;last=arc.End;
                    }
                    else
                    {
                        draft.AddLine(P(points[i]),P(points[i+1]),last,end);
                        var line=draft.Value.Lines[^1];first??=line.Start;last=line.End;
                    }
                }
            }
            foreach(var (shape,a,b) in shapes)
            {
                if(shape==ViewportSketchShape.Circle){var c=P(a);var r=P(b);draft.AddCircle(c,double.Hypot(r.X-c.X,r.Y-c.Y));}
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
