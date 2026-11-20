using System.Collections.Immutable;
using Cadoryx.Db;
using Cadoryx.IO;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Rendering;
using MessagePack;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.IO.Sections;

namespace Cadoryx.Tests.Viewport;

public sealed class GeometryPresentationBoundsTests
{
    [Theory,InlineData(false),InlineData(true)]
    public void CameraFramesPlacedFiniteGeometryWithoutChangingTheOriginalUnboundedMetadata(bool perspective)
    {
        var original=new Bounds3d(new(-1e100,-1e100,0),new(1e100,1e100,1.6));
        var finite=new Bounds3d(new(1,1,0),new(35,51,1.6));
        var geometry=new GeometryAssetRef(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Sheet,original,0,
            PresentationBounds:new(finite,true));
        var placement=new RigidTransform3d(new(10,-20,30),Quaterniond.FromAxisAngle(Vector3d.UnitZ,Math.PI/4));
        var item=new SceneItem(new(DocumentId.New(),[ComponentSlotId.New()]),BodyId.New(),geometry,placement,0xffffffff);
        var camera=new CadCamera(new(1000,1000,1000),Vector3d.Zero,Vector3d.UnitZ,1.5,1000,45,.01,10000,perspective,true);
        var target=SceneEnvelope.FitVisible(camera,new[]{item});
        Assert.True(target.Scale<200);Assert.True((target.Target-placement.Apply((finite.Min+finite.Max)/2)).Length<1e-9);
        var back=(target.Eye-target.Target).Normalized();var right=target.Up.Cross(back).Normalized();var up=back.Cross(right);
        foreach(var x in new[]{finite.Min.X,finite.Max.X})foreach(var y in new[]{finite.Min.Y,finite.Max.Y})foreach(var z in new[]{finite.Min.Z,finite.Max.Z})
        {
            var offset=placement.Apply(new(x,y,z))-target.Target;
            double depth=(target.Eye-target.Target).Length-offset.Dot(back);
            double halfHeight=perspective?depth*Math.Tan(target.FieldOfViewY*Math.PI/360):target.Scale/2;
            Assert.True(halfHeight>0);Assert.True(Math.Abs(offset.Dot(up))*1.14<halfHeight);
            Assert.True(Math.Abs(offset.Dot(right))*1.14<halfHeight*target.Aspect);
        }
        Assert.Same(geometry,item.Geometry);Assert.Equal(original,geometry.Bounds);
        Assert.True(geometry.PresentationBounds!.HasUnboundedExtents);
    }

    [Fact]
    public void KnownNoFiniteExtentIsDistinctFromLegacyUnknownAndVeryLargeFiniteGeometry()
    {
        var huge=new Bounds3d(new(-1e100,-1e100,-1e100),new(1e100,1e100,1e100));
        var geometry=new GeometryAssetRef(new(new string('a',64)),GeometryRevisionId.New(),BodyKind.Sheet,huge,0);
        var item=new SceneItem(new(DocumentId.New(),[ComponentSlotId.New()]),BodyId.New(),geometry,RigidTransform3d.Identity,0xffffffff);
        Assert.Equal(huge,SceneEnvelope.Measure([item]));
        var finite=item with{Geometry=geometry with{PresentationBounds=new(huge,false)}};
        Assert.Equal(huge,SceneEnvelope.Measure([finite])); // No magnitude-based clamping.
        var unbounded=item with{Geometry=geometry with{PresentationBounds=new(null,true)}};
        Assert.Null(SceneEnvelope.Measure([unbounded]));
        Assert.Equal(huge,unbounded.Geometry.Bounds);
        Assert.Null(geometry.PresentationBounds);
    }

    [Theory,InlineData(0),InlineData(1),InlineData(2)]
    public async Task DocumentRoundtripPreservesExplicitPresentationMetadataAndOriginalGeometry(int state)
    {
        // This checks storage semantics. It does not classify the fixture's
        // native geometry or prove an unbounded model can render.
        using var files=new TestFiles();var assets=new MemoryAssetStore();var storage=new CadDocumentStorage();
        var fixture=Path.Combine(AppContext.BaseDirectory,"Fixtures","Storage","v2-box.cadoryx");
        using(var loaded=await storage.LoadAsync(fixture,assets))
        {
            var before=loaded.Snapshot;var body=Assert.Single(before.Bodies.Values);
            CadPresentationBounds? display=state switch{0=>null,1=>new(body.Geometry.Bounds,false),_=>new(null,true)};
            var geometry=body.Geometry with{PresentationBounds=display};
            var changed=before with
            {
                Bodies=before.Bodies.SetItem(body.Id,body with{Geometry=geometry}),
                Features=before.Features.ToImmutableDictionary(p=>p.Key,p=>p.Value with{Result=geometry})
            };
            changed.Validate();var path=files.PathFor("presentation.cadoryx");await storage.SaveAsync(changed,assets,path);
            using var restored=await storage.LoadAsync(path,assets);
            var after=restored.Snapshot.Bodies[body.Id].Geometry;
            Assert.Equal(geometry,after);Assert.Equal(body.Geometry.Bounds,after.Bounds);
            Assert.Equal(body.Geometry.AssetId,after.AssetId);Assert.Equal(body.Geometry.Revision,after.Revision);
            Assert.Equal(before.StateId,restored.Snapshot.StateId);Assert.Same(after,Assert.Single(restored.Snapshot.Features.Values).Result);
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void LegacyGeometryMigrationPreservesOriginalBoundsAndDoesNotInventFiniteEvidence()
    {
        var old=new PackGeometry(new string('a',64),Guid.NewGuid(),(int)BodyKind.Sheet,
            [-1e100,-1e100,0],[1e100,1e100,1.6],0,null,null,
            PresentationBounds:new([1,1,0],[35,51,1.6],true));
        var input=MessagePackSerializer.Serialize(new PackGeometryTable([old]));var before=input.ToArray();
        var result=new CadSectionMigrationRegistry().Migrate(
            [new(new("geometry",2,"messagepack"),input)],
            new Dictionary<string,SectionFormat>{{"geometry",CadSectionMigrationRegistry.CurrentFormats["geometry"]}});
        Assert.Equal(3,result["geometry"].Format.Version);
        var restored=Assert.Single(MessagePackSerializer.Deserialize<PackGeometryTable>(result["geometry"].Bytes).Items);
        Assert.Null(restored.PresentationBounds);Assert.Equal(old.Min,restored.Min);Assert.Equal(old.Max,restored.Max);
        Assert.Equal(old.Hash,restored.Hash);Assert.Equal(old.Revision,restored.Revision);Assert.Equal(before,input);
    }
}
