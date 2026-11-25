using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Nodes;
using Cadoryx.Commands;
using Cadoryx.Commands.Analysis;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Editor.Analysis;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Analysis;
using Cadoryx.Kernel.Abstractions.Assets;
using Xunit;
using Xunit.Abstractions;
using static Cadoryx.Tests.Analysis.StudyBody;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Analysis;

/// <summary>Meshes, refusals, storage, stale faces, export and caching of static studies.</summary>
public sealed class StaticStudyTests(ITestOutputHelper output)
{
    private static readonly RigidTransform3d At=RigidTransform3d.Identity;
    private static RigidTransform3d Turned=>new(new(3,4,5),Quaterniond.FromEulerDegrees(20,30,40));
    public static TheoryData<string,double,double,double> Shapes=>new()
    {
        // name, mesh size, allowed volume error, allowed area error
        {"box",5,1e-12,1e-12},{"box",2.5,1e-12,1e-12},{"turned box",10,1e-12,1e-12},{"wedge",8,1e-12,1e-12},{"narrow wedge",5,1e-12,1e-12},{"plate",10,1e-12,1e-12},{"step",5,1e-12,1e-12},{"slot",8,1e-12,1e-12},
        {"cylinder",5,1e-3,1e-3},{"cylinder",2.5,1e-4,1e-4},{"sphere",2.5,1e-3,1e-3},{"cone",5,5e-3,5e-3},{"torus",4,5e-3,5e-3},{"drilled plate",5,1e-4,1e-4},{"tube",5,1e-4,1e-4},{"cross drilling",5,1e-3,1e-3},
        {"boss",5,1e-3,1e-3},{"lens",4,1e-3,1e-3},{"small hole",5,1e-4,1e-4}
    };
    private static Task<StudyBody> Shape(string name)=>name switch
    {
        "box"=>Create(new BoxRecipe(60,20,10,At)),"turned box"=>Create(new BoxRecipe(60,20,10,Turned)),"wedge"=>Create(new WedgeRecipe(30,20,10,5,At)),"narrow wedge"=>Create(new WedgeRecipe(30,20,10,.5,At)),
        "plate"=>Create(new BoxRecipe(60,60,1,At)),"step"=>Create(new BoxRecipe(40,40,10,At),null,(BooleanOperation.Fuse,new BoxRecipe(39.7,40,12,At))),
        "slot"=>Create(new BoxRecipe(40,40,40,At),null,(BooleanOperation.Cut,new BoxRecipe(.8,30,60,RigidTransform3d.Translate(20,-1,-1)))),
        "cylinder"=>Create(new CylinderRecipe(10,40,At)),"sphere"=>Create(new SphereRecipe(10,At)),"cone"=>Create(new ConeRecipe(10,0,20,At)),"torus"=>Create(new TorusRecipe(20,6,At)),
        "drilled plate"=>Create(new BoxRecipe(100,50,5,At),null,(BooleanOperation.Cut,new CylinderRecipe(5,20,RigidTransform3d.Translate(50,25,-5)))),
        "tube"=>Create(new CylinderRecipe(20,30,At),null,(BooleanOperation.Cut,new CylinderRecipe(10,50,RigidTransform3d.Translate(0,0,-5)))),
        "cross drilling"=>Create(new BoxRecipe(40,40,40,At),null,(BooleanOperation.Cut,new CylinderRecipe(8,60,RigidTransform3d.Translate(20,20,-5))),(BooleanOperation.Cut,new CylinderRecipe(6,80,new(new(-10,20,20),Quaterniond.FromEulerDegrees(0,90,0))))),
        "boss"=>Create(new BoxRecipe(40,40,10,At),null,(BooleanOperation.Fuse,new CylinderRecipe(8,40,RigidTransform3d.Translate(20,20,5)))),
        "lens"=>Create(new SphereRecipe(20,At),null,(BooleanOperation.Common,new SphereRecipe(20,RigidTransform3d.Translate(0,0,30)))),
        "small hole"=>Create(new BoxRecipe(40,40,10,At),null,(BooleanOperation.Cut,new CylinderRecipe(.5,40,RigidTransform3d.Translate(20,20,-5)))),
        _=>throw new ArgumentOutOfRangeException(nameof(name))
    };
    private static Task<AnalysisMesh> Mesh(StudyBody b,double size,CancellationToken token=default,int limit=AnalysisMeshOptions.ElementLimit)
        =>StudyBody.Kernel.MeshAnalysisBodyAsync(b.Document.Bodies[b.Body].Geometry,[],new(size,limit),b.Session.Assets,null,token);

