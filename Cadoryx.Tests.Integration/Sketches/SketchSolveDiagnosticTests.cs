using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>Why a sketch cannot be solved, which relations say nothing new, and what can still move.</summary>
public sealed class SketchSolveDiagnosticTests
{
    private static readonly ManagedSketchConstraintSolver Solver=new();
    private static SketchDraft Draft()=>new(CadSketch.Create(DefinitionId.New(),"Diagnostics",RigidTransform3d.Identity));
    private static SketchConstraintId Id()=>SketchConstraintId.New();
    private static Point2d P(CadSketch s,SketchEntityId id)=>s.Points.Single(p=>p.Id==id).Position;
    private static SketchEntityId Point(SketchDraft d,double x,double y){d.AddPoint(new(x,y));return d.Value.Points[^1].Id;}
    private static SketchLine Line(SketchDraft d,double ax,double ay,double bx,double by,SketchEntityId? start=null,SketchEntityId? end=null){d.AddLine(new(ax,ay),new(bx,by),start,end);return d.Value.Lines[^1];}
    private static CadSketch With(SketchDraft d,params SketchConstraint[] constraints)=>d.Value with{Constraints=[..constraints]};

    private static (CadSketch Sketch,SketchConstraint[] Conflict) Contradiction(string kind)
    {
        var d=Draft();
        switch(kind)
        {
            case "two-distances":
            {
                var a=Point(d,0,0);var b=Point(d,10,0);SketchConstraint x=new DistanceConstraint(Id(),a,b,10),y=new DistanceConstraint(Id(),b,a,20);
                return(With(d,new FixPointConstraint(Id(),a,new(0,0)),x,y),[x,y]);
            }
            case "equal-lengths":
            {
                // 12 = first = second = third = 15, with an unrelated length between.
                var a=Line(d,0,0,12,1);var b=Line(d,0,5,13,6);var c=Line(d,0,10,14,11);var other=Line(d,0,20,5,20);
                SketchConstraint[] set=[new LengthConstraint(Id(),a.Id,12),new EqualLengthConstraint(Id(),a.Id,b.Id),new EqualLengthConstraint(Id(),c.Id,b.Id),new LengthConstraint(Id(),c.Id,15)];
                return(With(d,set[0],new LengthConstraint(Id(),other.Id,5),set[1],set[2],set[3]),set);
            }
            case "radii":
            {
                d.AddCircle(new(0,0),4);d.AddArc(new(20,0),new(23,3),new(26,0));var circle=d.Value.Circles[0];var arc=d.Value.Arcs[0];
                SketchConstraint[] set=[new RadiusConstraint(Id(),circle.Id,4),new EqualRadiusConstraint(Id(),circle.Id,arc.Id),new RadiusConstraint(Id(),arc.Id,3)];
                return(With(d,set),set);
            }
            case "triangle":
            {
                var a=Line(d,0,0,10,0);var b=Line(d,10,0,5,3,a.End);var c=Line(d,5,3,0,0,b.End,a.Start);
                SketchConstraint[] set=[new LengthConstraint(Id(),a.Id,10),new LengthConstraint(Id(),b.Id,4),new LengthConstraint(Id(),c.Id,5)];
                return(With(d,[..set,new PerpendicularConstraint(Id(),a.Id,b.Id) with{IsEnabled=false}]),set);
            }
            case "chain-between-fixed":
            {
                // Three links of 3 cannot span 10.
                var a=Line(d,0,0,3,1);var b=Line(d,3,1,6,1,a.End);var c=Line(d,6,1,10,0,b.End);
                SketchConstraint[] set=[new FixPointConstraint(Id(),a.Start,new(0,0)),new FixPointConstraint(Id(),c.End,new(10,0)),
                    new LengthConstraint(Id(),a.Id,3),new LengthConstraint(Id(),b.Id,3),new LengthConstraint(Id(),c.Id,3)];
                return(With(d,[..set,new FixPointConstraint(Id(),Point(d,50,50),new(50,50))]),set);
            }
            case "offset-longer-than-distance":
            {
                var a=Point(d,0,0);var b=Point(d,6,2);SketchConstraint[] set=[new OffsetXConstraint(Id(),a,b,8),new DistanceConstraint(Id(),a,b,7)];
                return(With(d,set),set);
            }
            case "point-on-circle":
            {
                d.AddCircle(new(0,0),4);var p=Point(d,5,1);var circle=d.Value.Circles[0];
                SketchConstraint[] set=[new RadiusConstraint(Id(),circle.Id,4),new PointOnCurveConstraint(Id(),p,circle.Id),new DistanceConstraint(Id(),circle.Center,p,6)];
                return(With(d,set),set);
            }
            case "horizontal-and-vertical":
            {
                var a=Line(d,0,0,10,1);SketchConstraint[] set=[new HorizontalConstraint(Id(),a.Id),new VerticalConstraint(Id(),a.Id)];
                return(With(d,[..set,new LengthConstraint(Id(),a.Id,10)]),set);
            }
            case "odd-right-angles":
            {
                // a ⊥ b, b ⊥ c, c ⊥ a.
                var a=Line(d,0,0,10,0);var b=Line(d,0,5,1,15);var c=Line(d,20,0,28,6);
                SketchConstraint[] set=[new PerpendicularConstraint(Id(),a.Id,b.Id),new PerpendicularConstraint(Id(),b.Id,c.Id),new PerpendicularConstraint(Id(),c.Id,a.Id)];
                return(With(d,set),set);
            }
            case "angle-of-parallels":
            {
                var a=Line(d,0,0,10,0);var b=Line(d,0,5,10,6);var c=Line(d,0,9,9,14);
                SketchConstraint[] set=[new ParallelConstraint(Id(),a.Id,b.Id),new ParallelConstraint(Id(),b.Id,c.Id),new AngleConstraint(Id(),a.Id,c.Id,Math.PI/6)];
                return(With(d,set),set);
            }
            case "linear-part":
            {
                // Two fixed positions of one point, in a sketch with a length that makes it nonlinear as a whole.
                var a=Line(d,0,0,10,0);SketchConstraint[] set=[new FixPointConstraint(Id(),a.Start,new(0,0)),new FixPointConstraint(Id(),a.Start,new(1,0))];
                return(With(d,[new LengthConstraint(Id(),a.Id,10),..set]),set);
            }
            default:throw new ArgumentException(kind);
        }
    }

