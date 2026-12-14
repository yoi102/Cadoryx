using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using Strings=Cadoryx.Lang.Strings.Strings;

namespace Cadoryx.Tests.Sketches;

public sealed class SketchAssistTests
{
    [Theory]
    [InlineData(10,0.3,false,10,0,"Horizontal")]
    [InlineData(0.2,8,false,0,8,"Vertical")]
    [InlineData(5,5,false,5,5,null)]
    [InlineData(10,0.3,true,10,0.3,null)]
    [InlineData(10,0,true,10,0,"Horizontal")]
    public void NearlyHorizontalOrVerticalLinesSnapUnlessTheirEndIsAnExistingPoint(double x,double y,bool fixedEnd,double ex,double ey,string? relation)
    {
        var (end,inferred)=SketchEditorViewModel.InferLine(new(0,0),new(x,y),fixedEnd);
        Assert.Equal(ex,end.X,9);Assert.Equal(ey,end.Y,9);Assert.Equal(relation,inferred);
    }

    private static async Task<T> WithEditor<T>(Func<SketchEditorViewModel,Task<T>> body)
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,kernel,new ManagedSketchConstraintSolver(),CadSketch.Create(part,"Assist",RigidTransform3d.Identity),true);
            return await body(editor);
        }
        finally{document.Detach();}
    }
    private static async Task Until(Func<bool> condition)
    {
        for(int i=0;i<200&&!condition();i++)await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public Task OnlyAProvedConflictIsShownAsOne()=>WithEditor(async editor=>
    {
        editor.Mutate(d=>{d.AddPoint(new(0,0));d.AddPoint(new(10,0));});
        var a=editor.Sketch.Points[0].Id;var b=editor.Sketch.Points[1].Id;
        void Constrain(params SketchConstraint[] constraints)=>editor.Mutate(d=>d.Change(x=>x with{Constraints=[..constraints]}));
        // Two offsets that cannot both hold: linear, so proved.
        Constrain(new OffsetXConstraint(SketchConstraintId.New(),a,b,10),new OffsetXConstraint(SketchConstraintId.New(),a,b,20));
        await Until(()=>editor.ConstraintState==SketchConstraintState.Conflicting);
        // Two distances that cannot both hold: not linear, and proved all the same.
        Constrain(new DistanceConstraint(SketchConstraintId.New(),a,b,10),new DistanceConstraint(SketchConstraintId.New(),a,b,20));
        await Until(()=>editor.ConstraintState==SketchConstraintState.Conflicting&&editor.Diagnostics!.Diagnostic=="SKETCH.PROVED_CONFLICT");
        Assert.NotEqual("",editor.ConstraintStateText);
        // More variables than the solver takes on.
        Constrain(new DistanceConstraint(SketchConstraintId.New(),a,b,10));
        editor.Mutate(d=>{for(int i=0;i<140;i++)d.AddPoint(new(i,50));});
        await Until(()=>editor.ConstraintState==SketchConstraintState.TooLarge);
        Assert.NotEqual("",editor.ConstraintStateText);
        return 0;
    });

    [Fact]
    public Task TwoLinesGetTheirAngleAndArcsTheirRadius()=>WithEditor(async editor=>
    {
        var corner=editor.DrawLine(new(0,0),new(10,10),null,null);
        editor.DrawLine(editor.Sketch.Points.Single(p=>p.Id==corner).Position,new(20,5),corner,null);
        Assert.True(editor.AddDimension([editor.Sketch.Lines[0].Id,editor.Sketch.Lines[1].Id]));
        var angle=Assert.Single(editor.Sketch.Constraints.OfType<AngleConstraint>()).AngleRadians;
        Assert.InRange(angle,0,Math.PI);
        editor.Mutate(d=>d.AddArc(new(30,0),new(35,5),new(40,0)));
        Assert.True(editor.AddDimension([editor.Sketch.Arcs[0].Id]));
        Assert.Equal(5,editor.Sketch.Constraints.OfType<RadiusConstraint>().Single(c=>c.Circle==editor.Sketch.Arcs[0].Id).Radius,9);
        Assert.False(editor.AddDimension([editor.Sketch.Lines[0].Id,editor.Sketch.Arcs[0].Id]));
        await Task.CompletedTask;return 0;
    });

    [Theory]
    [InlineData(5,20,"OffsetX",10)]
    [InlineData(5,-14,"OffsetX",10)]
    [InlineData(25,3,"OffsetY",6)]
    [InlineData(-15,3,"OffsetY",6)]
    [InlineData(5,3,"Distance",11.661903789690601)]
    public Task TwoPointsApartGetTheDimensionTheClickAfterThemPlaces(double x,double y,string kind,double value)=>WithEditor(async editor=>
    {
        // 2026-12-14: the click on the second point placed the dimension, on that point, so the horizontal and vertical offsets could not be had.
        editor.Tool="Dimension";editor.Mutate(d=>{d.AddPoint(new(0,0));d.AddPoint(new(10,6));});
        var a=editor.Sketch.Points[0].Id;var b=editor.Sketch.Points[1].Id;
        Assert.True(editor.DimensionClick(a,new(0,0)));Assert.False(editor.IsPlacingDimension);
        Assert.True(editor.DimensionClick(b,new(10,6)));Assert.True(editor.IsPlacingDimension);
        Assert.Empty(editor.Sketch.Constraints);Assert.Equal(Strings.SketchDimensionPlaceHint,editor.Status);
        // The placement click places, even on one of the points.
        Assert.False(editor.DimensionClick(null,new(x,y)));Assert.Empty(editor.DimensionPicks);
        var constraint=Assert.Single(editor.Sketch.Constraints);
        Assert.Equal(kind switch{"OffsetX"=>typeof(OffsetXConstraint),"OffsetY"=>typeof(OffsetYConstraint),_=>typeof(DistanceConstraint)},constraint.GetType());
        Assert.Equal(value,constraint switch{OffsetXConstraint o=>o.Offset,OffsetYConstraint o=>o.Offset,DistanceConstraint o=>o.Distance,_=>double.NaN},9);
        await Task.CompletedTask;return 0;
    });

    [Fact]
    public Task PointsInLineAreDimensionedAtOnceAndPicksEndWithTheTool()=>WithEditor(async editor=>
    {
        editor.Tool="Dimension";editor.Mutate(d=>{d.AddPoint(new(0,0));d.AddPoint(new(10,0));d.AddPoint(new(10,6));});
        var a=editor.Sketch.Points[0].Id;var b=editor.Sketch.Points[1].Id;var c=editor.Sketch.Points[2].Id;
        // Two points in line need no placement: their distance is all there is.
        Assert.True(editor.DimensionClick(a,new(0,0)));Assert.False(editor.DimensionClick(b,new(10,0)));
        Assert.Equal(10,Assert.Single(editor.Sketch.Constraints.OfType<DistanceConstraint>()).Distance,9);
        // Another tool, or a cancel, drops the picks.
        Assert.True(editor.DimensionClick(a,new(0,0)));Assert.True(editor.DimensionClick(c,new(10,6)));Assert.True(editor.IsPlacingDimension);
        editor.Tool="Select";Assert.Empty(editor.DimensionPicks);Assert.False(editor.IsPlacingDimension);
        editor.Tool="Dimension";Assert.True(editor.DimensionClick(a,new(0,0)));Assert.True(editor.CancelDimension());Assert.False(editor.CancelDimension());
        Assert.Single(editor.Sketch.Constraints);
        // A line, then empty space, still gives its length.
        editor.Tool="Dimension";editor.DrawLine(new(20,0),new(28,0),null,null);
        Assert.True(editor.DimensionClick(editor.Sketch.Lines[0].Id,new(24,0)));Assert.False(editor.DimensionClick(null,new(24,5)));
        Assert.Equal(8,Assert.Single(editor.Sketch.Constraints.OfType<LengthConstraint>()).Length,9);
        await Task.CompletedTask;return 0;
    });

    [Fact]
    public Task ChainedLinesGetRelationsDimensionsAndShowWhenFullyConstrained()=>WithEditor(async editor=>
    {
        // Three clicks of a chain: a near-horizontal then a near-vertical segment.
        var corner=editor.DrawLine(new(0,0),new(10,0.2),null,null);
        Assert.NotNull(corner);
        var end=editor.DrawLine(editor.Sketch.Points.Single(p=>p.Id==corner).Position,new(10.1,6),corner,null);
        Assert.NotNull(end);
        Assert.Equal(2,editor.Sketch.Lines.Length);
        Assert.Equal(editor.Sketch.Lines[0].End,editor.Sketch.Lines[1].Start);
        Assert.Single(editor.Sketch.Constraints.OfType<HorizontalConstraint>());
        Assert.Single(editor.Sketch.Constraints.OfType<VerticalConstraint>());
        Assert.Equal(new Point2d(10,6),editor.Sketch.Points.Single(p=>p.Id==end).Position);
        await Until(()=>editor.ConstraintState==SketchConstraintState.UnderConstrained);
        Assert.Contains(editor.LiveDegreesOfFreedom!.Value.ToString(),editor.ConstraintStateText);

        // Dimension tool: clicking a line gives its current length and selects it for editing.
        int added=0;editor.DimensionAdded+=(_,_)=>added++;
        Assert.True(editor.AddDimension([editor.Sketch.Lines[0].Id]));
        Assert.Equal(10,Assert.Single(editor.Sketch.Constraints.OfType<LengthConstraint>()).Length,9);
        Assert.Equal(10,editor.DimensionValue,9);Assert.Equal(1,added);
        Assert.True(editor.AddDimension([editor.Sketch.Lines[1].Id]));
        // Two points get their distance; one point alone waits for the second pick.
        var first=editor.Sketch.Lines[0].Start;
        Assert.False(editor.AddDimension([first]));
        // Fix the first point: the L is now fully constrained (two lengths, H, V, fixed start).
        editor.Select(first);editor.ConstraintKind="FixPoint";editor.AddConstraintCommand.Execute(null);
        await Until(()=>editor.ConstraintState==SketchConstraintState.FullyConstrained);
        Assert.Equal(0,editor.LiveDegreesOfFreedom);
        return 0;
    });
}

