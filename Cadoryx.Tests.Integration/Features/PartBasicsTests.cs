using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Features;

/// <summary>Step 2 of docs/CAD_WORKFLOW_COMPARISON.md 5.5 (part basics): revolve ends, helix and spiral, spring, face fillet and full round.</summary>
public sealed class PartBasicsTests
{
    private static string Key(Exception error)=>Assert.IsType<CadMessage>(error.Data[CadMessage.DataKey]).Key;
    private static double TorusVolume(double major,double minor=1)=>2*Math.PI*Math.PI*major*minor*minor;
    // A unit circle 6 mm off the Z axis, drawn in the XZ meridian plane: a full turn makes a torus.
    private static RevolveRecipe Ring(double angle)=>new(SketchProfile.FromCircle(new(6,0),1),angle,RigidTransform3d.Identity);
    private static async Task<GeometryResult> Evaluate(GeometryRecipe recipe,IAssetStore assets)
    {
        var result=await new OcctGeometryKernel().EvaluateAsync(recipe,assets);
        using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
        Assert.True(shape.GetValidationReport(true,true).IsValid);return result;
    }

    [Fact]
    public async Task RevolutionsTurnTheOtherWayBothWaysAndBySecondAngles()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        // The profile sits on +X; turning positive about Z sweeps into +Y, reversed into -Y.
        using(var plain=await kernel.EvaluateAsync(Ring(Math.PI/2),assets))
        {Assert.Equal(TorusVolume(6)/4,plain.Geometry.VolumeMm3,5);Assert.True(plain.Geometry.Bounds.Min.Y>-1e-6);Assert.True(plain.Geometry.Bounds.Max.Y>6);}
        using(var reversed=await kernel.EvaluateAsync(Ring(Math.PI/2) with{Side=ExtrusionSide.Negative},assets))
        {Assert.Equal(TorusVolume(6)/4,reversed.Geometry.VolumeMm3,5);Assert.True(reversed.Geometry.Bounds.Max.Y<1e-6);Assert.True(reversed.Geometry.Bounds.Min.Y<-6);}
        using(var mid=await kernel.EvaluateAsync(Ring(Math.PI/2) with{Side=ExtrusionSide.Symmetric},assets))
        {
            Assert.Equal(TorusVolume(6)/4,mid.Geometry.VolumeMm3,5);
            // Half each way: 45° about Z either side of the profile.
            Assert.Equal(mid.Geometry.Bounds.Max.Y,-mid.Geometry.Bounds.Min.Y,5);Assert.Equal(7*Math.Sin(Math.PI/4),mid.Geometry.Bounds.Max.Y,4);
        }
        using(var two=await kernel.EvaluateAsync(Ring(Math.PI/2) with{Side=ExtrusionSide.TwoSides,SecondAngleRadians=Math.PI/6},assets))
        {Assert.Equal(TorusVolume(6)*(1.0/4+1.0/12),two.Geometry.VolumeMm3,5);Assert.Equal(-7*Math.Sin(Math.PI/6),two.Geometry.Bounds.Min.Y,4);}
        using(var full=await kernel.EvaluateAsync(Ring(Math.PI*1.5) with{Side=ExtrusionSide.TwoSides,SecondAngleRadians=Math.PI/2},assets))
            Assert.Equal(TorusVolume(6),full.Geometry.VolumeMm3,5);
        Assert.Throws<CadValidationException>(()=>(Ring(Math.PI*1.5) with{Side=ExtrusionSide.TwoSides,SecondAngleRadians=Math.PI}).Validate());
        Assert.Throws<CadValidationException>(()=>(Ring(Math.PI) with{Side=ExtrusionSide.Positive,SecondAngleRadians=1}).Validate());
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void UpToAVertexOrAFaceThroughTheAxisTurnsToItsExactAngle()
    {
        // A vertex at 120° about Z from the profile's half-plane (+X): the revolution turns 120°, or 240° reversed.
        var vertex=new RevolveLimit(RevolveLimitKind.Vertex,new(10*Math.Cos(2*Math.PI/3),10*Math.Sin(2*Math.PI/3),3),Vector3d.Zero);
        var up=Ring(1) with{Limit=vertex};up.Validate();
        Assert.Equal(2*Math.PI/3,RevolveEnds.LimitAngle(up),12);
        Assert.Equal(4*Math.PI/3,RevolveEnds.LimitAngle(up with{Side=ExtrusionSide.Negative}),12);
        var (start,sweep)=RevolveEnds.Sweep(up with{Side=ExtrusionSide.Negative});Assert.Equal(-4*Math.PI/3,start,12);Assert.Equal(4*Math.PI/3,sweep,12);
        // A face whose plane holds the axis: the half the clicked point is on decides.
        var normal=new Vector3d(-Math.Sin(Math.PI/4),Math.Cos(Math.PI/4),0);
        var face=new RevolveLimit(RevolveLimitKind.PlanarFace,new(-5*Math.Cos(Math.PI/4),-5*Math.Sin(Math.PI/4),1),normal);
        Assert.Equal(Math.PI*5/4,RevolveEnds.LimitAngle(Ring(1) with{Limit=face}),12);
        // A plane off the axis gives no one angle; a point on the axis or in the profile's half-plane neither.
        var off=face with{Point=face.Point+normal*2};
        Assert.Equal("Db.RevolutionFaceMustHoldAxis",Key(Assert.Throws<CadValidationException>(()=>RevolveEnds.LimitAngle(Ring(1) with{Limit=off}))));
        Assert.Equal("Db.RevolutionLimitOnAxis",Key(Assert.Throws<CadValidationException>(()=>RevolveEnds.LimitAngle(Ring(1) with{Limit=vertex with{Point=new(0,0,4)}}))));
        Assert.Equal("Db.RevolutionLimitInProfilePlane",Key(Assert.Throws<CadValidationException>(()=>RevolveEnds.LimitAngle(Ring(1) with{Limit=vertex with{Point=new(3,0,4)}}))));
        Assert.Equal("Db.RevolutionLimitOneDirection",Key(Assert.Throws<CadValidationException>(()=>(up with{Side=ExtrusionSide.Symmetric}).Validate())));
    }