    [Theory][InlineData("two-distances")][InlineData("equal-lengths")][InlineData("radii")][InlineData("triangle")][InlineData("chain-between-fixed")][InlineData("offset-longer-than-distance")]
    [InlineData("point-on-circle")][InlineData("horizontal-and-vertical")][InlineData("odd-right-angles")][InlineData("angle-of-parallels")][InlineData("linear-part")]
    public async Task AContradictionOfANonlinearSketchIsProvedAndNamesExactlyItsRelations(string kind)
    {
        var (sketch,conflict)=Contradiction(kind);var report=await Solver.SolveAsync(sketch);
        Assert.Equal(SketchSolveStatus.Inconsistent,report.Status);Assert.Null(report.Solution);
        Assert.Equal(conflict.Select(c=>c.Id).ToHashSet(),report.ConflictingConstraints.ToHashSet());
        // The named set really fails on its own, and without any one of them the sketch is solved.
        Assert.False((await Solver.SolveAsync(sketch with{Constraints=[..conflict]})).Succeeded);
        foreach(var c in conflict)
        {
            var rest=await Solver.SolveAsync(sketch with{Constraints=sketch.Constraints.Where(x=>x.Id!=c.Id).ToImmutableArray()});
            Assert.True(rest.Succeeded,kind+" without "+c.GetType().Name+": "+rest.Diagnostic);
        }
    }

    [Theory][InlineData("triangle")][InlineData("chain-between-fixed")][InlineData("offset-longer-than-distance")]
    public async Task TheLimitingCaseIsNotCalledAContradiction(string kind)
    {
        // Exactly as long as the chain: solvable, if only just. The solver may not get there, but nothing may be "proved".
        var (sketch,_)=Contradiction(kind);
        sketch=sketch with{Constraints=sketch.Constraints.Select(c=>(kind,c) switch
        {
            ("triangle",LengthConstraint {Length:4} l)=>l with{Length=5},("chain-between-fixed",LengthConstraint l)=>l with{Length=10d/3},
            ("offset-longer-than-distance",DistanceConstraint d)=>d with{Distance=8},_=>c
        }).ToImmutableArray()};
        var report=await Solver.SolveAsync(sketch);Assert.NotEqual(SketchSolveStatus.Inconsistent,report.Status);Assert.Empty(report.ConflictingConstraints);
    }

