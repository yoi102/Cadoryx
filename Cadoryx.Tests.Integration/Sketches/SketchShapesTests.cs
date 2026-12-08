using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor.Sketches;
using Cadoryx.Sketching;
using Xunit;

namespace Cadoryx.Tests.Sketches;

public sealed class SketchShapesTests
{
    private static SketchDraft Draft()=>new(CadSketch.Create(new DefinitionId(Guid.NewGuid()),"Shapes",RigidTransform3d.Identity));
    private static async Task<SketchSolveReport> SolvesUnchanged(SketchDraft draft)
    {
        var report=await new ManagedSketchConstraintSolver().SolveAsync(draft.Value);
        Assert.True(report.Succeeded,report.Status+" "+report.Diagnostic);
        Assert.True(report.ConflictingConstraints.IsDefaultOrEmpty);
        // Nothing moves: the shapes are authored already satisfying their relations.
        foreach(var point in draft.Value.Points)
        {
            var solved=report.Solution!.Points.Single(p=>p.Id==point.Id).Position;
            Assert.Equal(point.Position.X,solved.X,5);Assert.Equal(point.Position.Y,solved.Y,5);
        }
        return report;
    }
    private static Point2d P(SketchDraft d,SketchEntityId id)=>d.Value.Points.Single(p=>p.Id==id).Position;

    [Fact]
    public async Task CenterAndThreePointRectangles()
    {
        var d=Draft();d.AddCenterRectangle(new(0,0),new(3,2));
        Assert.Equal(4,d.Value.Lines.Length);
        Assert.Contains(d.Value.Points,p=>p.Position==new Point2d(-3,-2));
        await SolvesUnchanged(d);
        d=Draft();d.AddThreePointRectangle(new(0,0),new(4,4),new(-1,5));
        Assert.Equal(4,d.Value.Lines.Length);
        var side=d.Value.Lines[1];Assert.Equal(Math.Sqrt(18),double.Hypot(P(d,side.End).X-P(d,side.Start).X,P(d,side.End).Y-P(d,side.Start).Y),9);
        await SolvesUnchanged(d);
        Assert.Throws<CadValidationException>(()=>d.AddThreePointRectangle(new(0,0),new(4,0),new(9,0)));
    }

    [Theory][InlineData(3)][InlineData(4)][InlineData(6)]
    public async Task RegularPolygonsStayRegular(int sides)
    {
        var d=Draft();d.AddPolygon(new(1,1),new(6,1),sides);
        Assert.Equal(sides,d.Value.Lines.Length);
        var lengths=d.Value.Lines.Select(l=>double.Hypot(P(d,l.End).X-P(d,l.Start).X,P(d,l.End).Y-P(d,l.Start).Y)).ToArray();
        Assert.All(lengths,x=>Assert.Equal(lengths[0],x,9));
        var report=await SolvesUnchanged(d);
        Assert.Equal(4,report.DegreesOfFreedom);
    }

    [Fact]
    public async Task SlotsHaveTangentEnds()
    {
        var d=Draft();d.AddSlot(new(0,0),new(10,0),2);
        Assert.Equal(2,d.Value.Lines.Length);Assert.Equal(2,d.Value.Arcs.Length);
        Assert.Equal(4,d.Value.Constraints.OfType<EndpointTangentConstraint>().Count());
        await SolvesUnchanged(d);
    }

    [Fact]
    public async Task CenterAndTangentArcs()
    {
        var d=Draft();d.AddCenterArc(new(0,0),new(5,0),new(0,9));
        var arc=Assert.Single(d.Value.Arcs);
        Assert.Equal(new Point2d(0,5).X,P(d,arc.End).X,9);Assert.Equal(5,P(d,arc.End).Y,9);
        var mid=P(d,arc.Middle);Assert.Equal(5,double.Hypot(mid.X,mid.Y),9);Assert.True(mid.X>0&&mid.Y>0);

        d=Draft();d.AddLine(new(0,0),new(10,0));var line=d.Value.Lines[0];
        d.AddTangentArc(line.Id,line.End,new(14,4));
        var tangent=Assert.Single(d.Value.Arcs);Assert.Equal(line.End,tangent.Start);
        Assert.Single(d.Value.Constraints.OfType<EndpointTangentConstraint>());
        await SolvesUnchanged(d);
        Assert.Throws<CadValidationException>(()=>d.AddTangentArc(line.Id,line.End,new(20,0)));
    }

