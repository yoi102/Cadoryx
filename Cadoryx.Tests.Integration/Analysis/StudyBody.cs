using System.Collections.Immutable;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Db.Analysis;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Editor;
using Cadoryx.Editor.Analysis;
using Cadoryx.Kernel.Abstractions.Analysis;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.Analysis;

/// <summary>A document with one body and a material, and its faces found by position.</summary>
internal sealed class StudyBody:IAsyncDisposable
{
    public static readonly OcctGeometryKernel Kernel=new();
    public static readonly MaterialEngineering Steel=new(){YoungsModulusMPa=210000,PoissonRatio=.3,YieldStrengthMPa=355};
    public required CadDocumentSession Session {get;init;}
    public required BodyId Body {get;init;}
    public ImmutableArray<AnalysisFace> Faces {get;private set;}
    public DocumentSnapshot Document=>Session.Snapshot;

    public static async Task<StudyBody> Create(GeometryRecipe recipe,MaterialEngineering? engineering=null,double density=7.85e-6,bool material=true)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Study"),new MemoryAssetStore(),Kernel,new InlineSessionDispatcher());
        var m=new CadMaterial(MaterialId.New(),"Test steel",density){Engineering=engineering};
        await session.ExecuteAsync(ResourceCommands.AddMaterial(m));
        await session.ExecuteAsync(new AddBodyCommand(recipe,"Part",material:material?m.Id:null));
        var result=new StudyBody{Session=session,Body=session.Snapshot.Bodies.Keys.Single()};await result.Refresh();return result;
    }
    /// <summary>A body made of primitives one operation after the other.</summary>
    public static async Task<StudyBody> Create(GeometryRecipe first,MaterialEngineering? engineering,params (BooleanOperation Operation,GeometryRecipe Recipe)[] steps)
    {
        var assets=new MemoryAssetStore();var geometry=(await Kernel.EvaluateAsync(first,assets)).Geometry;
        foreach(var (operation,recipe) in steps)
            geometry=(await Kernel.EvaluateAsync(new BooleanRecipe(operation,[geometry,(await Kernel.EvaluateAsync(recipe,assets)).Geometry]),assets)).Geometry;
        var session=new CadDocumentSession(DocumentSnapshot.Create("Study"),assets,Kernel,new InlineSessionDispatcher());
        var m=new CadMaterial(MaterialId.New(),"Test steel",7.85e-6){Engineering=engineering};
        await session.ExecuteAsync(ResourceCommands.AddMaterial(m));
        await session.ExecuteAsync(new AddBodyCommand(new ImportedRecipe(geometry),"Part",material:m.Id));
        var result=new StudyBody{Session=session,Body=session.Snapshot.Bodies.Keys.Single()};await result.Refresh();return result;
    }
    public async Task Refresh()=>Faces=await Kernel.ListAnalysisFacesAsync(Document,Body,Session.Assets);
    /// <summary>The plane face with this outward normal and distance from the origin.</summary>
    public ExactTopologySelection Plane(double x,double y,double z,double distance)
    {
        var n=new Vector3d(x,y,z);
        return Faces.Single(f=>f.Normal is {} m&&(m-n).Length<1e-9&&Math.Abs(f.Centroid.Dot(n)-distance)<1e-9).Selection;
    }
    public ExactTopologySelection[] Kind(string kind)=>[..Faces.Where(f=>f.SurfaceKind==kind).Select(f=>f.Selection)];
    public static StudyFixture Fix(ExactTopologySelection face,bool x=true,bool y=true,bool z=true)=>new(Guid.NewGuid(),[face],x,y,z);
    public static StudyLoad Force(ExactTopologySelection face,double x,double y,double z)=>new(Guid.NewGuid(),StudyLoadKind.Force,[face],new(x,y,z));
    public static StudyLoad Pressure(double value,params ExactTopologySelection[] faces)=>new(Guid.NewGuid(),StudyLoadKind.Pressure,[..faces],Vector3d.Zero,value);
    public static StudyLoad Gravity(double x,double y,double z)=>new(Guid.NewGuid(),StudyLoadKind.Gravity,[],new(x,y,z));
    public StaticStudy Study(double size,StudyFixture[] fixtures,params StudyLoad[] loads)=>new(Guid.NewGuid(),"Study",Body,[..fixtures],[..loads],size);
    public Task<StaticStudyResult> Run(StaticStudy study,CancellationToken token=default)=>StaticStudyRunner.RunAsync(Document,study,Kernel,Session.Assets,null,token);
    public Task<StaticStudyResult> Run(double size,StudyFixture[] fixtures,params StudyLoad[] loads)=>Run(Study(size,fixtures,loads));
    public ValueTask DisposeAsync()=>Session.DisposeAsync();
}