    [Fact]
    public async Task AnUnprovedFailureNamesAMinimalSetThatCouldNotBeSolvedTogether()
    {
        // A point on a circle and on a line that misses the circle: true, but outside what the proofs cover.
        var d=Draft();d.AddCircle(new(0,0),4);var circle=d.Value.Circles[0];var line=Line(d,-20,9,20,9);var p=Point(d,1,6);var extra=Line(d,40,0,50,1);
        SketchConstraint onCircle=new PointOnCurveConstraint(Id(),p,circle.Id),onLine=new PointOnCurveConstraint(Id(),p,line.Id);
        SketchConstraint[] rest=[new FixPointConstraint(Id(),circle.Center,new(0,0)),new RadiusConstraint(Id(),circle.Id,4),new FixPointConstraint(Id(),line.Start,new(-20,9)),new FixPointConstraint(Id(),line.End,new(20,9))];
        var unrelated=new SketchConstraint[]{new HorizontalConstraint(Id(),extra.Id),new LengthConstraint(Id(),extra.Id,12)};
        var sketch=With(d,[..unrelated,..rest,onCircle,onLine]);var report=await Solver.SolveAsync(sketch);
        Assert.Equal(SketchSolveStatus.DidNotConverge,report.Status);Assert.Empty(report.ConflictingConstraints);Assert.True(report.UnsolvedTogetherIsMinimal);
        Assert.Equal(rest.Append(onCircle).Append(onLine).Select(c=>c.Id).ToHashSet(),report.UnsolvedTogether.ToHashSet());
        Assert.False((await Solver.SolveAsync(sketch with{Constraints=sketch.Constraints.Where(c=>report.UnsolvedTogether.Contains(c.Id)).ToImmutableArray()})).Succeeded);
        foreach(var id in report.UnsolvedTogether)
            Assert.True((await Solver.SolveAsync(sketch with{Constraints=sketch.Constraints.Where(c=>c.Id!=id).ToImmutableArray()})).Succeeded);
    }

    [Fact]
    public async Task TheSearchStopsAtItsWorkLimitAndSaysSo()
    {
        // Many free links besides the same impossible pair: one failing trial alone uses up the allowance.
        var d=Draft();d.AddCircle(new(0,0),4);var circle=d.Value.Circles[0];var line=Line(d,-20,9,20,9);var p=Point(d,1,6);
        var constraints=new List<SketchConstraint>{new FixPointConstraint(Id(),circle.Center,new(0,0)),new RadiusConstraint(Id(),circle.Id,4),new FixPointConstraint(Id(),line.Start,new(-20,9)),
            new FixPointConstraint(Id(),line.End,new(20,9)),new PointOnCurveConstraint(Id(),p,circle.Id),new PointOnCurveConstraint(Id(),p,line.Id)};
        for(int i=0;i<55;i++){var l=Line(d,100,i*3,110,i*3+1);constraints.Add(new HorizontalConstraint(Id(),l.Id));constraints.Add(new LengthConstraint(Id(),l.Id,12));}
        var report=await Solver.SolveAsync(With(d,[..constraints]));
        Assert.Equal(SketchSolveStatus.DidNotConverge,report.Status);Assert.False(report.UnsolvedTogetherIsMinimal);Assert.NotEmpty(report.UnsolvedTogether);
        Assert.Contains(constraints[4].Id,report.UnsolvedTogether);Assert.Contains(constraints[5].Id,report.UnsolvedTogether);
    }

    [Fact]
    public async Task RedundantRelationsAreTheLaterOnesAndTheirPartnersAreNamed()
    {
        // Three right angles of a closed quadrilateral give the fourth.
        var d=Draft();var a=Line(d,0,0,10,1);var b=Line(d,10,1,9,7,a.End);var c=Line(d,9,7,0,6,b.End);var e=Line(d,0,6,0,0,c.End,a.Start);var far=Line(d,30,0,40,1);
        SketchConstraint[] angles=[new PerpendicularConstraint(Id(),a.Id,b.Id),new PerpendicularConstraint(Id(),b.Id,c.Id),new PerpendicularConstraint(Id(),c.Id,e.Id),new PerpendicularConstraint(Id(),e.Id,a.Id)];
        var horizontal=new HorizontalConstraint(Id(),far.Id);
        for(int shuffle=0;shuffle<4;shuffle++)
        {
            // The authored order decides, whatever the ids are.
            var order=angles.Skip(shuffle).Concat(angles.Take(shuffle)).ToArray();
            var report=await Solver.SolveAsync(With(d,[horizontal,..order]));Assert.True(report.Succeeded,report.Diagnostic);
            Assert.Equal(new[]{order[3].Id},report.RedundantConstraints.ToArray());Assert.Equal(angles.Select(x=>x.Id).ToHashSet(),report.DependentConstraints.ToHashSet());
        }
        var clean=await Solver.SolveAsync(With(d,[horizontal,angles[0],angles[1],angles[2]]));Assert.Empty(clean.RedundantConstraints);Assert.Empty(clean.DependentConstraints);
    }

