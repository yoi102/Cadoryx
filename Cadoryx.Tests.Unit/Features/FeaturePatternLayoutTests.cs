using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>
/// The layouts of a pattern of features (step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5, 2026-12-09) without a kernel: where the copies go,
/// and that their identities stay when the counts or the fill region change, so that copies left out by hand stay out.
/// </summary>
public sealed class FeaturePatternLayoutTests
{
    private static readonly GeometryAssetRef Geometry=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(60,60,5)),6);
    private static readonly HoleRecipe Seed=new(Geometry,RigidTransform3d.Translate(0,0,5),new(20,20),2,true,0);
    private static ImmutableArray<Guid> Ids(int count)=>Enumerable.Range(0,count).Select(_=>Guid.NewGuid()).ToImmutableArray();
    private static FeaturePatternRecipe Pattern(FeaturePatternKind kind)=>new(Geometry,kind,[FeatureId.New()],[Seed],[Geometry]);
    private static RepetitionRecipe Linear(int count,double step)=>new(Geometry,RepetitionKind.Linear,RigidTransform3d.Identity,count,step,Ids(count),RepetitionOutput.Fused,true);

    [Fact]
    public void TwoDirectionsSymmetricAndSeedOnlyPlaceTheirCopies()
    {
        var full=Pattern(FeaturePatternKind.Linear)with{Layout=Linear(3,10),Second=new(new(0,1,0),2,5,Ids(2))};
        full.Validate();
        var offsets=full.Instances(Vector3d.Zero).Select(i=>i.Motion.Translation).ToArray();
        Assert.Equal(5,offsets.Length);Assert.Contains(new Vector3d(20,5,0),offsets);Assert.DoesNotContain(Vector3d.Zero,offsets);
        var cross=full with{Second=full.Second! with{Symmetric=true,SeedOnly=true}};
        var placed=cross.Instances(Vector3d.Zero).Select(i=>i.Motion.Translation).ToArray();
        // Two more along X, and the seed alone one each way along Y.
        Assert.Equal(4,placed.Length);Assert.Contains(new Vector3d(0,-5,0),placed);Assert.Contains(new Vector3d(0,5,0),placed);Assert.DoesNotContain(new Vector3d(10,5,0),placed);
        Assert.Equal(placed.Length,cross.Instances(Vector3d.Zero).Select(i=>i.Id).Distinct().Count());
    }

    [Fact]
    public void ACopyKeepsItsIdentityWhenTheCountsGrow()
    {
        var small=Pattern(FeaturePatternKind.Linear)with{Layout=Linear(3,10),Second=new(new(0,1,0),2,5,Ids(2))};
        var large=small with{Layout=small.Layout!.Resize(5),Second=small.Second!.Resize(3)};
        var before=small.Instances(Vector3d.Zero).ToDictionary(i=>i.Id,i=>i.Motion.Translation);
        var after=large.Instances(Vector3d.Zero).ToDictionary(i=>i.Id,i=>i.Motion.Translation);
        Assert.Equal(14,after.Count);
        Assert.All(before,pair=>Assert.Equal(pair.Value,after[pair.Key]));
    }

    [Fact]
    public void TableRowsCarryTheReferencePointToTheirPlaceAndTurnAboutIt()
    {
        var table=new PatternTable(RigidTransform3d.Translate(5,0,0),[new(Guid.NewGuid(),10,10,Math.PI/2),new(Guid.NewGuid(),15,20)]);
        var pattern=Pattern(FeaturePatternKind.Table)with{Table=table};pattern.Validate();
        var anchor=new Vector3d(20,20,2.5);var copies=pattern.Instances(anchor);
        // The second row is the reference point's own place: no copy there.
        var copy=Assert.Single(copies);
        Assert.True((copy.Motion.Apply(anchor)-new Vector3d(15,10,2.5)).Length<1e-9);
        Assert.True((copy.Motion.Apply(anchor+new Vector3d(1,0,0))-new Vector3d(15,11,2.5)).Length<1e-9);
    }

    [Theory][InlineData(PatternFillGrid.Square)][InlineData(PatternFillGrid.Staggered)][InlineData(PatternFillGrid.Circular)]
    public void FillGridsNameTheirPlacesTheSameAsTheRegionGrows(PatternFillGrid grid)
    {
        var fill=new PatternFill(grid,10,1,0,PatternFillShape.Circle,4,0,Guid.NewGuid(),RigidTransform3d.Identity,Vector3d.Zero);
        var near=fill.Lattice(30).ToDictionary(p=>p.Id,p=>(p.U,p.V));var far=fill.Lattice(60).ToDictionary(p=>p.Id,p=>(p.U,p.V));
        Assert.True(far.Count>near.Count);
        Assert.All(near,pair=>Assert.Equal(pair.Value,far[pair.Key]));
        // Every place within the reach is on the grid.
        Assert.Contains(near.Values,p=>Math.Abs(p.U)<1e-12&&Math.Abs(p.V)<1e-12);
        Assert.Throws<CadValidationException>(()=>fill.Lattice(1e9));
    }

    [Fact]
    public void ALayoutThatDoesNotMatchItsKindIsRefused()
    {
        Assert.Throws<CadValidationException>(()=>(Pattern(FeaturePatternKind.Circular)with{Layout=Linear(3,10)}).Validate());
        Assert.Throws<CadValidationException>(()=>(Pattern(FeaturePatternKind.Sketch)with{Layout=Linear(3,10)}).Validate());
        var circular=new RepetitionRecipe(Geometry,RepetitionKind.Circular,RigidTransform3d.Identity,4,0,Ids(4),RepetitionOutput.Fused,true,true);
        Assert.Throws<CadValidationException>(()=>(Pattern(FeaturePatternKind.Circular)with{Layout=circular,Second=new(new(0,1,0),2,5,Ids(2))}).Validate());
        Assert.Throws<CadValidationException>(()=>(Pattern(FeaturePatternKind.Linear)with{Layout=Linear(3,10),Reference=PatternReferenceKind.Vertex}).Validate());
        Assert.Throws<CadValidationException>(()=>new PatternSecondDirection(new(0,2,0),2,5,Ids(2)).Validate());
        Assert.NotEqual(PatternIds.Lattice(Guid.Empty,1,2),PatternIds.Lattice(Guid.Empty,2,1));
    }
}
