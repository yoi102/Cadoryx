using Cadoryx.Commands;
using Cadoryx.Commands.Features;
using Cadoryx.Commands.History;
using Cadoryx.Db;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Db.Sketches;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.IO.Sections;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.NativeOcct.Topology;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;

namespace Cadoryx.Tests.History;

/// <summary>Named feature branches replayed onto another upstream feature.</summary>
public sealed class FeatureBranchTests
{
    private static readonly OcctGeometryKernel Kernel=new();
    private static void Same(System.Collections.Immutable.ImmutableArray<FeatureId> actual,params FeatureId[] expected)=>Assert.Equal(expected,actual.ToArray());
    private static SketchProfile Square(double s)=>new([new(0,0),new(s,0),new(s,s),new(0,s)]);
    private sealed class Model:IAsyncDisposable
    {
        public MemoryAssetStore Assets {get;}=new();
        public CadDocumentSession Session {get;private set;}=null!;
        public DocumentSnapshot Doc=>Session.Snapshot;
        public FeatureDefinition Box=>Doc.Features.Values.Single(f=>f.Recipe is BoxRecipe);
        public FeatureDefinition Get<T>() where T:GeometryRecipe=>Doc.Features.Values.Single(f=>f.Recipe is T);
        public PartDefinition Part=>(PartDefinition)Doc.Definitions[Box.PartId];
        public static async Task<Model> Create(){var m=new Model();m.Session=new(DocumentSnapshot.Create("Branches"),m.Assets,Kernel,new InlineSessionDispatcher());await m.Session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(40,30,20,RigidTransform3d.Identity),"Box"));return m;}
        public ExactTopologySelection Pick(FeatureDefinition feature,HistoryShapeKind kind,Func<ModelBounds,bool> choose)
        {
            using var shape=OcctGeometryBridge.ReadShape(feature.Result,Assets);using var map=TopologySnapshot.Create(shape);
            var native=kind==HistoryShapeKind.Face?OCCT.TopAbs_ShapeEnum.TopAbs_FACE:OCCT.TopAbs_ShapeEnum.TopAbs_EDGE;
            var item=map.Topology.Single(t=>{if(t.Kind!=native)return false;using var s=map.CopySubshape(t.Selection);return choose(s.GetBoundingBox());});
            return new(Doc.Id,feature.Id,feature.Result.Revision,feature.Result.AssetId,map.Fingerprint,item.Selection.Index,kind,OcctGeometryKernel.HistoryAdapterVersion);
        }
        /// <summary>A new feature right after the box, leaving the rest of the history on the box.</summary>
        public async Task<FeatureDefinition> InsertAfterBox(Func<BodyId,ICadDocumentCommand> command)
        {
            await Session.RollbackFeaturesAsync(Part.Id,1);var cursor=Session.FeatureCursor!;var before=Doc.Features.Keys.ToHashSet();
            await Session.ExecuteAsync(new InsertFeatureAtCursorCommand(command(Box.OutputBodyId),cursor));
            return Doc.Features.Values.Single(f=>!before.Contains(f.Id));
        }
        public ICadDocumentCommand Cut(BodyId body,double x,double y,double size,double depth)=>new AddExtrusionCommand(new ExtrudeRecipe(Square(size),depth,RigidTransform3d.Translate(x,y,20),
            new(ExtrusionSide.Negative,Operation:ExtrusionOperation.Cut,Source:Box.Result)),"Cut",targetBody:body);
        public async Task<Guid> Name(FeatureId first,string name)
        {var b=FeatureBranch.From(Doc,first,name);await Session.ExecuteAsync(new SetFeatureBranchCommand(b.Id,b));return b.Id;}
        public ValueTask DisposeAsync()=>Session.DisposeAsync();
    }

    [Fact]
    public async Task ABranchFollowsAnInsertedFeatureAndItsPickedFaceIsTraced()
    {
        await using var m=await Model.Create();
        var top=m.Pick(m.Box,HistoryShapeKind.Face,b=>b.Minimum.Z>19.9);
        await m.Session.ExecuteAsync(new AddFaceFeatureCommand(m.Box.OutputBodyId,new ShellRecipe(m.Box.Result,[top],2),"Shell"));
        await m.Session.ExecuteAsync(BodyEditCommands.Scale(m.Get<ShellRecipe>().OutputBodyId,2,new()));
        var shell=m.Get<ShellRecipe>();var scale=m.Get<ScaleRecipe>();
        var branch=await m.Name(shell.Id,"Hollow");Same(m.Doc.FeatureBranches[branch].Features,shell.Id,scale.Id);Assert.Equal(m.Box.Id,m.Doc.FeatureBranches[branch].Upstream);
        // A boss standing on the bottom face, outside the wall.
        var boss=await m.InsertAfterBox(body=>new AddExtrusionCommand(new ExtrudeRecipe(Square(6),5,RigidTransform3d.Translate(10,10,0),
            new(ExtrusionSide.Negative,Operation:ExtrusionOperation.Fuse,Source:m.Box.Result)),"Boss",targetBody:body));
        Same(m.Part.Features,m.Box.Id,boss.Id,shell.Id,scale.Id);var before=m.Doc;Assert.Equal(2,before.Bodies.Count);
        await m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,boss.Id));var after=m.Doc;after.Validate();
        Same(after.Features[shell.Id].Inputs,boss.Id);Assert.Equal(boss.Id,after.FeatureBranches[branch].Upstream);Assert.Empty(ReplayFeatureBranchCommand.NeedsReselection(before,after,branch));
        Same(m.Part.Features,m.Box.Id,boss.Id,shell.Id,scale.Id);Assert.Single(after.Bodies);
        // The same as shelling the boss directly: a solid boss outside the floor is hollowed from inside where the wall is thinner than it.
        using var direct=await Kernel.EvaluateAsync(new ShellRecipe(boss.Result,[m.Pick(boss,HistoryShapeKind.Face,b=>b.Minimum.Z>19.9)],2),m.Assets);
        Assert.Equal(direct.Geometry.VolumeMm3,after.Features[shell.Id].Result.VolumeMm3,6);Assert.Equal(8*direct.Geometry.VolumeMm3,after.Features[scale.Id].Result.VolumeMm3,4);
        Assert.NotEqual(before.Features[shell.Id].Result.VolumeMm3,after.Features[shell.Id].Result.VolumeMm3);
        await m.Session.UndoAsync();Assert.Same(before,m.Doc);await m.Session.RedoAsync();Assert.Same(after,m.Doc);
        using var files=new TestFiles();var path=files.PathFor("branch.cadoryx");await m.Session.SaveAsync(new CadDocumentStorage(),path);
        var manifest=CadoryxArchive.Manifest(path);Assert.Contains(FeatureBranchSectionStorage.Capability,manifest.RequiredCapabilities);Assert.Equal("0.7.17",manifest.ApplicationVersion);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,m.Assets);Assert.Equal(after.FeatureBranches[branch],loaded.Snapshot.FeatureBranches[branch]);
    }

    [Fact]
    public async Task AnEdgeTheNewUpstreamRemovesStopsTheReplayAndListsTheFeature()
    {
        await using var m=await Model.Create();
        var corner=m.Pick(m.Box,HistoryShapeKind.Edge,b=>b.Minimum.X>39.9&&b.Minimum.Y>29.9);
        await m.Session.ExecuteAsync(new ExactLocalFeatureCommand(corner,LocalFeatureOperation.Fillet,2));
        var fillet=m.Get<HistoryFilletRecipe>();var branch=await m.Name(fillet.Id,"Round");
        var cut=await m.InsertAfterBox(body=>m.Cut(body,35,25,10,20));var before=m.Doc;
        var error=await Assert.ThrowsAsync<CadValidationException>(()=>m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,cut.Id)));
        Assert.Contains(fillet.Name,error.Message);Assert.Contains("HISTORY.DELETED",error.Message);Assert.Same(before,m.Doc);
    }

    [Fact]
    public async Task AnExactFilletFollowsItsEdge()
    {
        await using var m=await Model.Create();
        var corner=m.Pick(m.Box,HistoryShapeKind.Edge,b=>b.Minimum.X>39.9&&b.Minimum.Y>29.9);
        await m.Session.ExecuteAsync(new ExactLocalFeatureCommand(corner,LocalFeatureOperation.Fillet,2));
        var fillet=m.Get<HistoryFilletRecipe>();var branch=await m.Name(fillet.Id,"Round");
        var cut=await m.InsertAfterBox(body=>m.Cut(body,5,5,10,6));
        await m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,cut.Id));m.Doc.Validate();
        Assert.Equal(24000-600-(4-Math.PI)*20,m.Doc.Features[fillet.Id].Result.VolumeMm3,6);Assert.Equal(cut.Id,m.Doc.Features[fillet.Id].TopologyBinding!.TargetFeatureId);
    }

    [Fact]
    public async Task ALaterMemberWithPickedTopologyIsFrozenAndListed()
    {
        await using var m=await Model.Create();
        await m.Session.ExecuteAsync(BodyEditCommands.Scale(m.Box.OutputBodyId,2,new()));var scale=m.Get<ScaleRecipe>();
        await m.Session.ExecuteAsync(new AddFaceFeatureCommand(scale.OutputBodyId,new ShellRecipe(scale.Result,[m.Pick(scale,HistoryShapeKind.Face,b=>b.Minimum.Z>39.9)],2),"Shell"));
        var shell=m.Get<ShellRecipe>();var branch=await m.Name(scale.Id,"Big");
        var cut=await m.InsertAfterBox(body=>m.Cut(body,5,5,10,6));var before=m.Doc;
        await m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,cut.Id));
        Assert.Equal(8*(24000-600),m.Doc.Features[scale.Id].Result.VolumeMm3,5);Assert.False(m.Doc.Features[scale.Id].IsStale);
        Assert.True(m.Doc.Features[shell.Id].IsStale);Same(ReplayFeatureBranchCommand.NeedsReselection(before,m.Doc,branch),shell.Id);
    }

    [Fact]
    public async Task BranchesRefuseWhatTheyCannotNameAndForgetDeletedFeatures()
    {
        await using var m=await Model.Create();
        await m.Session.ExecuteAsync(BodyEditCommands.Scale(m.Box.OutputBodyId,2,new()));var scale=m.Get<ScaleRecipe>();
        await m.Session.ExecuteAsync(BodyEditCommands.Move(scale.OutputBodyId,RigidTransform3d.Translate(1,0,0),false));var move=m.Get<TransformRecipe>();
        Assert.Throws<CadValidationException>(()=>FeatureBranch.From(m.Doc,m.Box.Id,"None"));
        var branch=await m.Name(scale.Id,"Big");
        await Assert.ThrowsAsync<CadValidationException>(()=>m.Name(move.Id,"big"));
        await Assert.ThrowsAsync<CadValidationException>(()=>m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,move.Id)));
        await Assert.ThrowsAsync<CadValidationException>(()=>m.Session.ExecuteAsync(new ReplayFeatureBranchCommand(branch,m.Box.Id)));
        await m.Session.ExecuteAsync(new DeleteFeatureCommand(move.Id));Same(m.Doc.FeatureBranches[branch].Features,scale.Id);
        await m.Session.ExecuteAsync(new DeleteFeatureCommand(scale.Id));Assert.Empty(m.Doc.FeatureBranches);m.Doc.Validate();
        await m.Session.UndoAsync();Assert.Single(m.Doc.FeatureBranches);
        await m.Session.ExecuteAsync(new SetFeatureBranchCommand(branch,null));Assert.Empty(m.Doc.FeatureBranches);
    }
}
