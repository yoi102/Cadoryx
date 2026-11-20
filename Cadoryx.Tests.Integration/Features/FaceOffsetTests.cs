using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.NativeOcct;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.Db.History;
using Cadoryx.Commands.Features;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Features;

/// <summary>Moving selected faces of any surface type along their normals (G15).</summary>
public sealed class FaceOffsetTests
{
    private static async Task<(CadDocumentSession Session,FeatureDefinition Source)> Part(GeometryRecipe recipe)
    {
        var session=new CadDocumentSession(DocumentSnapshot.Create("Faces"),new MemoryAssetStore(),new OcctGeometryKernel(),new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(recipe,"Part"));
        return (session,session.Snapshot.Features.Values.Single());
    }
    private static ExactTopologySelection Face(CadDocumentSession session,FeatureDefinition source,Func<ModelBounds,global::OCCT.GeomAbs_SurfaceType,bool> predicate)
    {
        using var shape=OcctGeometryBridge.ReadShape(source.Result,session.Assets);using var map=TopologySnapshot.Create(shape);
        var row=map.Topology.Single(t=>
        {
            if(t.Kind!=global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return false;using var face=map.CopySubshape(t.Selection);
            return predicate(face.GetBoundingBox(),face.GetFaceSurfaceSnapshot().SurfaceType);
        });
        return new(session.Snapshot.Id,source.Id,source.Result.Revision,source.Result.AssetId,map.Fingerprint,row.Selection.Index,HistoryShapeKind.Face,OcctGeometryKernel.HistoryAdapterVersion);
    }

    [Fact]
    public async Task PlanarFacesMoveAndNeighboursFollow()
    {
        var (session,source)=await Part(new BoxRecipe(10,12,15,RigidTransform3d.Identity));
        await using var _=session;
        var top=Face(session,source,(b,_)=>Math.Abs(b.Minimum.Z-15)<1e-5&&Math.Abs(b.Maximum.Z-15)<1e-5);
        var left=Face(session,source,(b,_)=>Math.Abs(b.Minimum.X)<1e-5&&Math.Abs(b.Maximum.X)<1e-5);
        await session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new FaceOffsetRecipe(source.Result,[top,left],2),"Grown"));
        var g=session.Snapshot.Bodies.Values.Single().Geometry;
        Assert.Equal(12*12*17,g.VolumeMm3,4);Assert.Equal(17,g.Bounds.Max.Z,4);Assert.Equal(-2,g.Bounds.Min.X,4);
        var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is FaceOffsetRecipe);
        var keys=ParameterTargets.All(session.Snapshot).Where(t=>t.Owner==feature.Id.Value).Select(t=>t.Property).ToArray();
        Assert.Equal(["Distance"],keys);
        using var files=new TestFiles();
        string path=files.PathFor("offset.cadoryx");await session.SaveAsync(new CadDocumentStorage(),path);
        using var loaded=await new CadDocumentStorage().LoadAsync(path,new MemoryAssetStore());
        var saved=Assert.IsType<FaceOffsetRecipe>(loaded.Snapshot.Features.Values.Single(f=>f.Recipe is FaceOffsetRecipe).Recipe);
        Assert.Equal(2,saved.Distance);Assert.Equal(2,saved.Faces.Length);
    }

    [Theory][InlineData(1.0)][InlineData(-1.5)]
    public async Task ACylindricalFaceChangesItsRadius(double distance)
    {
        var (session,source)=await Part(new CylinderRecipe(5,20,RigidTransform3d.Identity));
        await using var _=session;
        var side=Face(session,source,(_,type)=>type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Cylinder);
        await session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new FaceOffsetRecipe(source.Result,[side],distance),"Radius"));
        var g=session.Snapshot.Bodies.Values.Single().Geometry;
        Assert.Equal(Math.PI*(5+distance)*(5+distance)*20,g.VolumeMm3,3);Assert.Equal(5+distance,g.Bounds.Max.X,4);
    }

    [Fact]
    public async Task ASphericalFaceGrowsAndBadDistancesAreRefused()
    {
        var (session,source)=await Part(new SphereRecipe(10,RigidTransform3d.Identity));
        await using var _=session;
        var sphere=Face(session,source,(_,type)=>type==global::OCCT.GeomAbs_SurfaceType.GeomAbs_Sphere);
        await session.ExecuteAsync(new AddFaceFeatureCommand(source.OutputBodyId,new FaceOffsetRecipe(source.Result,[sphere],2),"Bigger"));
        Assert.Equal(4.0/3*Math.PI*12*12*12,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,2);
        Assert.Throws<CadValidationException>(()=>new FaceOffsetRecipe(source.Result,[sphere],0).Validate());
        Assert.Throws<CadValidationException>(()=>new FaceOffsetRecipe(source.Result,[],1).Validate());
    }

    [Fact]
    public async Task TheFaceEditorPreviewsAndCommitsAFaceOffset()
    {
        var (session,source)=await Part(new BoxRecipe(10,12,15,RigidTransform3d.Identity));
        await using var _=session;var kernel=new OcctGeometryKernel();
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            await using(var editor=new FaceFeatureEditorViewModel(vm,kernel,FaceFeatureKind.OffsetFaces))
            {
                Assert.True(editor.IsOffsetFaces);Assert.True(editor.UsesFaceList);
                editor.SelectedSource=Assert.Single(editor.Sources);
                editor.PickExact(Face(session,source,(b,_)=>Math.Abs(b.Minimum.Z-15)<1e-5&&Math.Abs(b.Maximum.Z-15)<1e-5));
                editor.FaceOffsetDistance=3;
                await editor.PreviewCommand.ExecuteAsync(null);Assert.True(editor.CanConfirm,editor.Status);
                await editor.ConfirmCommand.ExecuteAsync(null);
            }
            Assert.Equal(10*12*18,session.Snapshot.Bodies.Values.Single().Geometry.VolumeMm3,4);
            var feature=session.Snapshot.Features.Values.Single(f=>f.Recipe is FaceOffsetRecipe);
            await using var reopened=new FaceFeatureEditorViewModel(vm,kernel,FaceFeatureKind.OffsetFaces,feature.Id);
            Assert.Equal(3,reopened.FaceOffsetDistance);Assert.Single(reopened.ClosingFaces);
        }
        finally{await vm.StopToolsAsync();vm.Detach();}
    }
}