    [Fact]
    public async Task UpToEndsAreBuiltAndKeptInTheFileBehindTheirCapability()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Revolve ends"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        await session.ExecuteAsync(new AddBodyCommand(Ring(Math.PI),"Plain"));
        using var files=new TestFiles();var storage=new CadDocumentStorage();
        var plainPath=files.PathFor("plain.cadoryx");await session.SaveAsync(storage,plainPath);
        var plainManifest=CadoryxArchive.Manifest(plainPath);
        Assert.DoesNotContain(PartBasicsCapability.Name,plainManifest.RequiredCapabilities);Assert.NotEqual(ExtendedModelingCapability.PartBasicsVersion,plainManifest.ApplicationVersion);
        var vertex=new RevolveLimit(RevolveLimitKind.Vertex,new(0,8,2),Vector3d.Zero);
        await session.ExecuteAsync(new AddBodyCommand(Ring(1) with{Side=ExtrusionSide.Negative,Limit=vertex},"Up to vertex"));
        await session.ExecuteAsync(new AddBodyCommand(Ring(Math.PI/3) with{Side=ExtrusionSide.TwoSides,SecondAngleRadians=Math.PI/4},"Two"));
        var upTo=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Up to vertex").Geometry;
        Assert.Equal(TorusVolume(6)*3/4,upTo.VolumeMm3,5);
        var path=files.PathFor("ends.cadoryx");await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(PartBasicsCapability.Name,manifest.RequiredCapabilities);
        Assert.Equal(ExtendedModelingCapability.PartBasicsVersion,manifest.ApplicationVersion);Assert.Equal(ExtendedModelingCapability.SheetMetalFeaturesVersion,CadDocumentStorage.NewestWriterVersion);
        using var loaded=await storage.LoadAsync(path,new MemoryAssetStore());
        var revolutions=loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<RevolveRecipe>().ToArray();
        Assert.Contains(revolutions,r=>r.Side==ExtrusionSide.Negative&&r.Limit==vertex);
        Assert.Contains(revolutions,r=>r.Side==ExtrusionSide.TwoSides&&r.SecondAngleRadians==Math.PI/4);
        Assert.Contains(revolutions,RevolveEnds.IsPlain);
    }

    [Theory]
    [InlineData(false,0.0)][InlineData(true,0.0)][InlineData(false,10.0)][InlineData(true,-5.0)]
    public async Task AHelixIsAnExactWireAlongItsFormula(bool left,double taperDegrees)
    {
        var assets=new MemoryAssetStore();
        var placement=new RigidTransform3d(new(5,-3,2),Quaterniond.FromEulerDegrees(30,-20,10));
        var helix=new HelixRecipe(placement,12,4,3.5){LeftHanded=left,StartAngleRadians=0.4,TaperRadians=taperDegrees*Math.PI/180};
        using var evaluated=await Evaluate(helix,assets);var geometry=evaluated.Geometry;Assert.Equal(BodyKind.Wire,geometry.Kind);
        using var wire=OcctGeometryBridge.ReadShape(geometry,assets);
        var edge=Assert.Single(wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));
        var curve=edge.GetEdgeCurveSnapshot();
        foreach(double t in new[]{0,.25,.5,1})
        {
            var p=edge.EvaluateEdge(curve.FirstParameter+(curve.LastParameter-curve.FirstParameter)*t).Point;var q=helix.PointAt(t*Math.Tau*helix.Revolutions);
            Assert.InRange((new Vector3d(p.X,p.Y,p.Z)-q).Length,0,1e-6);
        }
        if(taperDegrees==0)Assert.Equal(3.5*Math.Sqrt(Math.Pow(Math.Tau*12,2)+16),wire.InspectProperties(MassPropertyKind.Length).Mass,5);
        // Seen against the axis as it rises, right-handed turns counter-clockwise.
        var start=placement.Inverse().Apply(helix.PointAt(0));var later=placement.Inverse().Apply(helix.PointAt(.1));
        Assert.Equal(left?-1:1,Math.Sign(start.X*later.Y-start.Y*later.X));
        edge.Dispose();
    }

    [Fact]
    public async Task AFlatSpiralGrowsByItsPitchEachTurn()
    {
        var assets=new MemoryAssetStore();
        var spiral=new HelixRecipe(RigidTransform3d.Identity,5,3,4){Kind=HelixKind.Spiral};
        using var evaluated=await Evaluate(spiral,assets);var geometry=evaluated.Geometry;
        Assert.Equal(17,spiral.EndRadius,12);Assert.Equal(0,geometry.Bounds.Min.Z,6);Assert.Equal(0,geometry.Bounds.Max.Z,6);
        using var wire=OcctGeometryBridge.ReadShape(geometry,assets);
        var edge=Assert.Single(wire.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_EDGE));var curve=edge.GetEdgeCurveSnapshot();
        var end=edge.EvaluateEdge(curve.LastParameter).Point;Assert.Equal(17,Math.Sqrt(end.X*end.X+end.Y*end.Y),6);edge.Dispose();
        Assert.Throws<CadValidationException>(()=>(spiral with{TaperRadians=.1}).Validate());
        Assert.Throws<CadValidationException>(()=>new HelixRecipe(RigidTransform3d.Identity,5,10,3){TaperRadians=-Math.PI/4}.Validate());
    }

    [Fact]
    public async Task SpringsOfRoundWireAndOfASketchProfileHoldTheirExactVolume()
    {
        var assets=new MemoryAssetStore();
        var helix=new HelixRecipe(RigidTransform3d.Identity,10,4,3);
        using var roundResult=await Evaluate(new SpringRecipe(helix,1.5),assets);var round=roundResult.Geometry;
        double length=3*Math.Sqrt(Math.Pow(Math.Tau*10,2)+16);
        Assert.Equal(BodyKind.Solid,round.Kind);Assert.Equal(Math.PI*.75*.75*length,round.VolumeMm3,4);
        // A rectangle 2 × 1.2 mm drawn on the XZ plane around the helix's start (10, 0, 0): a screw motion of area 2.4 at radius 10.
        var rectangle=new SketchProfile([new(9,-.6),new(11,-.6),new(11,.6),new(9,.6)]);
        var onXz=new RigidTransform3d(Vector3d.Zero,Quaterniond.FromAxisAngle(new(1,0,0),Math.PI/2));
        using var squareResult=await Evaluate(new SpringRecipe(helix,0){Profile=rectangle,ProfilePlacement=onXz},assets);var square=squareResult.Geometry;
        Assert.Equal(Math.Tau*3*2.4*10,square.VolumeMm3,4);
        foreach(var tapered in new[]{helix with{TaperRadians=.15},helix with{Kind=HelixKind.Spiral,Pitch=4}})
        {using var swept=await Evaluate(new SpringRecipe(tapered,1.2),assets);Assert.Equal(BodyKind.Solid,swept.Geometry.Kind);}
        Assert.Equal("Db.SpringTurnsTouch",Key(Assert.Throws<CadValidationException>(()=>new SpringRecipe(helix,4).Validate())));
        var kernel=new OcctGeometryKernel();
        Assert.Equal("Kernel.SpringProfileNeedsCylinder",Key(await Assert.ThrowsAsync<CadValidationException>(()=>kernel.EvaluateAsync(new SpringRecipe(helix with{TaperRadians=.1},0){Profile=rectangle,ProfilePlacement=onXz},assets))));
        Assert.Equal("Kernel.SpringProfileOffHelixStart",Key(await Assert.ThrowsAsync<CadValidationException>(()=>kernel.EvaluateAsync(new SpringRecipe(helix,0){Profile=rectangle,ProfilePlacement=new(new(0,3,0),onXz.Rotation)},assets))));
    }

    [Fact]
    public async Task AHelixIsAPipePathAndSpringsAndHelixesAreStored()
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Springs"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        var helix=new HelixRecipe(new(new(0,0,5),Quaterniond.Identity),8,3,2){LeftHanded=true,Input=HelixInput.HeightAndRevolutions};
        await session.ExecuteAsync(new AddBodyCommand(helix,"Helix"));
        var path=session.Snapshot.Bodies.Values.Single();Assert.Equal(BodyKind.Wire,path.Geometry.Kind);
        await session.ExecuteAsync(new AddPipeCommand(path.Id,1,0,"Coil"));
        var coil=session.Snapshot.Bodies.Values.Single(b=>b.Name=="Coil").Geometry;
        Assert.Equal(Math.PI*.25*2*Math.Sqrt(Math.Pow(Math.Tau*8,2)+9),coil.VolumeMm3,3);
        await session.ExecuteAsync(new AddBodyCommand(new SpringRecipe(new HelixRecipe(new(new(40,0,0),Quaterniond.Identity),6,2.5,4){TaperRadians=.05},1),"Spring"));
        using var files=new TestFiles();var file=files.PathFor("springs.cadoryx");await session.SaveAsync(new CadDocumentStorage(),file);
        Assert.Contains(PartBasicsCapability.Name,CadoryxArchive.Manifest(file).RequiredCapabilities);
        using var loaded=await new CadDocumentStorage().LoadAsync(file,new MemoryAssetStore());
        Assert.Equal(helix,loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<HelixRecipe>().Single());
        var spring=loaded.Snapshot.Features.Values.Select(f=>f.Recipe).OfType<SpringRecipe>().Single();
        Assert.Equal(1,spring.WireDiameter);Assert.Equal(.05,spring.Helix.TaperRadians);
        Assert.Single(loaded.Snapshot.Features.Values,f=>f.Recipe is PipeRecipe);
    }

    private static async Task<(CadDocumentSession Session,FeatureDefinition Source)> Part(GeometryRecipe recipe)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Blends"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));
        return (session,session.Snapshot.Features.Values.Single());
    }
    private static ExactTopologySelection Face(CadDocumentSession session,FeatureDefinition source,Func<ModelBounds,bool> predicate)
    {
        using var shape=OcctGeometryBridge.ReadShape(source.Result,session.Assets);using var map=TopologySnapshot.Create(shape);
        var row=map.Topology.Single(t=>
        {
            if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);
            return predicate(face.GetBoundingBox());
        });
        return new(session.Snapshot.Id,source.Id,source.Result.Revision,source.Result.AssetId,map.Fingerprint,row.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
    }
    private static bool At(double a,double b)=>Math.Abs(a-b)<1e-5;

    [Fact]
    public async Task AFaceFilletRoundsWhereTheSetsMeetAndRefusesFacesApart()
    {
        var (session,source)=await Part(new BoxRecipe(20,10,8,RigidTransform3d.Identity));
        await using var _=session;
        var top=Face(session,source,b=>At(b.Minimum.Z,8)&&At(b.Maximum.Z,8));
        var front=Face(session,source,b=>At(b.Minimum.Y,0)&&At(b.Maximum.Y,0));var back=Face(session,source,b=>At(b.Minimum.Y,10)&&At(b.Maximum.Y,10));
        var bottom=Face(session,source,b=>At(b.Minimum.Z,0)&&At(b.Maximum.Z,0));
        await session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new FaceFilletRecipe(source.Result,[top],[front,back],2),"Face fillet"));
        var g=session.Snapshot.Bodies.Values.Single().Geometry;
        Assert.Equal(20*10*8-2*(1-Math.PI/4)*4*20,g.VolumeMm3,4);
        var apart=new FaceFilletRecipe(source.Result,[top],[bottom],2);
        var error=await Assert.ThrowsAsync<CadValidationException>(()=>new OcctGeometryKernel().EvaluateAsync(apart,session.Assets));
        Assert.Equal("Kernel.FaceFilletSetsApart",Key(error));
        Assert.Equal("Db.FaceBlendFaceInTwoSets",Key(Assert.Throws<CadValidationException>(()=>new FaceFilletRecipe(source.Result,[top],[top,front],2).Validate())));
        using var files=new TestFiles();var file=files.PathFor("fillet.cadoryx");await session.SaveAsync(new CadDocumentStorage(),file);
        using var loaded=await new CadDocumentStorage().LoadAsync(file,new MemoryAssetStore());
        var kept=Assert.IsType<FaceFilletRecipe>(loaded.Snapshot.Features.Values.Single(f=>f.Recipe is FaceFilletRecipe).Recipe);
        Assert.Equal(2,kept.Radius);Assert.Equal(2,kept.SecondFaces.Length);
    }

    [Fact]
    public async Task AFullRoundReplacesARibTopByAHalfCylinderOfHalfItsWidth()
    {
        // A rib 6 mm wide (X 7..13), 12 mm high and 30 mm long on a plate 20 × 30 × 4: the round has a radius of 3 mm.
        var plate=new BoxRecipe(20,30,4,RigidTransform3d.Identity);
        var session=new CadDocumentSession(DocumentSnapshot.Create("Rib"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await using var _=session;
        await session.ExecuteAsync(new AddBodyCommand(plate,"Plate"));
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(6,30,12,RigidTransform3d.Translate(7,0,4)),"Rib"));
        await session.ExecuteAsync(new BooleanCommand(BooleanOperation.Fuse,[..session.Snapshot.Bodies.Keys]));
        var source=session.Snapshot.Features.Values.Single(f=>f.Recipe is BooleanRecipe);
        var left=Face(session,source,b=>At(b.Minimum.X,7)&&At(b.Maximum.X,7));var right=Face(session,source,b=>At(b.Minimum.X,13)&&At(b.Maximum.X,13));
        var top=Face(session,source,b=>At(b.Minimum.Z,16)&&At(b.Maximum.Z,16));
        double before=session.Snapshot.Bodies[source.OutputBodyId].Geometry.VolumeMm3;
        await session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new FullRoundFilletRecipe(source.Result,[left],[top],[right]),"Full round"));
        var g=session.Snapshot.Bodies.Values.Single(b=>b.Producer is {} p&&session.Snapshot.Features[p].Recipe is FullRoundFilletRecipe).Geometry;
        Assert.Equal(before-2*9*(1-Math.PI/4)*30,g.VolumeMm3,4);Assert.Equal(16,g.Bounds.Max.Z,5);
        using var shape=OcctGeometryBridge.ReadShape(g,session.Assets);
        Assert.Contains(shape.GetFaces(),f=>{using(f)return f.GetFaceSurfaceSnapshot().SurfaceType==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder;});
        // A side face the centre face does not meet gives no full round.
        var plateFace=Face(session,source,b=>At(b.Minimum.X,0)&&At(b.Maximum.X,0));
        var error=await Assert.ThrowsAsync<CadValidationException>(()=>new OcctGeometryKernel().EvaluateAsync(new FullRoundFilletRecipe(source.Result,[plateFace],[top],[right]),session.Assets));
        Assert.Equal("Kernel.FullRoundCentreNotBetween",Key(error));
    }
}