    [Theory][MemberData(nameof(Shapes))]
    public async Task AMeshFollowsTheBody(string name,double size,double volume,double area)
    {
        await using var b=await Shape(name);var m=await Mesh(b,size);var r=m.Report;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,$"{name} {size}: {r}"));
        Assert.True(Math.Abs(r.VolumeError)<=volume&&Math.Abs(r.AreaError)<=area,$"{r.VolumeError:E2} {r.AreaError:E2}");
        // Planar bodies come out exactly; every face has its own triangles; no element is badly shaped.
        Assert.True(r.MinimumDihedralDegrees>=10&&r.MaximumDihedralDegrees<=170&&r.MinimumScaledJacobian>.15);
        Assert.Equal(b.Faces.Select(f=>f.Index).Order(),m.TriangleFaces.Distinct().Order());
        var normal=Vector3d.Zero;
        for(int t=0;t<m.TriangleCount;t++)foreach(var (u,v,w) in QuadraticTriangle.Seven)normal+=QuadraticTriangle.Normal(m.Nodes,m.Triangles.AsSpan(6*t,6),u,v)*w;
        Assert.True(normal.Length<1e-9*r.AreaMm2);
        // The triangles belong to the elements and are oriented outwards: the divergence of x is three volumes.
        double enclosed=0;var n=new double[6];
        for(int t=0;t<m.TriangleCount;t++)
            foreach(var (u,v,w) in QuadraticTriangle.Seven)
            {
                QuadraticTriangle.Shape(u,v,n);var p=Vector3d.Zero;for(int i=0;i<6;i++)p+=m.Nodes[m.Triangles[6*t+i]]*n[i];
                enclosed+=p.Dot(QuadraticTriangle.Normal(m.Nodes,m.Triangles.AsSpan(6*t,6),u,v))*w/3;
            }
        Assert.Equal(1,enclosed/r.VolumeMm3,9);
    }

    [Fact]
    public async Task EqualInputGivesEqualMeshesAndResults()
    {
        await using var b=await Shape("drilled plate");
        var study=b.Study(6,[Fix(b.Plane(-1,0,0,0))],Force(b.Plane(1,0,0,100),0,0,-50),Gravity(0,0,-9.81));
        await using var other=await Create(new BoxRecipe(100,50,5,At),Steel,(BooleanOperation.Cut,new CylinderRecipe(5,20,RigidTransform3d.Translate(50,25,-5))));
        var again=other.Study(6,[Fix(other.Plane(-1,0,0,0))],Force(other.Plane(1,0,0,100),0,0,-50),Gravity(0,0,-9.81));
        await Assert.ThrowsAsync<CadValidationException>(()=>b.Run(study));// no properties
        var first=await other.Run(again);var second=await other.Run(again);var same=await Mesh(b,6);
        Assert.Equal(first.Mesh.Nodes,second.Mesh.Nodes);Assert.Equal(first.Mesh.Elements,second.Mesh.Elements);Assert.Equal(first.Mesh.Nodes,same.Nodes);
        Assert.Equal(first.Solution.Displacements,second.Solution.Displacements);Assert.Equal(first.Solution.NodalStress,second.Solution.NodalStress);Assert.Equal(first.Label,second.Label);
        Assert.Equal(again.Fingerprint(other.Document),first.Fingerprint);
    }

    [Fact]
    public async Task ReactionsBalanceEveryKindOfLoad()
    {
        await using var b=await Create(new BoxRecipe(60,40,20,At),Steel,(BooleanOperation.Cut,new CylinderRecipe(8,60,RigidTransform3d.Translate(30,20,-5))));
        var hole=b.Kind("Cylinder").Single();
        var r=await b.Run(6,[Fix(b.Plane(0,0,-1,0)),Fix(b.Plane(-1,0,0,0),true,false,false)],Force(b.Plane(1,0,0,60),10,-20,30),Force(hole,100,0,0),Pressure(3,b.Plane(0,0,1,20)),Gravity(9.81,0,-9.81));
        double body=(60*40*20-Math.PI*64*20)*7.85e-6*9.81,top=3*(60*40-Math.PI*64);
        var applied=new Vector3d(110+body,-20,30-top-body);
        Assert.True((r.Solution.AppliedForce-applied).Length<1e-4*applied.Length,$"{r.Solution.AppliedForce} {applied}");
        Assert.True((r.Solution.AppliedForce+r.Solution.ReactionForce).Length<1e-7*applied.Length);Assert.True(r.Solution.MomentImbalance<1e-8);
        Assert.Equal(1,r.Solution.ExternalWorkNmm/(2*r.Solution.StrainEnergyNmm),7);
        // A closed pressure vessel has no net force: pressure on the bore alone gives none.
        var bore=await b.Run(6,[Fix(b.Plane(0,0,-1,0))],Pressure(5,hole));Assert.True(bore.Solution.AppliedForce.Length<1e-3*5*2*Math.PI*8*20);
    }

    [Fact]
    public async Task ABodyThatCanStillMoveIsRefusedWithItsFreeMotions()
    {
        await using var b=await Create(new BoxRecipe(60,40,20,At),Steel);var load=Force(b.Plane(1,0,0,60),100,0,0);var left=b.Plane(-1,0,0,0);
        async Task<string> Refused(params StudyFixture[] fixtures)=>(await Assert.ThrowsAsync<CadValidationException>(()=>b.Run(10,fixtures,load))).Message;
        var x=await Refused(Fix(left,true,false,false));
        Assert.Contains("translation along (0, 1, 0)",x);Assert.Contains("translation along (0, 0, 1)",x);Assert.Contains("rotation about (1, 0, 0)",x);Assert.DoesNotContain("translation along (1, 0, 0)",x);
        var rolling=await Refused(Fix(left,true,false,false),Fix(b.Plane(0,-1,0,0),false,true,false));
        Assert.Contains("translation along (0, 0, 1)",rolling);Assert.Equal(1,rolling.Split("translation").Length-1);Assert.DoesNotContain("rotation",rolling);
        Assert.Contains("rotation about",await Refused(Fix(b.Plane(0,0,-1,0),false,false,true),Fix(b.Plane(0,0,1,20),false,false,true)));
        Assert.Contains("No face is fixed",await Refused());
        await b.Run(10,[Fix(left)],load);
    }

    [Fact]
    public async Task EveryReasonToRefuseIsListedAtOnce()
    {
        await using var b=await Create(new BoxRecipe(60,40,20,At),new(){YoungsModulusMPa=1000},density:0.000001);
        var study=b.Study(10,[],[]);var problems=study.Problems(b.Document);
        Assert.Contains(problems,p=>p.Contains("Poisson's ratio, yield strength",StringComparison.Ordinal));Assert.Contains("No face is fixed.",problems);Assert.Contains("There is no load.",problems);
        await using var bare=await Create(new BoxRecipe(60,40,20,At),material:false);
        Assert.Contains("The body has no material.",bare.Study(10,[]).Problems(bare.Document));
        await using var rubber=await Create(new BoxRecipe(10,10,10,At),Steel with{PoissonRatio=.499});
        Assert.Contains(rubber.Study(5,[]).Problems(rubber.Document),p=>p.Contains("0.499",StringComparison.Ordinal));
        Assert.Contains("no longer exists",Assert.Single((study with{Body=BodyId.New()}).Problems(b.Document)));
        Assert.Contains(study.Problems(b.Document with{Bodies=b.Document.Bodies.SetItem(b.Body,b.Document.Bodies[b.Body] with{Producer=null})}),p=>p.Contains("its own document",StringComparison.Ordinal));
        // The mesh limits and a hopeless size.
        Assert.Contains("larger mesh size",(await Assert.ThrowsAsync<CadValidationException>(()=>Mesh(b,.05))).Message);
        Assert.Contains("elements",(await Assert.ThrowsAsync<CadValidationException>(()=>Mesh(b,2,limit:1000))).Message);
        await using var sphere=await Create(new SphereRecipe(10,At));
        Assert.True(Math.Abs((await Mesh(sphere,100)).Report.VolumeError)<=AnalysisMeshReport.MaximumVolumeError);
    }

    [Fact]
    public void InvalidStudiesAreRefused()
    {
        var doc=DocumentSnapshot.Create("x");var face=new ExactTopologySelection(doc.Id,FeatureId.New(),GeometryRevisionId.New(),new(new string('a',64)),new string('B',64),3,HistoryShapeKind.Face,"adapter");
        var fixture=new StudyFixture(Guid.NewGuid(),[face]);var force=new StudyLoad(Guid.NewGuid(),StudyLoadKind.Force,[face],new(1,0,0));
        var good=new StaticStudy(Guid.NewGuid(),"Study",BodyId.New(),[fixture],[force],2);good.Validate(doc.Id);
        void Bad(StaticStudy s)=>Assert.Throws<CadValidationException>(()=>s.Validate(doc.Id));
        foreach(double size in new[]{0,-1,double.NaN,double.PositiveInfinity,1e7})Bad(good with{MeshSizeMm=size});
        Bad(good with{Name=" "});Bad(good with{Id=Guid.Empty});Bad(good with{Fixtures=default});Bad(good with{Fixtures=[fixture with{X=false,Y=false,Z=false}]});
        Bad(good with{Fixtures=[fixture with{Faces=[]}]});Bad(good with{Fixtures=[fixture with{Faces=[face,face]}]});Bad(good with{Fixtures=[fixture with{Faces=[face with{DocumentId=DocumentId.New()}]}]});
        Bad(good with{Fixtures=[fixture with{Faces=[face with{Kind=HistoryShapeKind.Edge}]}]});Bad(good with{Fixtures=[fixture,fixture]});
        Bad(good with{Loads=[force with{Vector=new(double.NaN,0,0)}]});Bad(good with{Loads=[force with{Vector=Vector3d.Zero}]});Bad(good with{Loads=[force with{PressureMPa=1}]});Bad(good with{Loads=[force with{Kind=(StudyLoadKind)9}]});
        Bad(good with{Loads=[new(Guid.NewGuid(),StudyLoadKind.Pressure,[face],Vector3d.Zero)]});Bad(good with{Loads=[new(Guid.NewGuid(),StudyLoadKind.Pressure,[face],new(1,0,0),1)]});
        Bad(good with{Loads=[new(Guid.NewGuid(),StudyLoadKind.Gravity,[face],new(0,0,-9.81))]});Bad(good with{Loads=[new(Guid.NewGuid(),StudyLoadKind.Gravity,[],Vector3d.Zero)]});
        Bad(good with{Loads=[..Enumerable.Range(0,65).Select(_=>force with{Id=Guid.NewGuid()})]});
        Assert.Equal(good,good with{Fixtures=[fixture with{Faces=[face]}]});Assert.NotEqual(good,good with{MeshSizeMm=3});
        Assert.Throws<CadValidationException>(()=>StaticStudy.ValidateAll(new[]{good,good with{Id=Guid.NewGuid(),Name="study "}}.ToImmutableDictionary(s=>s.Id),doc.Id));
        Assert.Throws<CadValidationException>(()=>new AnalysisMeshOptions(double.NaN).Validate());Assert.Throws<CadValidationException>(()=>new AnalysisMeshOptions(1,0).Validate());
        Assert.Throws<CadValidationException>(()=>new ElasticMaterial(1,.5,1).Validate());Assert.Throws<CadValidationException>(()=>new ElasticMaterial(double.NaN,.3,1).Validate());
    }

    [Fact]
    public async Task MeshingAndSolvingCanBeCancelled()
    {
        await using var b=await Create(new BoxRecipe(100,100,60,At),Steel);
        using var cancel=new CancellationTokenSource(60);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Mesh(b,4,cancel.Token));
        var mesh=await Mesh(b,12);int solved=0;using var stop=new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(()=>ElasticSolver.Solve(mesh,new(210000,.3,7.85e-6),[new(new HashSet<int>{b.Plane(-1,0,0,0).FullTopologyIndex},true,true,true)],
            [new(StudyLoadKind.Gravity,new HashSet<int>(),new(0,0,-9.81),0)],null,new Now(p=>{solved++;if(p>.25)stop.Cancel();}),stop.Token));
        Assert.True(solved>0);
        // Too few iterations: refused instead of used.
        Assert.Contains("not solved",Assert.Throws<CadValidationException>(()=>ElasticSolver.Solve(mesh,new(210000,.3,7.85e-6),[new(new HashSet<int>{b.Plane(-1,0,0,0).FullTopologyIndex},true,true,true)],
            [new(StudyLoadKind.Gravity,new HashSet<int>(),new(0,0,-9.81),0)],new(1e-10,5))).Message);
    }
    private sealed class Now(Action<double> act):IProgress<double>{public void Report(double value)=>act(value);}

    // ---- document

    private static async Task<(StudyBody Body,StaticStudy Study)> Stored()
    {
        var b=await Create(new BoxRecipe(60,40,20,At),Steel);var study=b.Study(8,[Fix(b.Plane(-1,0,0,0)),Fix(b.Plane(0,0,-1,0),false,false,true)],Force(b.Plane(1,0,0,60),100,0.1,0),Pressure(-2.5,b.Plane(0,0,1,20)),Gravity(0,0,-9.80665));
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,study));return (b,study);
    }
    [Fact]
    public async Task StudiesAreEditedWithUndoAndSavedWithTheirOwnCapability()
    {
        var (b,study)=await Stored();await using var _=b;using var files=new TestFiles();var path=files.PathFor("study.cadoryx");
        await b.Session.UndoAsync();Assert.Empty(b.Document.StaticStudies);await b.Session.RedoAsync();Assert.Equal(study,b.Document.StaticStudies[study.Id]);
        var renamed=study with{Name="Renamed",MeshSizeMm=4};
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,renamed));Assert.Equal(renamed,b.Document.StaticStudies[study.Id]);
        await b.Session.UndoAsync();Assert.Equal(study,b.Document.StaticStudies[study.Id]);
        await b.Session.SaveAsync(new CadDocumentStorage(),path);var manifest=CadoryxArchive.Manifest(path);
        Assert.Contains(StaticStudySectionStorage.Capability,manifest.RequiredCapabilities);Assert.Equal("0.7.22",manifest.ApplicationVersion);
        using(var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()))
        {
            Assert.Equal(study,loaded.Snapshot.StaticStudies[study.Id]);
            // The reopened study still runs on the stored geometry.
            Assert.Empty(study.Problems(loaded.Snapshot));
        }
        // Without studies neither the section, the capability nor the version is written.
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,null));await b.Session.SaveAsync(new CadDocumentStorage(),path);manifest=CadoryxArchive.Manifest(path);
        Assert.DoesNotContain(StaticStudySectionStorage.Capability,manifest.RequiredCapabilities);Assert.DoesNotContain(manifest.Sections,s=>s.Kind==StaticStudySectionStorage.Kind);
        Assert.Equal(MaterialEngineeringSectionStorage.Version,manifest.ApplicationVersion);
        using(var old=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore()))Assert.Empty(old.Snapshot.StaticStudies);
        await Assert.ThrowsAsync<CadValidationException>(()=>b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,null)));
    }
    [Fact]
    public async Task ADeclarationThatDoesNotMatchTheFileIsRefused()
    {
        var (b,study)=await Stored();await using var _=b;using var files=new TestFiles();var path=files.PathFor("study.cadoryx");await b.Session.SaveAsync(new CadDocumentStorage(),path);
        var without=files.PathFor("without.cadoryx");File.Copy(path,without);
        CadoryxArchive.RewriteManifest(without,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Remove(StaticStudySectionStorage.Capability)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>new CadDocumentStorage().LoadAsync(without,new MemoryAssetStore()));
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,null));var plain=files.PathFor("plain.cadoryx");await b.Session.SaveAsync(new CadDocumentStorage(),plain);
        CadoryxArchive.RewriteManifest(plain,m=>m with{RequiredCapabilities=m.RequiredCapabilities.Add(StaticStudySectionStorage.Capability)});
        await Assert.ThrowsAsync<InvalidDataException>(()=>new CadDocumentStorage().LoadAsync(plain,new MemoryAssetStore()));
        // A damaged section is refused as well.
        var bytes=StaticStudySectionStorage.Encode(b.Document with{StaticStudies=ImmutableDictionary<Guid,StaticStudy>.Empty.Add(study.Id,study)});
        Assert.Equal(study,StaticStudySectionStorage.Read(bytes,"json",1,b.Document.Id)[study.Id]);
        var json=JsonNode.Parse(bytes)!;json["studies"]![0]!["meshSizeMm"]=-1;
        Assert.ThrowsAny<Exception>(()=>StaticStudySectionStorage.Read(System.Text.Encoding.UTF8.GetBytes(json.ToJsonString()),"json",1,b.Document.Id));
        Assert.Throws<NotSupportedException>(()=>StaticStudySectionStorage.Read(bytes,"json",2,b.Document.Id));
    }
    [Fact]
    public async Task FacesOfAnEarlierBodyAreListedAndRefusedAndReturnWithUndo()
    {
        var (b,study)=await Stored();await using var _=b;var cache=new StaticStudyCache();
        var result=await b.Run(study);cache.Store(b.Document.Id,result);Assert.Same(result,cache.Find(b.Document,study));
        var feature=b.Document.Features.Values.Single();
        await b.Session.ExecuteAsync(new RecomputeCommand(feature.Id,new BoxRecipe(80,40,20,At)));
        var problems=study.Problems(b.Document);Assert.Equal(4,problems.Count(p=>p.Contains("select it again",StringComparison.Ordinal)));
        Assert.Contains("Fixture 2",string.Join('\n',problems));Assert.Contains("Load 2",string.Join('\n',problems));
        await Assert.ThrowsAsync<CadValidationException>(()=>b.Run(study));Assert.Null(cache.Find(b.Document,study));
        // Stale faces may stay while other things change, but a new stale face is refused.
        await b.Session.ExecuteAsync(new SetStaticStudyCommand(study.Id,study with{MeshSizeMm=9}));await b.Session.UndoAsync();
        var fresh=study with{Id=Guid.NewGuid(),Name="Other"};
        Assert.Contains("select it again",(await Assert.ThrowsAsync<CadValidationException>(()=>b.Session.ExecuteAsync(new SetStaticStudyCommand(fresh.Id,fresh)))).Message);
        await Assert.ThrowsAsync<CadValidationException>(()=>StudyBody.Kernel.MeshAnalysisBodyAsync(b.Document.Bodies[b.Body].Geometry,study.Faces.ToArray(),new(10),b.Session.Assets));
        await b.Session.UndoAsync();Assert.Empty(study.Problems(b.Document));Assert.Same(result,cache.Find(b.Document,study));
        // Another material invalidates the result too.
        var m=b.Document.Materials.Values.Single();await b.Session.ExecuteAsync(ResourceCommands.UpdateMaterial(m with{Engineering=Steel with{YoungsModulusMPa=200000}}));
        Assert.Null(cache.Find(b.Document,study));Assert.Null(new StaticStudyCache().Find(b.Document,study));
        // The study survives the deletion of its body and says so.
        Assert.Null(cache.Find(b.Document,study with{MeshSizeMm=7}));
    }
    [Fact]
    public async Task AConvergenceRunReportsTheChanges()
    {
        await using var b=await Create(new BoxRecipe(100,10,10,At),Steel);var study=b.Study(8,[Fix(b.Plane(-1,0,0,0))],Force(b.Plane(1,0,0,100),0,0,-50));double last=0;
        var c=await StaticStudyRunner.ConvergeAsync(b.Document,study,StudyBody.Kernel,b.Session.Assets,new Now(p=>last=p));
        foreach(var p in c.Points)output.WriteLine(p.ToString());
        Assert.InRange(c.Points.Length,2,3);Assert.True(c.Points.Zip(c.Points.Skip(1)).All(x=>x.Second.Elements>x.First.Elements));
        Assert.True(c.DisplacementChange is >=0 and <.02&&c.EnergyChange is >=0 and <.02&&c.StressChange>=0);Assert.Equal(1,last,6);Assert.Equal(c.Points[^1].Elements,c.Finest.Mesh.ElementCount);
        // Displacements of these elements approach from below.
        Assert.True(c.Points[^1].MaximumDisplacementMm>c.Points[0].MaximumDisplacementMm);
    }
    [Fact]
    public async Task ResultsAreWrittenAsCsvAndVtk()
    {
        await using var b=await Create(new BoxRecipe(20,10,10,At),Steel);var r=await b.Run(6,[Fix(b.Plane(-1,0,0,0))],Force(b.Plane(1,0,0,20),100,0,0));using var files=new TestFiles();
        var csv=files.PathFor("result.csv");var vtk=files.PathFor("result.vtk");await StaticStudyExport.WriteAsync(r,csv);await StaticStudyExport.WriteAsync(r,vtk);
        var lines=File.ReadAllLines(csv);Assert.Contains(lines,l=>l.StartsWith("# Numerical approximation",StringComparison.Ordinal));
        Assert.Equal(r.Mesh.Nodes.Length+r.Mesh.ElementCount,lines.Count(l=>l.Length>0&&char.IsAsciiDigit(l[0])));
        var row=lines.First(l=>l.StartsWith("0,",StringComparison.Ordinal)).Split(',');Assert.Equal(15,row.Length);Assert.Equal(r.Mesh.Nodes[0].X,double.Parse(row[1],CultureInfo.InvariantCulture));
        var text=File.ReadAllLines(vtk);Assert.Equal("# vtk DataFile Version 3.0",text[0]);Assert.Contains("Numerical approximation",text[1]);Assert.True(text[1].Length<=255);
        Assert.Contains($"POINTS {r.Mesh.Nodes.Length} double",text);Assert.Contains($"CELLS {r.Mesh.ElementCount} {11*r.Mesh.ElementCount}",text);Assert.Equal(r.Mesh.ElementCount,text.Count(l=>l=="24"));
        Assert.Contains($"POINT_DATA {r.Mesh.Nodes.Length}",text);Assert.Contains($"CELL_DATA {r.Mesh.ElementCount}",text);
        await Assert.ThrowsAsync<CadValidationException>(()=>StaticStudyExport.WriteAsync(r,files.PathFor("result.txt")));
    }
}