    [Fact]
    public async Task MirrorPatternSplitAndConcentric()
    {
        var d=Draft();
        d.AddLine(new(0,-5),new(0,5));var axis=d.Value.Lines[0].Id;
        d.AddLine(new(2,0),new(4,3));d.AddCircle(new(6,1),1);
        var line=d.Value.Lines[1].Id;var circle=d.Value.Circles[0].Id;
        d.Mirror([line,circle],axis);
        Assert.Equal(3,d.Value.Lines.Length);Assert.Equal(2,d.Value.Circles.Length);
        Assert.Contains(d.Value.Points,p=>Math.Abs(p.Position.X+4)<1e-9&&Math.Abs(p.Position.Y-3)<1e-9);
        Assert.Equal(3,d.Value.Constraints.OfType<SymmetryConstraint>().Count());
        await SolvesUnchanged(d);

        d=Draft();d.AddCircle(new(0,0),1);d.AddLine(new(2,0),new(3,0));
        d.Pattern([d.Value.Circles[0].Id,d.Value.Lines[0].Id],3,new Point2d(5,0),null,0);
        Assert.Equal(3,d.Value.Circles.Length);Assert.Equal(3,d.Value.Lines.Length);
        Assert.Contains(d.Value.Points,p=>p.Position==new Point2d(10,0));
        d.Pattern([d.Value.Circles[0].Id],4,null,new Point2d(0,10),Math.PI/2);
        Assert.Equal(6,d.Value.Circles.Length);
        await SolvesUnchanged(d);

        d=Draft();d.AddLine(new(0,0),new(10,0));d.SplitLine(d.Value.Lines[0].Id,new(4,1));
        Assert.Equal(2,d.Value.Lines.Length);Assert.Equal(d.Value.Lines[0].End,d.Value.Lines[1].Start);
        Assert.Equal(new Point2d(4,0),P(d,d.Value.Lines[0].End));
        Assert.Throws<CadValidationException>(()=>d.SplitLine(d.Value.Lines[0].Id,new(0,0)));

        d=Draft();d.AddCircle(new(0,0),2);d.AddCircle(new(0.5,0),1);
        d.MakeConcentric(d.Value.Circles[0].Id,d.Value.Circles[1].Id);
        var solved=(await new ManagedSketchConstraintSolver().SolveAsync(d.Value)).Solution!;
        var centers=solved.Circles.Select(c=>solved.Points.Single(p=>p.Id==c.Center).Position).ToArray();
        Assert.Equal(centers[0].X,centers[1].X,6);Assert.Equal(centers[0].Y,centers[1].Y,6);
    }

    /// <summary>The 3-point circle and the centre ellipse of the sketcher's canvas (2026-12-08).</summary>
    [Fact]
    public async Task ThreePointCirclesAndCentreEllipses()
    {
        var d=Draft();d.AddThreePointCircle(new(0,0),new(4,0),new(0,4));
        var circle=Assert.Single(d.Value.Circles);
        Assert.Equal(2,P(d,circle.Center).X,9);Assert.Equal(2,P(d,circle.Center).Y,9);Assert.Equal(Math.Sqrt(8),circle.Radius,9);
        Assert.Equal(circle.Radius,Assert.Single(d.Value.Constraints.OfType<RadiusConstraint>()).Radius,12);
        await SolvesUnchanged(d);
        // A click on an existing point keeps that point on the circle.
        d.AddPoint(new(10,0));var point=d.Value.Points[^1].Id;
        d.AddThreePointCircle(new(10,0),new(14,0),new(10,4),[point,null,null]);
        var on=Assert.Single(d.Value.Constraints.OfType<PointOnCurveConstraint>());
        Assert.Equal(point,on.Point);Assert.Equal(d.Value.Circles[^1].Id,on.Curve);
        await SolvesUnchanged(d);
        Assert.Throws<CadValidationException>(()=>d.AddThreePointCircle(new(0,0),new(1,1),new(2,2)));
        Assert.Throws<CadValidationException>(()=>d.AddThreePointCircle(new(0,0),new(0,0),new(2,2)));

        d=Draft();d.AddCenterEllipse(new(1,1),new(6,1),new(3,4));
        var ellipse=Assert.Single(d.Value.Ellipses).Geometry;
        Assert.Equal(new Point2d(1,1),ellipse.Center);Assert.Equal(5,ellipse.Cosine.X,12);Assert.Equal(0,ellipse.Cosine.Y,12);
        Assert.Equal(0,ellipse.Sine.X,12);Assert.Equal(3,ellipse.Sine.Y,12);Assert.Equal(Math.Tau,ellipse.SweepAngle,12);
        // The other axis is measured across the first: a point behind it gives the same ellipse.
        Assert.Equal(3,SketchShapes.CenterEllipse(new(1,1),new(6,1),new(-4,-2)).Sine.Y,12);
        Assert.Throws<CadValidationException>(()=>d.AddCenterEllipse(new(0,0),new(5,0),new(9,0)));
        Assert.Throws<CadValidationException>(()=>d.AddCenterEllipse(new(0,0),new(0,0),new(0,3)));
    }

