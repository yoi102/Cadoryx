using System.Collections.Immutable;
using System.Text.Json;
using Cadoryx.CommandLine;
using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Commands.Sketches;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.Editor.Sketches;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Measurement;
using Cadoryx.NativeOcct.Topology;
using Cadoryx.Sketching;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Cadoryx.ViewModels.Toolboxes;
using Xunit;

namespace Cadoryx.Tests.Features;

/// <summary>Scale, twist, guide and more sections of a sweep; loft points; walls, corners and hollow bodies.</summary>
public sealed class GuidedOptionsTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static RigidTransform3d PathFrame=>new(Vector3d.Zero,Quaterniond.FromEulerDegrees(90,0,0));
    private static SketchProfile Circle(double r)=>SketchProfile.FromCircle(new(0,0),r);
    private static SketchProfile Square(double half)=>new([new(-half,-half),new(half,-half),new(half,half),new(-half,half)]);
    private static SweepPath Straight=>new([new(new(0,0),new(0,10))],PathFrame);
    /// <summary>A quarter circle of radius 20 that leaves the origin along +Z towards +X.</summary>
    private static SweepPath Quarter=>new([new(new(0,0),new(20,20),new(20-20*Math.Cos(Math.PI/4),20*Math.Sin(Math.PI/4)))],PathFrame);
    private static SweepRecipe Sweep(SketchProfile profile,SweepPath path,SweepOptions options)=>new(new(profile,RigidTransform3d.Identity),path){Options=options};
    private static double Frustum(double area,double length,double scale)=>area*length/3*(1+scale+scale*scale);
    private static AuthoringSection At(SketchProfile profile,double x,double y,double z,double ry=0)=>new(profile,new(new(x,y,z),Quaterniond.FromEulerDegrees(0,ry,0)));
    private static async Task<(double Volume,Bounds3d Bounds,int Faces)> Evaluate(GeometryRecipe recipe)
    {
        var assets=new MemoryAssetStore();
        using var result=await Kernel.EvaluateAsync(recipe,assets);using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
        Assert.True(shape.GetSelfInterferenceReport().IsClear);return(result.Geometry.VolumeMm3,result.Geometry.Bounds,shape.GetTopologySummary().UniqueCounts.FaceCount);
    }
    private static readonly string[] SweepKinds=["scale-circle","scale-square","scale-hole","scale-arc","parallel","parallel-scale","twist","twist-back","guide","guide-scales","stations","station-inside"];
    public static TheoryData<string> Sweeps()=>new(SweepKinds);
    private static (SweepRecipe Recipe,double Volume,double Tolerance) Case(string kind)=>kind switch
    {
        "scale-circle"=>(Sweep(Circle(1),Straight,new(){EndScale=2}),Frustum(Math.PI,10,2),1e-9),
        "scale-square"=>(Sweep(Square(1),Straight,new(){EndScale=.5}),Frustum(4,10,.5),1e-9),
        "scale-hole"=>(Sweep(Circle(2) with{Holes=[new(new(0,0),1)]},Straight,new(){EndScale=2}),Frustum(3*Math.PI,10,2),1e-8),
        // On an arc the centroid stays on the path, so the volume is that of the straight one (Pappus).
        "scale-arc"=>(Sweep(Circle(1),Quarter,new(){EndScale=2}),Frustum(Math.PI,10*Math.PI,2),1e-7),
        // Sheared: the section keeps facing +Z, so only the height of the path counts.
        "parallel"=>(Sweep(Square(1),Quarter,new(){Orientation=SweepOrientation.KeepParallel}),80,1e-7),
        "parallel-scale"=>(Sweep(Square(1),Straight,new(){Orientation=SweepOrientation.KeepParallel,EndScale=2}),Frustum(4,10,2),1e-8),
        "twist"=>(Sweep(Square(1),Straight,new(){TwistAngle=Math.PI/2}),40,1e-8),
        "twist-back"=>(Sweep(Square(1),Straight,new(){TwistAngle=-3*Math.PI}),40,1e-6),
        "guide"=>(Sweep(Square(1),Straight,new(){Guide=new([new(new(0,0),new(5,10))],new(new(5,0,0),Quaterniond.FromEulerDegrees(90,0,90)))}),40,1e-8),
        "guide-scales"=>(Sweep(Circle(1),Straight,new(){Guide=new([new(new(1,0),new(2,10))],PathFrame),GuideScales=true}),Frustum(Math.PI,10,2),1e-7),
        "stations"=>(Sweep(Circle(1),Straight,new(){Stations=[new(0,At(Circle(2),0,0,10))]}),Frustum(Math.PI,10,2),1e-8),
        "station-inside"=>(Sweep(Square(1),new([new(new(0,0),new(0,10)),new(new(0,10),new(0,16))],PathFrame),
            new(){Stations=[new(0,At(Square(2),0,0,10)),new(1,At(Square(2),0,0,16))]}),double.NaN,0),
        _=>throw new ArgumentException(kind)
    };

    [Theory][MemberData(nameof(Sweeps))]
    public async Task SweepOptionsHaveTheirExactVolume(string kind)
    {
        var (recipe,volume,tolerance)=Case(kind);var actual=await Evaluate(recipe);
        if(double.IsNaN(volume))
        {
            // A smooth transition through the middle section: at least the box of the last part, and the sections are where they were put.
            Assert.InRange(actual.Volume,Frustum(4,10,2),16*16);Assert.Equal(16,actual.Bounds.Max.Z,6);Assert.True(actual.Bounds.Max.X>=2-1e-6);
        }
        else Assert.InRange(Math.Abs(actual.Volume-volume),0,tolerance);
    }

    [Fact]
    public async Task ATwistTurnsTheSectionTheSignedWayAndAGuideTurnsItTowardsTheGuide()
    {
        // A bar along X only: after a quarter turn its end lies along Y, on the counter-clockwise side.
        var bar=new SketchProfile([new(0,-.5),new(4,-.5),new(4,.5),new(0,.5)]);
        async Task<Bounds3d> Slice(SweepRecipe recipe,double z)
        {
            var assets=new MemoryAssetStore();using var result=await Kernel.EvaluateAsync(recipe,assets);using var shape=OcctGeometryBridge.ReadShape(result.Geometry,assets);
            using var box=new OCCT.BRepPrimAPI_MakeBox(new OCCT.gp_Pnt(-10,-10,z),20,20,.001);using var slab=new OCCT.TopoDS_Shape(box.Shape());using var common=shape.Common(slab);
            var b=common.GetBoundingBox();return new(new(b.Minimum.X,b.Minimum.Y,b.Minimum.Z),new(b.Maximum.X,b.Maximum.Y,b.Maximum.Z));
        }
        var top=await Slice(Sweep(bar,Straight,new(){TwistAngle=Math.PI/2}),9.999);
        Assert.InRange(top.Max.Y,3.99,4.01);Assert.InRange(top.Min.Y,-.02,.02);Assert.InRange(top.Max.X,.49,.52);
        var back=await Slice(Sweep(bar,Straight,new(){TwistAngle=-Math.PI/2}),9.999);Assert.InRange(back.Min.Y,-4.01,-3.99);
        var half=await Slice(Sweep(bar,Straight,new(){TwistAngle=Math.PI/2}),5);Assert.InRange(half.Max.X,2.9,3.25);Assert.InRange(half.Max.Y,2.9,3.25);
        // The guide runs from +X to the 45° direction.
        var guided=await Slice(Sweep(bar,Straight,new(){Guide=new([new(new(0,0),new(5,10))],new(new(5,0,0),Quaterniond.FromEulerDegrees(90,0,90)))}),9.999);
        Assert.InRange(guided.Max.Y,2.9,3.25);Assert.InRange(guided.Max.X,2.9,3.25);
    }

    [Fact]
    public async Task OptionsThatCannotBeBuiltExactlyAreRefused()
    {
        async Task Refused(SweepRecipe r){await Assert.ThrowsAnyAsync<Exception>(()=>Kernel.EvaluateAsync(r,new MemoryAssetStore()));}
        // Invalid combinations and places.
        Assert.Throws<CadValidationException>(()=>Sweep(Square(1),Straight,new(){TwistAngle=1,EndScale=2}).Validate());
        Assert.Throws<CadValidationException>(()=>Sweep(Square(1),Straight,new(){TwistAngle=100}).Validate());
        Assert.Throws<CadValidationException>(()=>Sweep(Square(1),Straight,new(){EndScale=0}).Validate());
        Assert.Throws<CadValidationException>(()=>Sweep(Square(1),Straight,new(){GuideScales=true}).Validate());
        Assert.Throws<CadValidationException>(()=>Sweep(Square(1),Straight,new(){Stations=[new(1,At(Square(2),0,0,10))]}).Validate());
        await Refused(Sweep(Square(1),Quarter,new(){TwistAngle=1}));
        await Refused(Sweep(Square(1),Straight,new(){Stations=[new(0,At(Square(2),0,0,9))]}));
        // A corner in the path has no one tangent for a section.
        await Refused(Sweep(Square(1),new([new(new(0,0),new(0,10)),new(new(0,10),new(10,10))],PathFrame),new(){Stations=[new(0,At(Square(2),0,0,10))]}));
        // The guide does not touch the section.
        await Refused(Sweep(Circle(1),Straight,new(){Guide=new([new(new(3,0),new(4,10))],PathFrame),GuideScales=true}));
    }

    [Theory][InlineData(1.1)][InlineData(1.5)][InlineData(2)][InlineData(3)][InlineData(.5)]
    public async Task AStraightGuideScalesACircleToIt(double end)=>
        Assert.Equal(Frustum(Math.PI,10,end),(await Evaluate(Sweep(Circle(1),Straight,new(){Guide=new([new(new(1,0),new(end,10))],PathFrame),GuideScales=true}))).Volume,6);

    private static readonly string[] LoftKinds=["pyramid","double","cone-from-point","spacing"];
    private static LoftRecipe Loft(string kind)
    {
        static LoftRecipe Of(LoftOptions options,bool ruled,params (double Z,SketchProfile Profile)[] stations)=>new(stations.Select(s=>RigidTransform3d.Translate(0,0,s.Z)).ToImmutableArray(),
            [new(Guid.Parse("7d0c2f67-2f1d-4d44-9d0f-5d8e51a40001"),null,stations.Select(s=>s.Profile).ToImmutableArray())],Ruled:ruled){Options=options};
        return kind switch
        {
            "pyramid"=>Of(new(EndPoint:new(0,0,6)),true,(0,Square(1))),"double"=>Of(new(new(0,0,-6),new(0,0,6)),true,(0,Square(1))),
            "cone-from-point"=>Of(new(StartPoint:new(0,0,-9)),true,(0,Circle(1)),(4,Circle(1))),
            "spacing"=>Of(new(Spacing:LoftSpacing.Uniform),false,(0,Square(1)),(3,Square(2)),(20,Square(1))),_=>throw new ArgumentException(kind)
        };
    }
    [Theory][InlineData("pyramid",8d)][InlineData("double",16d)][InlineData("cone-from-point",7*Math.PI)][InlineData("spacing",229.33333333333334)]
    public async Task LoftsStartAndEndInPoints(string kind,double volume)=>Assert.Equal(volume,(await Evaluate(Loft(kind))).Volume,6);

    [Fact]
    public async Task LoftPointsAndSpacingAreChecked()
    {
        var spaced=Loft("spacing");
        Assert.NotEqual((await Evaluate(spaced)).Volume,(await Evaluate(spaced with{Options=null})).Volume,1);
        Assert.Throws<CadValidationException>(()=>(Loft("pyramid") with{Options=null}).Validate());
        Assert.Throws<CadValidationException>(()=>(Loft("pyramid") with{Options=new(EndPoint:new(0,0,-1))}).Validate());
        Assert.Throws<CadValidationException>(()=>(Loft("pyramid") with{Options=new(StartPoint:new(0,0,1))}).Validate());
        Assert.Throws<CadValidationException>(()=>(Loft("double") with{Options=new(new(0,0,-6),new(0,0,6),LoftSpacing.Uniform)}).Validate());
        var holed=Loft("double");holed=holed with{Channels=holed.Channels.Add(new(Guid.NewGuid(),holed.Channels[0].Id,[Square(.5)]))};Assert.Throws<CadValidationException>(()=>holed.Validate());
    }

    [Fact]
    public async Task EveryOptionIsSavedWithItsDeclarationAndReadBack()
    {
        using var files=new TestFiles();var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Guided"),assets,Kernel,new InlineSessionDispatcher());
        var recipes=SweepKinds.Select(s=>(GeometryRecipe)Case(s).Recipe).Concat(LoftKinds.Select(l=>(GeometryRecipe)Loft(l))).ToArray();
        for(int i=0;i<recipes.Length;i++)await session.ExecuteAsync(new AddBodyCommand(recipes[i],"B"+i));
        var path=files.PathFor("options.cadoryx");await session.SaveAsync(storage,path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Equal("0.7.16",manifest.ApplicationVersion);Assert.Contains("cadoryx.guided-options.1",manifest.RequiredCapabilities);
        using(var loaded=await storage.LoadAsync(path,assets))
            for(int i=0;i<recipes.Length;i++)
            {
                var actual=loaded.Snapshot.Features.Values.Single(f=>f.Name=="B"+i).Recipe;
                if(recipes[i] is SweepRecipe s)Assert.True(s.Options!.SameAs(((SweepRecipe)actual).Options));else Assert.Equal(((LoftRecipe)recipes[i]).Options,((LoftRecipe)actual).Options);
            }
        CadoryxArchive.RewriteManifest(path,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove("cadoryx.guided-options.1")});
        await Assert.ThrowsAsync<InvalidDataException>(()=>storage.LoadAsync(path,assets));
        // Without options the file stays as before.
        var plain=files.PathFor("plain.cadoryx");await using var other=new CadDocumentSession(DocumentSnapshot.Create("Plain"),assets,Kernel,new InlineSessionDispatcher());
        await other.ExecuteAsync(new AddBodyCommand(new SweepRecipe(new(Circle(1),RigidTransform3d.Identity),Straight),"Plain"));await other.SaveAsync(storage,plain);
        Assert.DoesNotContain("cadoryx.guided-options.1",CadoryxArchive.Manifest(plain).RequiredCapabilities);
    }

    [Fact]
    public async Task TwistAndScaleAreDrivenByParameters()
    {
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Guided"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(Case("scale-circle").Recipe,"Scaled"));await session.ExecuteAsync(new AddBodyCommand(Case("twist").Recipe,"Twisted"));
        var scaled=session.Snapshot.Features.Values.Single(f=>f.Name=="Scaled");var twisted=session.Snapshot.Features.Values.Single(f=>f.Name=="Twisted");
        var s=new CadParameter(Guid.NewGuid(),"s",ParameterDimension.Scalar,"3");var t=new CadParameter(Guid.NewGuid(),"t",ParameterDimension.Angle,"45 deg");
        await session.ExecuteAsync(new SetParametersCommand(new([s,t],[new(Guid.NewGuid(),s.Id,ParameterTarget.Feature(scaled.Id,"EndScale")),new(Guid.NewGuid(),t.Id,ParameterTarget.Feature(twisted.Id,"Twist"))])));
        Assert.Equal(Frustum(Math.PI,10,3),session.Snapshot.Features[scaled.Id].Result.VolumeMm3,6);
        Assert.Equal(Math.PI/4,((SweepRecipe)session.Snapshot.Features[twisted.Id].Recipe).Options!.TwistAngle,12);
        await session.UndoAsync();Assert.Equal(Frustum(Math.PI,10,2),session.Snapshot.Features[scaled.Id].Result.VolumeMm3,6);
    }

    [Fact]
    public async Task TheEditorAuthorsEveryOptionAndSketchGuidesStayAssociated()
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());var solver=new ManagedSketchConstraintSolver();
        async Task<CadSketch> Store(string name,RigidTransform3d plane,Action<SketchDraft> draw)
        {
            var d=new SketchDraft(CadSketch.Create(part,name,plane));draw(d);await session.ExecuteAsync(new UpsertSketchCommand(d.Value,solver));return session.Snapshot.Sketches[d.Value.Id];
        }
        var section=await Store("Section",RigidTransform3d.Identity,d=>d.AddCircle(new(0,0),1));var path=await Store("Path",PathFrame,d=>d.AddLine(new(0,0),new(0,10)));
        // Drawn backwards: the guide is directed from the section on.
        var guide=await Store("Guide",PathFrame,d=>d.AddLine(new(2,10),new(1,0)));
        var end=await Store("End",RigidTransform3d.Translate(0,0,10),d=>d.AddCircle(new(0,0),2));
        var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            FeatureId created;
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Sweep))
            {
                editor.SelectedSweepProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==section.Id);editor.SelectedPathSketch=editor.PathSketches.Single(p=>p.Value==path.Id);
                editor.SelectedAvailableEdge=editor.AvailableEdges[0];editor.AddEdgeCommand.Execute(null);
                editor.EndScale=2;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                editor.TwistDegrees=90;Assert.False(editor.CanConfirm);await editor.PreviewCommand.ExecuteAsync(null);Assert.False(editor.CanConfirm);
                editor.EndScale=1;await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);editor.TwistDegrees=0;
                editor.SelectedAssignmentProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==end.Id);editor.AddSweepStationCommand.Execute(null);
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                Assert.Equal(0,Assert.Single(((SweepRecipe)editor.BuildRecipe()).Options!.Stations).AfterEdge);
                editor.RemoveSweepStationCommand.Execute(null);Assert.Empty(editor.SweepStations);
                editor.SelectedGuideSketch=editor.PathSketches.Single(p=>p.Value==guide.Id);editor.GuideScales=true;
                var built=(SweepRecipe)editor.BuildRecipe();Assert.Equal(new Point2d(1,0),built.Options!.Guide!.Curves[0].Start);Assert.All(built.Options.Guide.Source!.Edges,e=>Assert.True(e.Reverse));
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
                created=session.Snapshot.Features.Values.Single().Id;
            }
            Assert.Equal(Frustum(Math.PI,10,2),session.Snapshot.Features[created].Result.VolumeMm3,5);
            // Editing it again keeps everything; a moved guide rebuilds it.
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Sweep,created))
                Assert.True(((SweepRecipe)session.Snapshot.Features[created].Recipe).Options!.SameAs(((SweepRecipe)editor.BuildRecipe()).Options));
            var moved=new SketchDraft(session.Snapshot.Sketches[guide.Id]);moved.MovePoint(guide.Points.Single(p=>p.Position==new Point2d(2,10)).Id,new(1.5,10));
            await session.ExecuteAsync(new UpsertSketchCommand(moved.Value,solver));Assert.Equal(Frustum(Math.PI,10,1.5),session.Snapshot.Features[created].Result.VolumeMm3,5);
            await session.UndoAsync();Assert.Equal(Frustum(Math.PI,10,2),session.Snapshot.Features[created].Result.VolumeMm3,5);

            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft))
            {
                editor.SelectedAssignmentProfile=editor.Profiles.First(p=>p.Section.Source?.SketchId==section.Id);editor.AddStationCommand.Execute(null);editor.AssignProfileCommand.Execute(null);
                editor.Ruled=true;editor.HasEndPoint=true;editor.EndPoint.Z=9;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var cone=session.Snapshot.Features.Values.Single(f=>f.Recipe is LoftRecipe);Assert.Equal(3*Math.PI,cone.Result.VolumeMm3,6);
            await using(var editor=new GuidedEditorViewModel(document,Kernel,GuidedEditorKind.Loft,cone.Id)){Assert.True(editor.HasEndPoint);Assert.Equal(9,editor.EndPoint.Z);Assert.Equal(((LoftRecipe)cone.Recipe).Options,((LoftRecipe)editor.BuildRecipe()).Options);}
        }
        finally{document.Detach();}
    }

    [Fact]
    public async Task TheAgentAuthorsAndReadsBackTheOptions()
    {
        var(initial,part)=TestDocuments.SinglePart();await using var session=new CadDocumentSession(initial,new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());var document=new CadDocumentViewModel(session,Kernel,new CadMessageLog());
        try
        {
            var tools=new CadAgentToolset(new CadCommandLineService(),document);
            static object Frame(double x,double y,double z,double rx=0)=>new{translation=new[]{x,y,z},rotation=new[]{Math.Sin(rx/2),0d,0d,Math.Cos(rx/2)}};
            async Task<JsonElement> Create(object author)
            {
                using var json=JsonDocument.Parse(await tools.ExecuteAsync(new("1","cad_model",JsonSerializer.Serialize(new{action="create",documentId=session.Snapshot.Id.ToString(),stateId=session.Snapshot.StateId.ToString(),partId=part.ToString(),name="Made",authorJson=JsonSerializer.Serialize(author)})),default));
                return json.RootElement.Clone();
            }
            var frame=CadDatumJson.Frame(RigidTransform3d.Identity);var section=new{profile=CadModelJson.Write(Circle(1)),frame};
            var path=new{curves=CadModelJson.Write(Straight.Curves),frame=CadDatumJson.Frame(PathFrame)};
            var made=await Create(new{type="sweep",section,path,endScale=2});Assert.True(made.GetProperty("success").GetBoolean(),made.ToString());
            var feature=session.Snapshot.Features.Values.Single();Assert.Equal(2,((SweepRecipe)feature.Recipe).Options!.EndScale);
            var refused=await Create(new{type="sweep",section,path,endScale=2,twist=1});Assert.False(refused.GetProperty("success").GetBoolean());
            var cone=await Create(new{type="loft",stations=new[]{frame},channels=new[]{new{sections=new[]{section}}},ruled=true,endPoint=new[]{0d,0d,9d}});Assert.True(cone.GetProperty("success").GetBoolean(),cone.ToString());
            using var read=JsonDocument.Parse(await tools.ExecuteAsync(new("i","cad_inspect",JsonSerializer.Serialize(new{area="recipes",id=feature.Id.ToString()})),default));
            Assert.Contains("\"endScale\":2",read.RootElement.GetRawText());Assert.NotNull(Frame(0,0,0));
        }
        finally{document.Detach();}
    }

    private sealed class Box:IAsyncDisposable
    {
        public CadDocumentSession Session {get;}=new(DocumentSnapshot.Create("Walls"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        public FeatureDefinition Source=>Session.Snapshot.Features.Values.Single(f=>f.Recipe is BoxRecipe);
        public async Task Initialize()=>await Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Box"));
        public ExactTopologySelection Face(Func<ModelBounds,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(Source.Result,Session.Assets);using var map=TopologySnapshot.Create(shape);
            var item=map.Topology.Single(t=>{if(t.Kind!=OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);return choose(face.GetBoundingBox());});
            return new(Session.Snapshot.Id,Source.Id,Source.Result.Revision,Source.Result.AssetId,map.Fingerprint,item.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
        }
        public ExactTopologySelection Top=>Face(b=>b.Minimum.Z>19.9);
        public ExactTopologySelection Bottom=>Face(b=>b.Maximum.Z<.1);
        public ExactTopologySelection Left=>Face(b=>b.Maximum.X<.1);
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    [Fact]
    public async Task ShellWallsTakeTheirOwnThickness()
    {
        await using var f=new Box();await f.Initialize();
        var recipe=new ShellRecipe(f.Source.Result,[f.Top],2){FaceThicknesses=[new(f.Bottom,5),new(f.Left,3)]};
        Assert.Equal(24000-35*26*15,(await EvaluateIn(f,recipe)).VolumeMm3,6);
        // Outwards: the walls lie outside the box, whose edges are rounded or meet.
        var outward=new ShellRecipe(f.Source.Result,[f.Top],2,true){SharpCorners=true,FaceThicknesses=[new(f.Bottom,5)]};
        Assert.Equal(44*34*25-24000,(await EvaluateIn(f,outward)).VolumeMm3,6);
        Assert.Throws<CadValidationException>(()=>(recipe with{FaceThicknesses=[new(f.Top,3)]}).Validate());Assert.Throws<CadValidationException>(()=>(recipe with{FaceThicknesses=[new(f.Bottom,0)]}).Validate());
        Assert.Throws<CadValidationException>(()=>(recipe with{ClosingFaces=[]}).Validate());
        await f.Session.ExecuteAsync(new AddFaceFeatureCommand(f.Source.OutputBodyId,recipe,"Shell"));var shell=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is ShellRecipe);
        using var files=new TestFiles();var path=files.PathFor("shell.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);Assert.Equal("0.7.17",CadoryxArchive.Manifest(path).ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,f.Session.Assets))
        {var read=(ShellRecipe)loaded.Snapshot.Features[shell.Id].Recipe;Assert.Equal(recipe.FaceThicknesses.ToArray(),read.FaceThicknesses.ToArray());}
        // A changed source freezes it, as any selected face does.
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Source.Id,new BoxRecipe(41,30,20,RigidTransform3d.Identity)));Assert.True(f.Session.Snapshot.Features[shell.Id].IsStale);
    }
    private static async Task<GeometryAssetRef> EvaluateIn(Box f,GeometryRecipe recipe)
    {using var result=await Kernel.EvaluateAsync(recipe,f.Session.Assets);using var shape=OcctGeometryBridge.ReadShape(result.Geometry,f.Session.Assets);Assert.True(shape.GetSelfInterferenceReport().IsClear);return result.Geometry;}

    [Fact]
    public async Task ASolidOffsetKeepsSharpCornersOrOnlyItsWall()
    {
        await using var f=new Box();await f.Initialize();var g=f.Source.Result;
        Assert.Equal(44*34*24,(await EvaluateIn(f,new SolidOffsetRecipe(g,2){SharpCorners=true})).VolumeMm3,6);
        // Rounded: the Minkowski sum of the box and a ball.
        Assert.Equal(24000+2*2*(40*30+30*20+20*40)+Math.PI*4*(40+30+20)+4d/3*Math.PI*8,(await EvaluateIn(f,new SolidOffsetRecipe(g,2))).VolumeMm3,5);
        Assert.Equal(24000-36*26*16,(await EvaluateIn(f,new SolidOffsetRecipe(g,-2){Hollow=true})).VolumeMm3,6);
        Assert.Equal(44*34*24-24000,(await EvaluateIn(f,new SolidOffsetRecipe(g,2){Hollow=true,SharpCorners=true})).VolumeMm3,6);
        await f.Session.ExecuteAsync(new AddSolidOffsetCommand(f.Source.OutputBodyId,new(g,-2){Hollow=true},"Hollow"));var hollow=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is SolidOffsetRecipe);
        // It follows its source, unlike a shell with picked faces.
        await f.Session.ExecuteAsync(new RecomputeCommand(f.Source.Id,new BoxRecipe(50,30,20,RigidTransform3d.Identity)));Assert.Equal(30000-46*26*16,f.Session.Snapshot.Features[hollow.Id].Result.VolumeMm3,6);
        using var files=new TestFiles();var path=files.PathFor("hollow.cadoryx");await f.Session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,f.Session.Assets);Assert.Equal(f.Session.Snapshot.Features[hollow.Id].Recipe,loaded.Snapshot.Features[hollow.Id].Recipe);
    }

    [Fact]
    public async Task TheFaceEditorPicksWallsCornersAndHollow()
    {
        await using var f=new Box();await f.Initialize();var document=new CadDocumentViewModel(f.Session,Kernel,new CadMessageLog());
        try
        {
            FeatureId id;
            await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.Shell))
            {
                editor.SelectedSource=editor.Sources.Single();editor.Thickness=2;editor.PickExact(f.Top);editor.PicksWalls=true;editor.PickExact(f.Bottom);
                Assert.Single(editor.ClosingFaces);var wall=Assert.Single(editor.Walls);Assert.Equal(2,wall.Thickness);
                // Each face once.
                editor.PickExact(f.Top);Assert.Single(editor.Walls);
                editor.PickExact(f.Left);editor.RemoveWallCommand.Execute(null);Assert.Single(editor.Walls);
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                wall.Thickness=5;Assert.False(editor.CanConfirm);await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
                id=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is ShellRecipe).Id;
            }
            Assert.Equal(24000-36*26*15,f.Session.Snapshot.Features[id].Result.VolumeMm3,6);
            await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.Shell,id)){Assert.Equal(5,Assert.Single(editor.Walls).Thickness);editor.ClearFacesCommand.Execute(null);Assert.Empty(editor.Walls);}
            await f.Session.UndoAsync();
            await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.SolidOffset))
            {
                editor.SelectedSource=editor.Sources.Single();editor.OffsetDistance=2;editor.Hollow=true;editor.SharpCorners=true;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);await editor.ConfirmCommand.ExecuteAsync(null);
            }
            var made=f.Session.Snapshot.Features.Values.Single(x=>x.Recipe is SolidOffsetRecipe);Assert.Equal(44*34*24-24000,made.Result.VolumeMm3,6);
            await using(var editor=new FaceFeatureEditorViewModel(document,Kernel,FaceFeatureKind.SolidOffset,made.Id)){Assert.True(editor.Hollow&&editor.SharpCorners);}
        }
        finally{document.Detach();}
    }
}
