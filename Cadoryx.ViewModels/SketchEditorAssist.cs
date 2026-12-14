using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using CommunityToolkit.Mvvm.ComponentModel;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>How fully the draft is constrained, from the background solve: drawn blue, black (dark) or red as elsewhere.
/// Conflicting only when the solver proved it; NotSolved when it found no solution without proving there is none; TooLarge past its budget.</summary>
public enum SketchConstraintState { Unknown, UnderConstrained, FullyConstrained, Conflicting, NotSolved, TooLarge }

/// <summary>
/// Sketching as in other CAD sketchers: lines chain, near-horizontal or near-vertical lines snap and get the
/// relation, clicking geometry with the Dimension tool adds a driving dimension, and the sketch shows whether it is
/// fully constrained after every change.
/// </summary>
public partial class SketchEditorViewModel
{
    /// <summary>Lines within this angle of horizontal or vertical snap to it (about 3°).</summary>
    public const double InferenceToleranceRadians=3*Math.PI/180;
    [ObservableProperty] private SketchConstraintState constraintState;
    [ObservableProperty] private int? liveDegreesOfFreedom;
    private CancellationTokenSource? liveSolve;
    /// <summary>"Fully constrained", "Under-constrained: n degrees of freedom", "Conflicting constraints", or why it could not be told.</summary>
    public string ConstraintStateText=>ConstraintState switch
    {
        // An empty sketch has no degrees of freedom, but calling it fully constrained only misleads.
        SketchConstraintState.FullyConstrained when Draft.Value.Points.IsDefaultOrEmpty=>"",
        SketchConstraintState.FullyConstrained=>Text("SketchFullyConstrained","Fully constrained"),
        SketchConstraintState.UnderConstrained=>string.Format(Text("SketchUnderConstrainedFormat","Under-constrained: {0} degrees of freedom"),LiveDegreesOfFreedom?.ToString()??"?"),
        SketchConstraintState.Conflicting=>Text("SketchConflicting","Conflicting constraints"),
        SketchConstraintState.NotSolved=>Text("SketchNotSolved","No solution found (not proved conflicting)"),
        SketchConstraintState.TooLarge=>Text("SketchTooLarge","Too many constraints to check"),
        _=>"",
    };
    private static string Text(string key,string fallback)=>Strings.ResourceManager.GetString(key,Strings.Culture)??fallback;
    partial void OnConstraintStateChanged(SketchConstraintState value)=>OnPropertyChanged(nameof(ConstraintStateText));
    partial void OnLiveDegreesOfFreedomChanged(int? value)=>OnPropertyChanged(nameof(ConstraintStateText));
    /// <summary>Raised when the Dimension tool added a dimension, so the window can focus its value.</summary>
    public event EventHandler? DimensionAdded;

    /// <summary>
    /// Where a line from <paramref name="start"/> towards <paramref name="end"/> should end, and whether it is horizontal
    /// ("Horizontal") or vertical ("Vertical"). A fixed end (an existing point) is never moved.
    /// </summary>
    public static (Point2d End,string? Relation) InferLine(Point2d start,Point2d end,bool endFixed)
    {
        double dx=end.X-start.X,dy=end.Y-start.Y;
        if(Math.Abs(dx)<1e-12&&Math.Abs(dy)<1e-12)return (end,null);
        double angle=Math.Atan2(Math.Abs(dy),Math.Abs(dx));
        if(angle<=InferenceToleranceRadians)return endFixed?(end,Math.Abs(dy)<1e-9?"Horizontal":null):(new(end.X,start.Y),"Horizontal");
        if(Math.PI/2-angle<=InferenceToleranceRadians)return endFixed?(end,Math.Abs(dx)<1e-9?"Vertical":null):(new(start.X,end.Y),"Vertical");
        return (end,null);
    }

