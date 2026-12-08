using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.Sketches;
using Cadoryx.ViewModels;
using Xunit;

namespace Cadoryx.Tests.Sketches;

/// <summary>
/// P3 (2026-12-09, docs/CAD_WORKFLOW_COMPARISON.md): the sketch editor shows, as buttons, only the relations and dimensions that fit the
/// selected entities, as SOLIDWORKS lists the relations of a selection.
/// </summary>
public sealed class SketchRelationChoiceTests
{
    private static readonly SketchEntityId A=SketchEntityId.New(),B=SketchEntityId.New(),C=SketchEntityId.New(),D=SketchEntityId.New(),
        E=SketchEntityId.New(),F=SketchEntityId.New(),First=SketchEntityId.New(),Second=SketchEntityId.New(),Third=SketchEntityId.New(),
        Round=SketchEntityId.New(),Bend=SketchEntityId.New(),Centre=SketchEntityId.New(),Loose=SketchEntityId.New();

    // Two lines from A: A–B along x and A–C at 60°; a parallel line D–E; a circle about Centre; an arc B–F–(1,…); a loose point.
    private static CadSketch Sketch()=>CadSketch.Create(DefinitionId.New(),"Sketch",RigidTransform3d.Identity) with
    {
        Points=[new(A,new(0,0)),new(B,new(10,0)),new(C,new(5,8.660254)),new(D,new(0,5)),new(E,new(10,5)),new(F,new(15,5)),
            new(Centre,new(30,0)),new(Loose,new(40,40)),new(SketchEntityId.New(),new(20,0))],
        Lines=[new(First,A,B),new(Second,A,C),new(Third,D,E)],
        Circles=[new(Round,Centre,4)],
    };
    private static CadSketch WithArc()
    {
        var sketch=Sketch();var end=sketch.Points[^1].Id;
        return sketch with{Arcs=[new(Bend,B,F,end)]};
    }

    [Fact]
    public void NothingSelectedOffersNothing()=>Assert.Empty(SketchEditorViewModel.FittingRelations(Sketch(),[]));

    [Fact]
    public void OneLineOffersHorizontalVerticalAndLength()=>
        Assert.Equal(["Horizontal","Vertical","Length"],SketchEditorViewModel.FittingRelations(Sketch(),[First]));

    [Fact]
    public void OnePointIsFixed()=>Assert.Equal(["FixPoint"],SketchEditorViewModel.FittingRelations(Sketch(),[Loose]));

    [Fact]
    public void ACircleOffersItsRadiusAndDiameter()=>Assert.Equal(["Radius","Diameter"],SketchEditorViewModel.FittingRelations(Sketch(),[Round]));

    [Fact]
    public void TwoPointsOfferCoincidenceAndDistances()=>
        Assert.Equal(["Coincident","Distance","OffsetX","OffsetY"],SketchEditorViewModel.FittingRelations(Sketch(),[A,Loose]));

    [Fact]
    public void APointAndALineOfferOnCurveDistanceAndMidpoint()=>
        Assert.Equal(["PointOnCurve","PointLineDistance","Midpoint"],SketchEditorViewModel.FittingRelations(Sketch(),[Loose,First]));

    [Fact]
    public void TwoLinesAtAnAngleOfferTheAngle()
    {
        var choices=SketchEditorViewModel.FittingRelations(Sketch(),[First,Second]);
        Assert.Equal(["Parallel","Perpendicular","Collinear","EqualLength","Angle"],choices);
    }

    [Fact]
    public void ParallelLinesHaveNoAngleToDimension()=>Assert.DoesNotContain("Angle",SketchEditorViewModel.FittingRelations(Sketch(),[First,Third]));

    [Fact]
    public void ALineAndACircleOfferTangency()=>Assert.Contains("Tangent",SketchEditorViewModel.FittingRelations(Sketch(),[First,Round]));

    [Fact]
    public void AnArcAndACircleOfferEqualRadiusAndConcentric()
    {
        var choices=SketchEditorViewModel.FittingRelations(WithArc(),[Bend,Round]);
        Assert.Contains("EqualRadius",choices);Assert.Contains("Concentric",choices);Assert.DoesNotContain("Tangent",choices);
    }

    [Fact]
    public void AnArcThatSharesAnEndWithALineOffersEndTangency()
    {
        var choices=SketchEditorViewModel.FittingRelations(WithArc(),[First,Bend]);
        Assert.Contains("EqualArcLength",choices);Assert.Contains("EndpointTangent",choices);
    }

    [Fact]
    public void TwoPointsAndALineAreSymmetric()=>Assert.Equal(["Symmetry"],SketchEditorViewModel.FittingRelations(Sketch(),[D,E,First]));

    [Fact]
    public void ARepeatedOrTooLargeSelectionOffersNothing()
    {
        Assert.Empty(SketchEditorViewModel.FittingRelations(Sketch(),[First,First]));
        Assert.Empty(SketchEditorViewModel.FittingRelations(Sketch(),[A,B,C,D]));
    }
}
