using System.Reflection;
using System.Runtime.ExceptionServices;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using MessagePack;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>The hole standards, fastener seats, slots and thread features of docs/CAD_WORKFLOW_COMPARISON.md 5.5 step 2 (2026-12-09).</summary>
public sealed class HoleStandardCatalogTests
{
    static readonly GeometryAssetRef Body=new(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Solid,new(new(0,0,0),new(50,50,20)),50000);
    static HoleRecipe Hole(double diameter)=>new(Body,RigidTransform3d.Identity,new(10,10),diameter);

    [Fact] public void MetricTapDrillsAreAboutTheNominalLessThePitch()
    {
        var metric=ThreadCatalogs.Of(HoleStandard.IsoMetric).ToArray();
        Assert.Equal(29,metric.Count(s=>s.Series==ThreadSeries.MetricCoarse));Assert.Equal(26,metric.Count(s=>s.Series==ThreadSeries.MetricFine));
        // The drill is the nominal less the pitch, except the workshop drills 6.8 (M8) and 10.2 (M12).
        Assert.All(metric,s=>Assert.InRange(Math.Abs(s.PilotMm!.Value-(s.MajorMm-s.PitchMm)),0,.05+1e-9));
        Assert.Equal(["M1.6","M2","M2.5"],metric.Take(3).Select(s=>s.Size));Assert.Equal("M64x4",metric[^1].Size);
        Assert.Equal(metric.Length,metric.Select(s=>s.Size).Distinct().Count());
    }
    [Fact] public void TheCommonTablesAreTheSameRowsOfTheNewerOnes()
    {
        foreach(var common in MetricThreadHoles.Sizes)
        {
            var row=ThreadCatalogs.Find(ThreadCatalogs.Metric,"M"+common.NominalMm);
            Assert.Equal(common.PitchMm,row.PitchMm);Assert.Equal(common.PilotDiameterMm,row.PilotMm);Assert.Equal(common.NominalMm,row.MajorMm);
        }
        foreach(int nominal in MetricClearanceHoles.Nominals)foreach(var fit in Enum.GetValues<ClearanceFit>())
            Assert.Equal(MetricClearanceHoles.Diameter(new(nominal,fit)),MetricClearanceHoles.Diameter(new(0,fit){Catalog=ClearanceCatalogs.Metric,Size="M"+nominal}));
        Assert.Equal(29,ClearanceCatalogs.Of(HoleStandard.IsoMetric).Count());Assert.Equal(18,ClearanceCatalogs.Of(HoleStandard.UnifiedInch).Count());
        Assert.All(ClearanceCatalogs.All,c=>Assert.True(c.NominalMm<c.CloseMm&&c.CloseMm<c.NormalMm&&c.NormalMm<c.LooseMm,c.Size));
    }
    [Fact] public void InchSizesAreConvertedWithExactly254Hundredths()
    {
        var quarter=ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC");
        Assert.Equal(6.35,quarter.MajorMm,12);Assert.Equal(1.27,quarter.PitchMm,12);Assert.Equal(.201*25.4,quarter.PilotMm!.Value,12);
        Assert.Equal(.19*25.4,ThreadCatalogs.Find(ThreadCatalogs.Inch,"#10-32 UNF").MajorMm,12);
        Assert.Equal(36,ThreadCatalogs.Of(HoleStandard.UnifiedInch).Count());
        Assert.All(ThreadCatalogs.Of(HoleStandard.UnifiedInch),s=>Assert.True(s.PilotMm<s.MajorMm&&s.PilotMm>s.BasicMinorMm,s.Size));
        var clearance=ClearanceCatalogs.Find(ClearanceCatalogs.Inch,"1/4");Assert.Equal(.266*25.4,clearance.Diameter(ClearanceFit.Normal),12);
    }
    [Fact] public void PipeThreadsKnowTheirSideTaperAndForm()
    {
        var g=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 1/2");Assert.Equal(20.955,g.MajorMm);Assert.Equal(25.4/14,g.PitchMm,12);Assert.Equal(19,g.PilotMm);
        Assert.False(g.Tapered);Assert.True(g.Internal&&g.External);Assert.False(g.CanModel);
        var rc=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"Rc 1/2");Assert.True(rc.Tapered&&rc.Internal&&!rc.External);
        var r=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"R 1/2");Assert.True(r.Tapered&&r.External&&!r.Internal);Assert.Null(r.PilotMm);
        Assert.False(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"Rp 1/2").External);
        var npt=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"1/2-14 NPT");Assert.True(npt.Tapered);Assert.Equal(.84*25.4,npt.MajorMm,12);Assert.Equal(.703*25.4,npt.PilotMm!.Value,12);
        Assert.Equal(25.4/11.5,ThreadCatalogs.Find(ThreadCatalogs.Pipe,"1-11.5 NPT").PitchMm,12);
        Assert.Equal(50,ThreadCatalogs.Of(HoleStandard.Pipe).Count());
        Assert.All(ThreadCatalogs.Of(HoleStandard.Pipe).Where(s=>s.PilotMm is not null),s=>Assert.True(s.PilotMm<s.MajorMm,s.Size));
    }
    [Fact] public void DesignationsAndTheCommonFormOfCoarseSizes()
    {
        var m8=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M8"));
        Assert.Null(m8.Catalog);Assert.Equal(8,m8.NominalMm);Assert.Equal("M8 x 1.25",m8.Designation);
        var fine=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M8x1"),ThreadHand.Left);
        Assert.Equal("M8x1 LH",fine.Designation);Assert.Equal(0,fine.NominalMm);Assert.Equal(7,fine.PilotDiameterMm);Assert.Equal(8,fine.MajorDiameterMm);
        Assert.Equal("1/4-20 UNC",MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC")).Designation);
        Assert.Equal("G 1/2",MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 1/2")).Designation);
        var m14=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M14"));Assert.Equal(ThreadCatalogs.Metric,m14.Catalog);Assert.Equal("M14",m14.Designation);
        Assert.Equal("M8",new MetricClearanceSpec(8,ClearanceFit.Normal).Designation);
        Assert.Equal("1/4",new MetricClearanceSpec(0,ClearanceFit.Normal){Catalog=ClearanceCatalogs.Inch,Size="1/4"}.Designation);
    }
    [Fact] public void CatalogThreadsRefuseWhatTheirSizeDoesNotAllow()
    {
        var unc=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC"));
        Assert.Throws<CadValidationException>(()=>(unc with{PitchMm=1}).Validate());
        Assert.Throws<CadValidationException>(()=>(unc with{NominalMm=6}).Validate());
        Assert.Throws<CadValidationException>(()=>(unc with{Size="1/4-21 UNC"}).Validate());
        Assert.Throws<CadValidationException>(()=>(unc with{Catalog=null}).Validate());
        Assert.Throws<CadValidationException>(()=>MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 1/2"),representation:ThreadHoleRepresentation.Modeled));
        var modeled=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC"),representation:ThreadHoleRepresentation.Modeled);
        Assert.Equal(MetricThreadHoles.ModeledProfile,modeled.Profile);modeled.ValidateForHole(.201*25.4,true,0,HoleHead.Plain,null);
        var shaft=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC"),through:false,depthMm:10,representation:ThreadHoleRepresentation.Modeled,external:true);
        Assert.Equal(MetricThreadHoles.ExternalProfile,shaft.Profile);
        Assert.Throws<CadValidationException>(()=>shaft.ValidateForHole(.201*25.4,false,12,HoleHead.Plain,null));
        var r=new MetricThreadSpec(0,25.4/14){Catalog=ThreadCatalogs.Pipe,Size="R 1/2"};r.Validate();
        Assert.Throws<CadValidationException>(()=>r.ValidateForHole(19,true,0,HoleHead.Plain,null));
    }
    [Fact] public void FastenerSeatsFillTheHeadAndDetachToTypeIt()
    {
        var seat=FastenerSeats.Find(FastenerSeats.SocketHeadCapScrew,"M8")!;Assert.Equal((HoleHead.Counterbore,15.0,8.6,0.0),HoleSeatSpec.Dimensions(seat));
        var hole=Hole(9) with{Head=HoleHead.Counterbore,HeadDiameter=15,HeadDepth=8.6,Standard=new(8,ClearanceFit.Normal),
            Seat=new(FastenerSeats.Catalog,FastenerSeats.SocketHeadCapScrew,"M8")};
        hole.Validate();
        Assert.Throws<CadValidationException>(()=>(hole with{HeadDiameter=16}).Validate());
        Assert.Throws<CadValidationException>(()=>(hole with{Standard=new(10,ClearanceFit.Normal),Diameter=11}).Validate());
        (hole with{HeadDiameter=16,Seat=null}).Validate();
        var sink=Hole(6.6) with{Head=HoleHead.Countersink,HeadDiameter=13.4,HeadAngle=Math.PI/2,Seat=new(FastenerSeats.Catalog,FastenerSeats.HexagonSocketCountersunk,"M6")};
        sink.Validate();
        Assert.Throws<CadValidationException>(()=>(sink with{Seat=new(FastenerSeats.Catalog,FastenerSeats.HexagonSocketCountersunk,"M7")}).Validate());
        Assert.Equal([FastenerSeats.HexagonSocketCountersunk,FastenerSeats.CrossRecessCountersunk],FastenerSeats.Fasteners(HoleHead.Countersink));
    }
    [Fact] public void SlotsAndTaperedPilotsAreChecked()
    {
        var slot=Hole(6.6) with{SlotLength=20,SlotAngle=Math.PI/6};slot.Validate();Assert.True(slot.IsSlot);
        Assert.Throws<CadValidationException>(()=>(slot with{SlotLength=6.6}).Validate());
        Assert.Throws<CadValidationException>(()=>(slot with{SlotAngle=double.NaN}).Validate());
        Assert.Throws<CadValidationException>(()=>(Hole(6.6) with{SlotAngle=1}).Validate());
        Assert.Throws<CadValidationException>(()=>(Hole(5) with{SlotLength=20,Thread=MetricThreadHoles.Create(6)}).Validate());
        var rc=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"Rc 1/4");
        var tapered=Hole(rc.PilotMm!.Value) with{Through=false,Depth=15,Thread=MetricThreadHoles.Create(rc,through:false,depthMm:12)};
        tapered.Validate();Assert.True(tapered.Thread!.Tapered);
        Assert.Throws<CadValidationException>(()=>(tapered with{Depth=1000,Thread=tapered.Thread with{DepthMm=900}}).Validate());
    }
    [Fact] public void ThreadFeaturesNeedTheirFaceDiameterAndSide()
    {
        var size=ThreadCatalogs.Find(ThreadCatalogs.Metric,"M10x1.25");
        var shaft=new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,10,true,MetricThreadHoles.Create(size,through:false,depthMm:15,external:true));shaft.Validate();
        var error=Assert.Throws<CadValidationException>(()=>(shaft with{DiameterMm=9.9}).Validate());
        Assert.Equal("Db.ThreadFeatureDiameterDiffers",((CadMessage)error.Data[CadMessage.DataKey]!).Key);
        new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,8.75,false,MetricThreadHoles.Create(size,through:false,depthMm:15)).Validate();
        Assert.Throws<CadValidationException>(()=>(shaft with{Thread=MetricThreadHoles.Create(size)}).Validate());
        Assert.Throws<CadValidationException>(()=>new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,20.955,true,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"Rp 1/2"),through:false,depthMm:10)).Validate());
        Assert.Throws<CadValidationException>(()=>new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,20.955,true,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"R 1/2"),through:false,depthMm:10,external:true)).Validate());
        Assert.Throws<CadValidationException>(()=>(shaft with{Thread=MetricThreadHoles.Create(size,through:false,depthMm:15,representation:ThreadHoleRepresentation.Modeled)}).Validate());
        Assert.Equal(["1/4-20 UNC","1/4-28 UNF"],ThreadCatalogs.Fitting(6.35,true).Select(s=>s.Size));
        Assert.Equal(["G 1/2","Rp 1/2"],ThreadCatalogs.Fitting(19,false).Select(s=>s.Size));
    }
    [Theory][InlineData(9,"M8")][InlineData(6.6,"M6")][InlineData(17.5,"M16")][InlineData(21,"M20")][InlineData(6.8,"M8")][InlineData(10.2,"M12")][InlineData(26,"M24")][InlineData(7.7,null)]
    public void AHoleNamesTheFastenerItIsMadeFor(double diameter,string? size)=>Assert.Equal(size,StandardParts.SizeForHole(diameter));

    static object Invoke(string name,Type parameter,object value)
    {
        var type=typeof(CadDocumentStorage).Assembly.GetType("Cadoryx.IO.Sections.MessagePackSections",true)!;
        try{return type.GetMethod(name,BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static,null,[parameter],null)!.Invoke(null,[value])!;}
        catch(TargetInvocationException e) when(e.InnerException is not null){ExceptionDispatchInfo.Capture(e.InnerException).Throw();throw;}
    }
    static GeometryRecipe RoundTrip(GeometryRecipe recipe)
    {
        var bytes=MessagePackSerializer.Serialize((PackRecipe)Invoke("R",typeof(GeometryRecipe),recipe));
        return (GeometryRecipe)Invoke("R",typeof(PackRecipe),MessagePackSerializer.Deserialize<PackRecipe>(bytes));
    }
    public static IEnumerable<object[]> Recipes()
    {
        // The second value says whether the file must declare the hole-standards capability.
        yield return [Hole(9),false];
        yield return [Hole(9) with{Standard=new(8,ClearanceFit.Normal),Thread=null},false];
        yield return [Hole(6.8) with{Thread=MetricThreadHoles.Create(8)},false];
        yield return [Hole(6.8) with{Thread=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M8"))},false];
        yield return [Hole(22) with{Standard=new(0,ClearanceFit.Normal){Catalog=ClearanceCatalogs.Metric,Size="M20"}},true];
        yield return [Hole(.266*25.4) with{Standard=new(0,ClearanceFit.Normal){Catalog=ClearanceCatalogs.Inch,Size="1/4"}},true];
        yield return [Hole(7) with{Thread=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M8x1"),ThreadHand.Left)},true];
        yield return [Hole(.201*25.4) with{Thread=MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC"),representation:ThreadHoleRepresentation.Modeled)},true];
        var npt=ThreadCatalogs.Find(ThreadCatalogs.Pipe,"1/4-18 NPT");
        yield return [Hole(npt.PilotMm!.Value) with{Through=false,Depth=20,Thread=MetricThreadHoles.Create(npt,through:false,depthMm:15)},true];
        yield return [Hole(9) with{Head=HoleHead.Counterbore,HeadDiameter=15,HeadDepth=8.6,Standard=new(8,ClearanceFit.Normal),
            Seat=new(FastenerSeats.Catalog,FastenerSeats.SocketHeadCapScrew,"M8"),SlotLength=30,SlotAngle=.5},true];
        yield return [Hole(9) with{SlotLength=30},true];
        yield return [new ThreadFeatureRecipe(Body,RigidTransform3d.Translate(1,2,3),6.35,true,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Inch,"1/4-20 UNC"),through:false,depthMm:12,representation:ThreadHoleRepresentation.Modeled,external:true)),true];
        yield return [new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,19,false,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Pipe,"G 1/2"),ThreadHand.Left,through:false,depthMm:12)),true];
    }
    [Theory][MemberData(nameof(Recipes))]
    public void FilesKeepEverySizeSeatAndSlot(GeometryRecipe recipe,bool declares)
    {
        recipe.Validate();var restored=RoundTrip(recipe);Assert.Equal(recipe,restored);
        Assert.Equal(declares,ExtendedModelingCapability.UsesHoleStandards(recipe));
        if(recipe is HoleRecipe hole)Assert.Equal(declares,ExtendedModelingCapability.UsesHoleStandards(new HolePatternRecipe(FeatureId.New(),hole,
            new RepetitionRecipe(Body,RepetitionKind.Linear,RigidTransform3d.Identity,2,10,[Guid.NewGuid()]))));
    }
    [Fact] public void AForgedSizeOrSeatIsRefusedOnReading()
    {
        var hole=Hole(9) with{Head=HoleHead.Counterbore,HeadDiameter=15,HeadDepth=8.6,Seat=new(FastenerSeats.Catalog,FastenerSeats.SocketHeadCapScrew,"M8")};
        var packed=(PackRecipe)Invoke("R",typeof(GeometryRecipe),hole);
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Hole=packed.Hole! with{Seat=["other-v1",FastenerSeats.SocketHeadCapScrew,"M8"]}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Hole=packed.Hole! with{ClearanceSize="M8"}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),packed with{Hole=packed.Hole! with{HeadDiameter=16}}));
        var thread=(PackRecipe)Invoke("R",typeof(GeometryRecipe),new ThreadFeatureRecipe(Body,RigidTransform3d.Identity,8,true,
            MetricThreadHoles.Create(ThreadCatalogs.Find(ThreadCatalogs.Metric,"M8x1"),through:false,depthMm:10,external:true)));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),thread with{ThreadFeature=thread.ThreadFeature! with{Size="M8x2"}}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),thread with{Kind="hole"}));
        Assert.ThrowsAny<Exception>(()=>Invoke("R",typeof(PackRecipe),thread with{Numbers=[8.5,1]}));
    }
}