    /// <summary>
    /// Context-aware line inference: Horizontal, Vertical, Perpendicular to an adjacent line at <paramref name="startId"/>, or Parallel to an existing line.
    /// </summary>
    public static (Point2d End,string? Relation,SketchEntityId? ReferenceLine) InferLine(CadSketch sketch,Point2d start,Point2d end,SketchEntityId? startId,bool endFixed)
    {
        var (basicEnd,basicRel)=InferLine(start,end,endFixed);
        if(basicRel is not null)return (basicEnd,basicRel,null);
        double dx=end.X-start.X,dy=end.Y-start.Y,len=double.Hypot(dx,dy);
        if(len<1e-9)return (end,null,null);
        var pts=sketch.Points.ToDictionary(p=>p.Id,p=>p.Position);
        // Prefer perpendicular to a line already meeting startId.
        if(startId is {} sid)
        {
            foreach(var line in sketch.Lines)
            {
                if(line.Start!=sid&&line.End!=sid)continue;
                var a=pts[line.Start];var b=pts[line.End];
                double ux=b.X-a.X,uy=b.Y-a.Y,ul=double.Hypot(ux,uy);
                if(ul<1e-9)continue;
                ux/=ul;uy/=ul;
                double dot=Math.Abs((dx*ux+dy*uy)/len);
                if(Math.Asin(Math.Clamp(dot,0,1))<=InferenceToleranceRadians)
                {
                    if(endFixed)return Math.Abs(dot)<1e-6?(end,"Perpendicular",line.Id):(end,null,null);
                    double nx=-uy,ny=ux;double proj=dx*nx+dy*ny;
                    return (new(start.X+nx*proj,start.Y+ny*proj),"Perpendicular",line.Id);
                }
            }
        }
        // Check parallel to any existing non-degenerate line.
        foreach(var line in sketch.Lines)
        {
            var a=pts[line.Start];var b=pts[line.End];
            double ux=b.X-a.X,uy=b.Y-a.Y,ul=double.Hypot(ux,uy);
            if(ul<1e-9)continue;
            ux/=ul;uy/=ul;
            double cross=Math.Abs((dx*uy-dy*ux)/len);
            if(Math.Asin(Math.Clamp(cross,0,1))<=InferenceToleranceRadians)
            {
                if(endFixed)return Math.Abs(cross)<1e-6?(end,"Parallel",line.Id):(end,null,null);
                double proj=dx*ux+dy*uy;
                return (new(start.X+ux*proj,start.Y+uy*proj),"Parallel",line.Id);
            }
        }
        return (end,null,null);
    }

    /// <summary>
    /// Draws one segment of a line chain, snapping it horizontal, vertical, perpendicular or parallel when it nearly is (with the relation).
    /// Returns the end point to continue from, or null when nothing was drawn. A typed <paramref name="length"/> (2026-12-08) becomes
    /// the line's length dimension; <paramref name="infer"/> false keeps a typed angle that lies near an axis off it.
    /// </summary>
    public SketchEntityId? DrawLine(Point2d start,Point2d end,SketchEntityId? startId,SketchEntityId? endId,double? length=null,bool infer=true)
    {
        if(!CanEdit)return null;
        var (target,relation,refLine)=infer?InferLine(Sketch,start,end,startId,endId is not null):(end,null,null);
        var before=Sketch;
        Mutate(d=>
        {
            d.AddLine(start,target,startId,endId,Construction);
            var line=d.Value.Lines[^1];
            if(relation=="Horizontal")d.Change(s=>s with{Constraints=s.Constraints.Add(new HorizontalConstraint(SketchConstraintId.New(),line.Id))});
            else if(relation=="Vertical")d.Change(s=>s with{Constraints=s.Constraints.Add(new VerticalConstraint(SketchConstraintId.New(),line.Id))});
            else if(relation=="Perpendicular"&&refLine is {} perpRef)d.Change(s=>s with{Constraints=s.Constraints.Add(new PerpendicularConstraint(SketchConstraintId.New(),perpRef,line.Id))});
            else if(relation=="Parallel"&&refLine is {} parRef)d.Change(s=>s with{Constraints=s.Constraints.Add(new ParallelConstraint(SketchConstraintId.New(),parRef,line.Id))});
            if(length is {} typed)d.Change(s=>s with{Constraints=s.Constraints.Add(new LengthConstraint(SketchConstraintId.New(),line.Id,Math.Abs(typed)))});
        });
        return ReferenceEquals(before,Sketch)?null:Sketch.Lines[^1].End;
    }

