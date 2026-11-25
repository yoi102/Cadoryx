using System.Collections.Immutable;
using Cadoryx.Db.Sketches;
using Cadoryx.Sketching;
using CommunityToolkit.Mvvm.ComponentModel;
using Strings = Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.ViewModels;

/// <summary>What the last solve (in the background or for a preview) says about the drawn relations, points and curves.</summary>
public partial class SketchEditorViewModel
{
    private CadSketch? diagnosed;
    private SketchSolveReport? diagnostics;
    private Dictionary<SketchEntityId,int> freedom=[];
    /// <summary>The last report, also of a failed solve; only meaningful while <see cref="HasDiagnostics"/>.</summary>
    public SketchSolveReport? Diagnostics
    {
        get=>diagnostics;
        private set{diagnostics=value;freedom=value?.Freedom.ToDictionary(f=>f.Entity,f=>f.DegreesOfFreedom)??[];OnPropertyChanged(nameof(DiagnosticText));}
    }
    /// <summary>The report still describes the relations on screen (they may have moved, as the solver does).</summary>
    public bool HasDiagnostics=>diagnostics is not null&&diagnosed is not null&&(ReferenceEquals(diagnosed,Sketch)||diagnosed.Constraints.SequenceEqual(Sketch.Constraints)&&SameGeometry(diagnosed,Sketch));
    private static bool SameGeometry(CadSketch a,CadSketch b)=>a.Points.Length==b.Points.Length&&a.Lines==b.Lines&&a.Arcs==b.Arcs&&a.Beziers==b.Beziers&&a.Splines==b.Splines&&
        a.Circles.Length==b.Circles.Length&&a.Ellipses==b.Ellipses&&a.Freeforms==b.Freeforms&&a.ExpressionCurves==b.ExpressionCurves&&a.RegionOffsets==b.RegionOffsets;

    /// <summary>The relations drawn as trouble: a proved conflict, or those that could not be solved together.</summary>
    public ImmutableArray<SketchConstraintId> TroubledConstraints=>!HasDiagnostics?[]:
        !diagnostics!.ConflictingConstraints.IsEmpty?diagnostics.ConflictingConstraints:diagnostics.UnsolvedTogether;

    /// <summary>Whether a point cannot move, a circle keeps its place and size, and a curve all its points.</summary>
    public bool IsFullyDefined(SketchEntityId id)
    {
        if(!HasDiagnostics||!diagnostics!.Succeeded)return false;
        bool Fixed(SketchEntityId entity)=>freedom.TryGetValue(entity,out int degrees)&&degrees==0;
        var s=Sketch;
        if(s.Points.Any(p=>p.Id==id))return Fixed(id);
        if(s.Lines.SingleOrDefault(l=>l.Id==id) is {} line)return Fixed(line.Start)&&Fixed(line.End);
        if(s.Circles.SingleOrDefault(c=>c.Id==id) is {} circle)return Fixed(circle.Center)&&Fixed(id);
        if(s.Arcs.SingleOrDefault(a=>a.Id==id) is {} arc)return Fixed(arc.Start)&&Fixed(arc.Middle)&&Fixed(arc.End);
        if(s.Beziers.SingleOrDefault(b=>b.Id==id) is {} bezier)return Fixed(bezier.Start)&&Fixed(bezier.Control)&&Fixed(bezier.End);
        if(s.Splines.SingleOrDefault(b=>b.Id==id) is {} spline)return spline.Controls.All(Fixed);
        // Ellipses, freeforms and expressions are exact numeric curves; expressions follow their sources.
        if(s.ExpressionCurves.SingleOrDefault(e=>e.Id==id) is {} expression)return expression.Endpoints is {} ends?Fixed(ends.Start)&&Fixed(ends.End):diagnostics.DegreesOfFreedom==0;
        return s.Ellipses.Any(e=>e.Id==id)||s.Freeforms.Any(e=>e.Id==id);
    }

    /// <summary>One or two sentences: the relations in conflict, not solved together, or redundant, or the points that can still move.</summary>
    public string DiagnosticText
    {
        get
        {
            if(!HasDiagnostics)return "";
            var report=diagnostics!;
            string Names(IEnumerable<SketchConstraintId> ids)
            {
                var numbers=Sketch.Constraints.Select((c,i)=>(c.Id,i)).ToDictionary(c=>c.Id,c=>c.i+1);
                var found=ids.Where(numbers.ContainsKey).Select(id=>numbers[id]).Order().ToArray();
                return string.Join(", ",found.Take(12))+(found.Length>12?", …":"");
            }
            if(!report.ConflictingConstraints.IsEmpty)
                return string.Format(Text("SketchConflictDetail","These relations contradict each other (proved): {0}. Remove or change one."),Names(report.ConflictingConstraints));
            if(!report.UnsolvedTogether.IsEmpty)
                return string.Format(report.UnsolvedTogetherIsMinimal?
                    Text("SketchUnsolvedDetail","These relations could not be solved together from the drawn position (not proved): {0}. Without any one of them the rest can be solved."):
                    Text("SketchUnsolvedWideDetail","The relations that could not be solved are among these (search cut short): {0}."),Names(report.UnsolvedTogether));
            // Only when the proved form was lost: corners without a tangency are native by nature.
            string route=report.RegionRoute switch
            {
                SketchRegionRoute.NativeSharedGeometry=>Text("SketchRegionSharedGeometry","The region offsets are solved by repeating the exact operation: one of them is made from a curve of another that could otherwise be solved without it."),
                SketchRegionRoute.NativeUnprovedPoints=>Text("SketchRegionUnprovedPoints","The region offsets are solved by repeating the exact operation: they share points in a way that could not be proved."),
                _=>""
            };
            if(!report.Succeeded)return route;
            var parts=new List<string>();
            var others=report.DependentConstraints.Except(report.RedundantConstraints).ToArray();
            if(!report.RedundantConstraints.IsEmpty)
                parts.Add(string.Format(others.Length==0?Text("SketchRedundantDetail","Redundant but consistent here: {0}."):Text("SketchRedundantWithDetail","Redundant but consistent here: {0} (follows from {1})."),
                    Names(report.RedundantConstraints),Names(others)));
            int free=report.Freedom.Count(f=>f.DegreesOfFreedom>0);
            if(free>0)parts.Add(string.Format(Text("SketchFreeDetail","{0} points or radii can still move."),free));
            if(route!="")parts.Add(route);
            return string.Join(" ",parts);
        }
    }

    private void MarkConstraints()
    {
        bool valid=HasDiagnostics;var report=diagnostics;
        foreach(var item in Constraints)
            item.Mark=!valid?"":report!.ConflictingConstraints.Contains(item.Id)?"!":report.UnsolvedTogether.Contains(item.Id)?"?":
                report.RedundantConstraints.Contains(item.Id)?"≈":report.DependentConstraints.Contains(item.Id)?"~":"";
        OnPropertyChanged(nameof(DiagnosticText));
    }
}