    /// <summary>
    /// Move, rotate and scale of the selected geometry and of a copy of it (2026-12-08): the relations inside the selection follow, so the
    /// moved geometry still satisfies them; a turn that is not a whole number of quarter turns removes the axis relations.
    /// </summary>
    [Fact]
    public async Task SelectedGeometryMovesTurnsAndScalesWithItsRelations()
    {
        SketchDraft Rectangle(out SketchEntityId[] lines){var d=Draft();d.AddRectangle(new(0,0),new(4,2));lines=d.Value.Lines.Select(l=>l.Id).ToArray();return d;}
        Point2d Corner(SketchDraft d)=>d.Value.Constraints.OfType<FixPointConstraint>().Single().Position;

        var d=Rectangle(out var lines);
        Assert.Equal(0,d.Transform(lines,SketchSimilarity.Translation(new(0,0),new(10,5)),false));
        Assert.Equal(new Point2d(10,5),Corner(d));Assert.Contains(d.Value.Points,p=>p.Position==new Point2d(14,7));
        Assert.Equal(7,d.Value.Constraints.Length);
        await SolvesUnchanged(d);

        d=Rectangle(out lines);
        Assert.Equal(0,d.Transform(lines,SketchSimilarity.Rotation(new(0,0),Math.PI/2),false));
        Assert.Equal(2,d.Value.Constraints.OfType<HorizontalConstraint>().Count());Assert.Equal(2,d.Value.Constraints.OfType<VerticalConstraint>().Count());
        Assert.Equal(-2,d.Value.Constraints.OfType<OffsetXConstraint>().Single().Offset,12);Assert.Equal(4,d.Value.Constraints.OfType<OffsetYConstraint>().Single().Offset,12);
        await SolvesUnchanged(d);

        d=Rectangle(out lines);
        Assert.Equal(6,d.Transform(lines,SketchSimilarity.Rotation(new(1,1),new(5,1),new(5,5)),false));
        Assert.Single(d.Value.Constraints);await SolvesUnchanged(d);

        d=Rectangle(out lines);d.AddCircle(new(2,1),0.5);var circle=d.Value.Circles[0].Id;
        Assert.Equal(0,d.Transform([..lines,circle],SketchSimilarity.Scaling(new(0,0),new(1,0),new(2.5,0)),false));
        Assert.Equal(10,d.Value.Constraints.OfType<OffsetXConstraint>().Single().Offset,12);
        Assert.Equal(1.25,d.Value.Circles[0].Radius,12);Assert.Equal(1.25,d.Value.Constraints.OfType<RadiusConstraint>().Single().Radius,12);
        await SolvesUnchanged(d);

        // A copy: the original stays, the copy is placed with the relations inside the selection but no fixed point.
        d=Rectangle(out lines);var before=d.Value;
        Assert.Equal(0,d.Transform(lines,SketchSimilarity.Rotation(new(20,0),-Math.PI/2),true));
        Assert.Equal(8,d.Value.Lines.Length);Assert.Equal(8,d.Value.Points.Length);
        Assert.All(before.Points,p=>Assert.Contains(p,d.Value.Points));
        Assert.Single(d.Value.Constraints.OfType<FixPointConstraint>());Assert.Equal(13,d.Value.Constraints.Length);
        Assert.Equal(4,d.Value.Constraints.OfType<HorizontalConstraint>().Count());
        await SolvesUnchanged(d);

        Assert.Throws<CadValidationException>(()=>Draft().Transform([],SketchSimilarity.Translation(new(0,0),new(1,0)),false));
        Assert.Throws<CadValidationException>(()=>d.Transform(lines,SketchSimilarity.Scaling(new(0,0),0),false));
        Assert.Throws<CadValidationException>(()=>SketchSimilarity.Rotation(new(0,0),new(0,0),new(1,0)));
    }
}