    [Fact]
    public async Task FreedomSaysWhatCanMoveAndAlongWhat()
    {
        var d=Draft();var a=Line(d,0,0,10,4);var b=Line(d,10,4,12,20,a.End);d.AddCircle(new(40,0),5);d.AddCircle(new(60,0),6);var loose=Point(d,-20,-20);
        var fixedCircle=d.Value.Circles[0];var growing=d.Value.Circles[1];
        var sketch=With(d,new FixPointConstraint(Id(),a.Start,new(0,0)),new HorizontalConstraint(Id(),a.Id),new OffsetXConstraint(Id(),a.Start,a.End,10),
            // b's end turns around a's end, at 8 to its right and 6 above for now.
            new LengthConstraint(Id(),b.Id,10),new FixPointConstraint(Id(),fixedCircle.Center,new(40,0)),new RadiusConstraint(Id(),fixedCircle.Id,5),new FixPointConstraint(Id(),growing.Center,new(60,0)));
        var report=await Solver.SolveAsync(sketch);Assert.True(report.Succeeded,report.Diagnostic);var s=report.Solution!;
        SketchEntityFreedom Of(SketchEntityId id)=>report.Freedom.Single(f=>f.Entity==id);
        Assert.Equal(0,Of(a.Start).DegreesOfFreedom);Assert.Equal(0,Of(a.End).DegreesOfFreedom);Assert.Equal(1,Of(b.End).DegreesOfFreedom);Assert.Equal(2,Of(loose).DegreesOfFreedom);
        Assert.Equal(0,Of(fixedCircle.Id).DegreesOfFreedom);Assert.Equal(1,Of(growing.Id).DegreesOfFreedom);Assert.Equal(0,Of(growing.Center).DegreesOfFreedom);
        // Perpendicular to the link it turns on.
        var u=Of(b.End).Direction!.Value;var p=P(s,a.End);var q=P(s,b.End);
        Assert.Equal(0,((q.X-p.X)*u.X+(q.Y-p.Y)*u.Y)/10,6);Assert.Equal(1,double.Hypot(u.X,u.Y),9);
        Assert.Equal(report.DegreesOfFreedom,4);
        // A point that can only slide along a spline is not "free" for the parameter that goes with it.
        var e=Draft();e.AddSpline([new(0,0),new(2,6),new(5,-3),new(8,4),new(11,0)]);var spline=e.Value.Splines[0];var on=Point(e,6,3);
        var sliding=e.Value with{Constraints=[..spline.Controls.Select(c=>(SketchConstraint)new FixPointConstraint(Id(),c,P(e.Value,c))),SketchRelationAuthoring.Create(e.Value,"PointOnCurve",[on,spline.Id])]};
        var slid=await Solver.SolveAsync(sliding);Assert.True(slid.Succeeded,slid.Diagnostic);
        Assert.Equal(1,slid.Freedom.Single(f=>f.Entity==on).DegreesOfFreedom);Assert.All(spline.Controls,c=>Assert.Equal(0,slid.Freedom.Single(f=>f.Entity==c).DegreesOfFreedom));
        Assert.Equal(1,slid.DegreesOfFreedom);
        // Nothing constrained: everything moves.
        var none=await Solver.SolveAsync(With(d));Assert.All(none.Freedom,f=>Assert.Equal(d.Value.Circles.Any(c=>c.Id==f.Entity)?1:2,f.DegreesOfFreedom));
    }