    /// <summary>
    /// The Dimension tool: a line gets its length, a circle or arc its radius, an ellipse its semi-axes, two points their distance (or H/V offset
    /// when dragged off-axis), a point and a line theirs, two parallel lines their perpendicular distance, and two non-parallel lines their angle.
    /// Returns false while a second pick is still needed (or the picks cannot be dimensioned).
    /// </summary>
    private readonly List<SketchEntityId> dimensionPicks=[];
    /// <summary>What the Dimension tool has picked for the dimension being made.</summary>
    public IReadOnlyList<SketchEntityId> DimensionPicks=>dimensionPicks;
    /// <summary>Two points apart in X and in Y are picked: the next click places the dimension, and where it is says which one.</summary>
    public bool IsPlacingDimension=>dimensionPicks.Count==2&&ArePointsApart(dimensionPicks[0],dimensionPicks[1]);
    private bool ArePointsApart(SketchEntityId a,SketchEntityId b)
    {
        if(Sketch.Points.FirstOrDefault(p=>p.Id==a) is not {} first||Sketch.Points.FirstOrDefault(p=>p.Id==b) is not {} second||a==b)return false;
        return Math.Abs(first.Position.X-second.Position.X)>1e-6&&Math.Abs(first.Position.Y-second.Position.Y)>1e-6;
    }
    /// <summary>
    /// One click of the Dimension tool on <paramref name="picked"/> (null for empty space) at <paramref name="world"/> in the sketch: a circle or
    /// arc gives its radius; two points their distance, or, when they are apart in X and in Y, the click after them places the dimension, above or
    /// below them for the horizontal offset, beside them for the vertical one and between them for the distance (2026-12-14: the click on the
    /// second point placed it, on that point, so the offsets could not be had); a line, then empty space its length, or a second line the angle
    /// or the distance. Returns whether the dimension still waits for a click.
    /// </summary>
    public bool DimensionClick(SketchEntityId? picked,Point2d world)
    {
        if(!CanEdit){dimensionPicks.Clear();return false;}
        if(IsPlacingDimension)
        {
            // The placement click places, whatever is under it.
            var points=dimensionPicks.ToArray();dimensionPicks.Clear();AddDimension(points,world);return false;
        }
        if(picked is not {} id)
        {
            if(dimensionPicks.Count==1)AddDimension(dimensionPicks.ToArray(),world);
            dimensionPicks.Clear();return false;
        }
        dimensionPicks.Add(id);Select(id,dimensionPicks.Count>1);
        if(dimensionPicks.Count==1&&Sketch.Lines.Any(l=>l.Id==id)){Status=Text("DimensionLineHint","Click empty space for the length, or another line for the angle.");return true;}
        if(IsPlacingDimension){Status=Strings.SketchDimensionPlaceHint;return true;}
        if(AddDimension(dimensionPicks.ToArray(),world)||dimensionPicks.Count>=2){dimensionPicks.Clear();return false;}
        return true;
    }
    /// <summary>Drops what the Dimension tool has picked (Esc, another tool).</summary>
    public bool CancelDimension(){bool active=dimensionPicks.Count>0;dimensionPicks.Clear();return active;}

