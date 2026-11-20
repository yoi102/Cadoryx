using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Xunit;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Viewport;

public sealed class NativePresentationBoundsTests
{
    private static Shape Fixture(string name)=>NativeBrep.Read(Path.Combine(
        AppContext.BaseDirectory,"Fixtures","Exchange","PresentationBounds",name+".brep"));

    [Fact]
    public void BoundedBodyKeepsOriginalPhysicalMetadataAndLegacyDisplayPath()
    {
        var assets=new MemoryAssetStore();
        using(var shape=NativePrimitiveFixtures.CreateBox(2,3,4))
        using(var result=OcctGeometryBridge.StoreShape(shape,assets))
        {
            Assert.Null(result.Geometry.PresentationBounds);
            Assert.Equal(BodyKind.Solid,result.Geometry.Kind);
            Assert.InRange(result.Geometry.VolumeMm3,24-1e-9,24+1e-9);
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void UnboundedPlaneHasNoInventedFiniteOriginAndRetainsPhysicalBounds()
    {
        var assets=new MemoryAssetStore();
        using(var shape=Fixture("shifted-plane"))
        {
            var physical=shape.GetBoundingBox();
            using var result=OcctGeometryBridge.StoreShape(shape,assets);
            var display=Assert.IsType<CadPresentationBounds>(result.Geometry.PresentationBounds);
            Assert.True(display.HasUnboundedExtents);Assert.Null(display.FinitePart);
            Assert.Equal(physical.Minimum.X,result.Geometry.Bounds.Min.X);
            Assert.Equal(physical.Maximum.X,result.Geometry.Bounds.Max.X);
            Assert.True(result.Geometry.Bounds.Max.X>1e90);
            Assert.Equal(BodyKind.Sheet,result.Geometry.Kind);
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void MixedSheetsUseRealBoundedPartAndLeaveSourceBrepUnchanged()
    {
        var assets=new MemoryAssetStore();using var files=new TestFiles();
        using(var finite=Fixture("bounded-plane"))
        using(var infinite=Fixture("shifted-plane"))
        using(var shape=NativeConstructionFixtures.CreateCompound([finite,infinite]))
        {
            var finiteBounds=ShapePresentationBounds.Inspect(finite).FinitePart!.Value;
            byte[] before=File.ReadAllBytes(NativeBrep.Write(shape,files.PathFor("before.brep")));
            using var result=OcctGeometryBridge.StoreShape(shape,assets);
            var display=Assert.IsType<CadPresentationBounds>(result.Geometry.PresentationBounds);
            Assert.True(display.HasUnboundedExtents);var bounds=display.FinitePart!.Value;
            Assert.Equal(finiteBounds.Minimum.X,bounds.Min.X);Assert.Equal(finiteBounds.Maximum.X,bounds.Max.X);
            Assert.Equal(finiteBounds.Minimum.Y,bounds.Min.Y);Assert.Equal(finiteBounds.Maximum.Y,bounds.Max.Y);
            Assert.Equal(finiteBounds.Minimum.Z,bounds.Min.Z);Assert.Equal(finiteBounds.Maximum.Z,bounds.Max.Z);
            Assert.True(result.Geometry.Bounds.Max.X>1e90);
            Assert.Equal(before,File.ReadAllBytes(NativeBrep.Write(shape,files.PathFor("after.brep"))));
            Assert.Equal(BodyKind.Sheet,result.Geometry.Kind);
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void EmptySourceDoesNotInventUnboundedDisplayEvidence()
    {
        var assets=new MemoryAssetStore();
        using(var first=NativePrimitiveFixtures.CreateBox(2,3,4))
        using(var second=first.Translated(10,0,0))
        using(var shape=first.Common(second))
        using(var result=OcctGeometryBridge.StoreShape(shape,assets))
        {
            Assert.Equal(BodyKind.Empty,result.Geometry.Kind);Assert.Null(result.Geometry.PresentationBounds);
        }
        Assert.Equal(0,assets.Count);
    }

    [Fact]
    public void LiveNullOwnerIsRejectedBeforeStagingAnyAssets()
    {
        var assets=new MemoryAssetStore();using var shape=new global::OCCT.TopoDS_Shape();
        Assert.Throws<ArgumentException>(()=>OcctGeometryBridge.StoreShape(shape,assets));
        Assert.Equal(0,assets.Count);
    }
}