    [Fact]
    public async Task TheEditorShowsTheseInItsListTextAndColours()
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,kernel,new ManagedSketchConstraintSolver(),CadSketch.Create(part,"Diagnostics",RigidTransform3d.Identity),true);
            async Task Until(Func<bool> condition){for(int i=0;i<300&&!condition();i++)await Task.Delay(20);Assert.True(condition(),editor.ConstraintState+" "+editor.DiagnosticText);}
            void Constrain(params SketchConstraint[] constraints)=>editor.Mutate(d=>d.Change(x=>x with{Constraints=[..constraints]}));
            string Mark(int row)=>editor.Constraints[row].Mark;
            editor.Mutate(d=>{d.AddLine(new(0,0),new(10,1));d.AddLine(new(20,0),new(29,2));});
            var a=editor.Sketch.Lines[0];var b=editor.Sketch.Lines[1];
            await Until(()=>editor.ConstraintState==SketchConstraintState.UnderConstrained&&editor.DiagnosticText!="");
            Assert.False(editor.IsFullyDefined(a.Id));Assert.Contains("4",editor.DiagnosticText);

            Constrain(new FixPointConstraint(Id(),a.Start,new(0,0)),new HorizontalConstraint(Id(),a.Id),new LengthConstraint(Id(),a.Id,10));
            // Nothing stale is shown while the new relations are being solved.
            Assert.Equal("",editor.DiagnosticText);Assert.False(editor.IsFullyDefined(a.Id));
            await Until(()=>editor.HasDiagnostics&&editor.IsFullyDefined(a.Id));
            Assert.True(editor.IsFullyDefined(a.End));Assert.False(editor.IsFullyDefined(b.Id));Assert.False(editor.IsFullyDefined(b.Start));Assert.Empty(editor.TroubledConstraints);

            Constrain([..editor.Sketch.Constraints,new OffsetYConstraint(Id(),a.Start,a.End,0)]);
            await Until(()=>Mark(3)=="≈");Assert.Equal("~",Mark(1));Assert.Equal("",Mark(2));Assert.StartsWith("≈ 4.",editor.Constraints[3].Label);
            Assert.Contains("4",editor.DiagnosticText);Assert.Equal(SketchConstraintState.UnderConstrained,editor.ConstraintState);

            // A selected relation stays selected while its mark changes, and values being typed are kept.
            editor.SelectedConstraint=editor.Constraints[2];editor.DimensionValue=10;var selected=editor.SelectedConstraint;
            Constrain([..editor.Sketch.Constraints.Take(3),new LengthConstraint(Id(),a.Id,20)]);
            editor.SelectedConstraint=editor.Constraints[2];editor.DimensionValue=77;
            await Until(()=>editor.ConstraintState==SketchConstraintState.Conflicting);
            Assert.Equal("!",Mark(2));Assert.Equal("!",Mark(3));Assert.Equal("",Mark(0));Assert.Contains("3, 4",editor.DiagnosticText);Assert.Equal(2,editor.TroubledConstraints.Length);
            Assert.Equal(77,editor.DimensionValue);Assert.Same(editor.Constraints[2],editor.SelectedConstraint);Assert.False(editor.IsFullyDefined(a.Id));

            // Not proved: marked differently, and said so.
            editor.Mutate(d=>{d.Change(x=>x with{Constraints=[]});d.AddCircle(new(0,0),4);d.AddPoint(new(1,6));d.AddLine(new(-20,9),new(20,9));});
            var circle=editor.Sketch.Circles[0];var p=editor.Sketch.Points.Single(x=>x.Position==new Point2d(1,6)).Id;var line=editor.Sketch.Lines[^1];
            Constrain(new FixPointConstraint(Id(),circle.Center,new(0,0)),new RadiusConstraint(Id(),circle.Id,4),new FixPointConstraint(Id(),line.Start,new(-20,9)),new FixPointConstraint(Id(),line.End,new(20,9)),
                new PointOnCurveConstraint(Id(),p,circle.Id),new PointOnCurveConstraint(Id(),p,line.Id),new LengthConstraint(Id(),a.Id,12));
            await Until(()=>editor.ConstraintState==SketchConstraintState.NotSolved&&editor.DiagnosticText!="");
            Assert.Equal(["?","?","?","?","?","?",""],editor.Constraints.Select(c=>c.Mark));Assert.Equal(6,editor.TroubledConstraints.Length);
            // The preview reports the same.
            await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);Assert.Contains(editor.DiagnosticText,editor.Status);
        }
        finally{document.Detach();}
    }
}