public sealed class SketchToolTests
{
    private static async Task WithEditor(Func<SketchEditorViewModel,Task> body)
    {
        var (initial,part)=TestDocuments.SinglePart();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),kernel,new InlineSessionDispatcher());
        var document=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using var editor=new SketchEditorViewModel(document,kernel,new ManagedSketchConstraintSolver(),CadSketch.Create(part,"Tools",RigidTransform3d.Identity),true);
            await body(editor);
        }
        finally{document.Detach();}
    }

    [Fact]
    public Task ShapeToolsBuildFromTheirClicks()=>WithEditor(editor=>
    {
        Assert.Contains(editor.Tools,t=>t.Key=="Polygon");Assert.Contains(editor.ConstraintKinds,k=>k.Key=="Concentric");
        editor.Tool="Polygon";editor.PolygonSides=5;Assert.Equal(2,SketchEditorViewModel.ClicksFor(editor.Tool));
        editor.ApplyShape([new(0,0),new(4,0)],[null,null]);
        Assert.Equal(5,editor.Sketch.Lines.Length);
        editor.Tool="Slot";editor.ApplyShape([new(10,0),new(20,0),new(15,2)],[null,null,null]);
        Assert.Equal(2,editor.Sketch.Arcs.Length);
        // The slot's half width came from the third click's distance to the centre line.
        Assert.Contains(editor.Sketch.Points,p=>Math.Abs(p.Position.X-10)<1e-9&&Math.Abs(p.Position.Y-2)<1e-9);
        editor.Tool="TangentArc";var lastLine=editor.Sketch.Lines[0];
        editor.ApplyShape([new(0,0),new(1,1)],[null,null]);
        Assert.Equal(2,editor.Sketch.Arcs.Length);
        editor.ApplyShape([editor.Sketch.Points.Single(p=>p.Id==lastLine.End).Position,new(9,-9)],[lastLine.End,null]);
        Assert.Equal(3,editor.Sketch.Arcs.Length);
        return Task.CompletedTask;
    });

    [Fact]
    public Task TextMirrorSplitConcentricAndDiameter()=>WithEditor(editor=>
    {
        editor.TextOutlines=(text,height)=>[[new(0,0),new(height,0),new(height,height),new(0,height)]];
        editor.Tool="Text";editor.SketchText="I";editor.TextHeight=4;
        editor.ApplyShape([new(10,10)],[null]);
        Assert.Equal(4,editor.Sketch.Lines.Length);
        Assert.Contains(editor.Sketch.Points,p=>p.Position==new Point2d(14,14));

        editor.Mutate(d=>d.AddLine(new(0,-5),new(0,5)));var axis=editor.Sketch.Lines[^1].Id;
        editor.Select(editor.Sketch.Lines[0].Id);editor.MirrorSelection(axis);
        Assert.Equal(6,editor.Sketch.Lines.Length);
        Assert.Contains(editor.Sketch.Points,p=>p.Position==new Point2d(-14,10));
        // The mirror line now carries the symmetry relations, so it is not split; a free text edge is.
        editor.SplitAt(axis,new(0,1));
        Assert.Equal(6,editor.Sketch.Lines.Length);
        editor.SplitAt(editor.Sketch.Lines[1].Id,new(14,12));
        Assert.Equal(7,editor.Sketch.Lines.Length);

        editor.Mutate(d=>{d.AddCircle(new(30,0),2);d.AddCircle(new(31,0),1);});
        var circles=editor.Sketch.Circles;
        editor.Select(circles[0].Id);editor.Select(circles[1].Id,true);
        editor.ConstraintKind="Concentric";editor.AddConstraintCommand.Execute(null);
        Assert.Contains(editor.Sketch.Constraints.OfType<CoincidentConstraint>(),c=>c.A==circles[0].Center&&c.B==circles[1].Center);
        editor.Select(circles[1].Id);editor.ConstraintKind="Diameter";editor.DimensionValue=5;editor.AddConstraintCommand.Execute(null);
        Assert.Contains(editor.Sketch.Constraints.OfType<RadiusConstraint>(),c=>c.Circle==circles[1].Id&&Math.Abs(c.Radius-2.5)<1e-12);
        return Task.CompletedTask;
    });
}
