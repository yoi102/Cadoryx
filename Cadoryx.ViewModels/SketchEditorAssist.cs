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
    /// Draws one segment of a line chain, snapping it horizontal or vertical when it nearly is (with the relation).
    /// Returns the end point to continue from, or null when nothing was drawn. A typed <paramref name="length"/> (2026-12-08) becomes
    /// the line's length dimension; <paramref name="infer"/> false keeps a typed angle that lies near an axis off it.
    /// </summary>
    public SketchEntityId? DrawLine(Point2d start,Point2d end,SketchEntityId? startId,SketchEntityId? endId,double? length=null,bool infer=true)
    {
        if(!CanEdit)return null;
        var (target,relation)=infer?InferLine(start,end,endId is not null):(end,null);
        var before=Sketch;
        Mutate(d=>
        {
            d.AddLine(start,target,startId,endId,Construction);
            var line=d.Value.Lines[^1];
            if(relation=="Horizontal")d.Change(s=>s with{Constraints=s.Constraints.Add(new HorizontalConstraint(SketchConstraintId.New(),line.Id))});
            else if(relation=="Vertical")d.Change(s=>s with{Constraints=s.Constraints.Add(new VerticalConstraint(SketchConstraintId.New(),line.Id))});
            if(length is {} typed)d.Change(s=>s with{Constraints=s.Constraints.Add(new LengthConstraint(SketchConstraintId.New(),line.Id,Math.Abs(typed)))});
        });
        return ReferenceEquals(before,Sketch)?null:Sketch.Lines[^1].End;
    }

    /// <summary>
    /// The Dimension tool: a line gets its length, a circle or arc its radius, an ellipse its semi-axes, two points their distance, a point and
    /// a line theirs and two lines their angle, each with the current value so nothing moves; the new dimension is selected for editing.
    /// Returns false while a second pick is still needed (or the picks cannot be dimensioned).
    /// </summary>
    public bool AddDimension(IReadOnlyList<SketchEntityId> picks)
    {
        if(!CanEdit||picks.Count==0)return false;
        var s=Sketch;
        Point2d P(SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
        SketchLine? Line(SketchEntityId id)=>s.Lines.FirstOrDefault(l=>l.Id==id);
        bool IsPoint(SketchEntityId id)=>s.Points.Any(p=>p.Id==id);
        var id=SketchConstraintId.New();
        SketchConstraint? constraint=picks switch
        {
            [var a] when Line(a) is {} line=>new LengthConstraint(id,a,Distance(P(line.Start),P(line.End))),
            [var a] when s.Circles.FirstOrDefault(c=>c.Id==a) is {} circle=>new RadiusConstraint(id,a,circle.Radius),
            [var a] when s.Arcs.FirstOrDefault(c=>c.Id==a) is {} arc&&Circumradius(P(arc.Start),P(arc.Middle),P(arc.End)) is {} r=>new RadiusConstraint(id,a,r),
            [var a,var b] when IsPoint(a)&&IsPoint(b)&&a!=b=>new DistanceConstraint(id,a,b,Distance(P(a),P(b))),
            [var a,var b] when Line(a) is {} first&&Line(b) is {} second&&a!=b&&LineAngle(P(first.Start),P(first.End),P(second.Start),P(second.End)) is {} angle=>
                new AngleConstraint(id,a,b,angle),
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
