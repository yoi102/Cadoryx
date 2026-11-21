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