    public bool AddDimension(IReadOnlyList<SketchEntityId> picks,Point2d? clickWorld=null)
    {
        if(!CanEdit||picks.Count==0)return false;
        var s=Sketch;
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        SketchLine? Line(SketchEntityId id)=>s.Lines.FirstOrDefault(l=>l.Id==id);
        bool IsPoint(SketchEntityId id)=>s.Points.Any(p=>p.Id==id);
        var id=SketchConstraintId.New();
        SketchConstraint? TwoPoints(SketchEntityId a,SketchEntityId b)
        {
            var pa=P(a);var pb=P(b);
            if(clickWorld is {} c)
            {
                double dx=Math.Abs(pb.X-pa.X),dy=Math.Abs(pb.Y-pa.Y);
                double midX=(pa.X+pb.X)/2,midY=(pa.Y+pb.Y)/2;
                if(dx>1e-6&&dy>1e-6)
                {
                    if(Math.Abs(c.Y-midY)>dy*0.75&&Math.Abs(c.X-midX)<dx*0.5)return new OffsetXConstraint(id,a,b,pb.X-pa.X);
                    if(Math.Abs(c.X-midX)>dx*0.75&&Math.Abs(c.Y-midY)<dy*0.5)return new OffsetYConstraint(id,a,b,pb.Y-pa.Y);
                }
            }
            return new DistanceConstraint(id,a,b,Distance(pa,pb));
        }
        SketchConstraint? TwoLines(SketchEntityId a,SketchEntityId b,SketchLine first,SketchLine second)
        {
            if(LineAngle(P(first.Start),P(first.End),P(second.Start),P(second.End)) is {} angle)return new AngleConstraint(id,a,b,angle);
            // Parallel lines: place perpendicular distance between first line's start point and the second line!
            if(Relation("PointLineDistance",first.Start,b) is PointLineDistanceConstraint {Distance:>1e-9} d)return d;
            return null;
        }
        SketchConstraint? constraint=picks switch
        {
            [var a] when Line(a) is {} line=>new LengthConstraint(id,a,Distance(P(line.Start),P(line.End))),
            [var a] when s.Circles.FirstOrDefault(c=>c.Id==a) is {} circle=>new RadiusConstraint(id,a,circle.Radius),
            [var a] when s.Arcs.FirstOrDefault(c=>c.Id==a) is {} arc&&Circumradius(P(arc.Start),P(arc.Middle),P(arc.End)) is {} r=>new RadiusConstraint(id,a,r),
            [var a,var b] when IsPoint(a)&&IsPoint(b)&&a!=b=>TwoPoints(a,b),
            [var a,var b] when Line(a) is {} first&&Line(b) is {} second&&a!=b=>TwoLines(a,b,first,second),
            [var a,var b] when (IsPoint(a)&&Line(b) is {}||IsPoint(b)&&Line(a) is {})&&Relation("PointLineDistance",a,b) is PointLineDistanceConstraint {Distance:>1e-9} distance=>distance,
            [var a] when s.Ellipses.Any(e=>e.Id==a)=>Relation(s.Constraints.OfType<EllipseAxisConstraint>().Any(c=>c.IsEnabled&&c.Ellipse==a&&c.Axis==EllipseAxis.Major)?
                "EllipseMinorAxis":"EllipseMajorAxis",a),
            _=>null
        };
        SketchConstraint Relation(string kind,params SketchEntityId[] targets)=>SketchRelationAuthoring.Create(s,kind,targets,null,id);
        if(constraint is null)return false;
        Mutate(d=>d.Change(x=>x with{Constraints=x.Constraints.Add(constraint)}));
        if(!Sketch.Constraints.Any(c=>c.Id==id))return false;
        // A dimension that would over-define the sketch becomes a reference dimension (2026-12-09).
        ReferenceCheck=ReferenceIfOverDefiningAsync(id);
        SelectedConstraint=Constraints.FirstOrDefault(c=>c.Id==id);
        DimensionAdded?.Invoke(this,EventArgs.Empty);
        return true;
    }
    private static double Distance(Point2d a,Point2d b)=>double.Hypot(a.X-b.X,a.Y-b.Y);
    private static double? Circumradius(Point2d a,Point2d b,Point2d c)
    {
        double d=2*(a.X*(b.Y-c.Y)+b.X*(c.Y-a.Y)+c.X*(a.Y-b.Y));
        if(Math.Abs(d)<1e-12)return null;
        double ab=Distance(a,b),bc=Distance(b,c),ca=Distance(c,a);
        return ab*bc*ca/Math.Abs(d);
    }
    // The solver's angle is between the two lines' directions, 0..π (see SketchEquationSystem).
    private static double? LineAngle(Point2d a0,Point2d a1,Point2d b0,Point2d b1)
    {
        double ux=a1.X-a0.X,uy=a1.Y-a0.Y,wx=b1.X-b0.X,wy=b1.Y-b0.Y;double lu=double.Hypot(ux,uy),lw=double.Hypot(wx,wy);
        if(lu<1e-12||lw<1e-12)return null;
        var angle=Math.Acos(Math.Clamp((ux*wx+uy*wy)/(lu*lw),-1,1));
        return angle is >1e-9 and <Math.PI-1e-9?angle:null;
    }

    /// <summary>Solves the draft in the background after a change, for the constraint colours and the freedom count.</summary>
    private void ScheduleLiveSolve()
    {
        liveSolve?.Cancel();
        var cancel=new CancellationTokenSource();liveSolve=cancel;
        var sketch=Sketch;
        _=RunLiveSolveAsync(sketch,cancel.Token);
    }
    private async Task RunLiveSolveAsync(CadSketch sketch,CancellationToken token)
    {
        try
        {
            await Task.Delay(150,token);
            var report=await solver.SolveAsync(sketch,null,token);
            if(token.IsCancellationRequested||!ReferenceEquals(sketch,Sketch))return;
            Diagnostics=report;diagnosed=sketch;MarkConstraints();DrawingChanged?.Invoke(this,EventArgs.Empty);
            LiveDegreesOfFreedom=report.DegreesOfFreedom;
            ConstraintState=report.Status==SketchSolveStatus.Inconsistent||!report.ConflictingConstraints.IsDefaultOrEmpty?SketchConstraintState.Conflicting:
                report.Status==SketchSolveStatus.LimitExceeded?SketchConstraintState.TooLarge:
                !report.Succeeded?SketchConstraintState.NotSolved:
                report.Status==SketchSolveStatus.FullyConstrained||report.DegreesOfFreedom==0?SketchConstraintState.FullyConstrained:
                SketchConstraintState.UnderConstrained;
        }
        catch(OperationCanceledException){}
        catch(Exception) when(!token.IsCancellationRequested)
        {
            if(ReferenceEquals(sketch,Sketch)){ConstraintState=SketchConstraintState.NotSolved;LiveDegreesOfFreedom=null;}
        }
    }
}
