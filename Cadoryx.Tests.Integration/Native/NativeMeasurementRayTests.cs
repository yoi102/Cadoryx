using Cadoryx.NativeFixtures;
using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Db;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering.Occt;
using Xunit;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Native;

public sealed class NativeMeasurementRayTests
{
    private static Shape Face()
    {
        using var wire = NativeTopologyFixtures.CreatePolygonWire([new(0,0,0),new(10,0,0),new(10,10,0),new(0,10,0)],true);
        return NativeTopologyFixtures.CreatePlanarFace(wire);
    }

    [Fact] public void TransformedTrimmedFaceHitIsCopiedAndSourceRemainsUsable()
    {
        using var local = Face();
        var placement = new RigidTransform3d(new(100,200,300),Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/6));
        using var transform = OcctGeometryBridge.ToNative(placement);
        using var world = local.Transformed(transform);
        var origin = placement.Apply(new(5,5,20));
        var direction = placement.Rotation.Rotate(new(0,0,-1));
        var hit = NativeMeasurementRay.FirstHit(world,origin,direction,100);
        Assert.NotNull(hit);
        Assert.True((hit.Value-placement.Apply(new(5,5,0))).Length<1e-8);
        Assert.True(world.IsValid); Assert.Equal(1,world.FaceCount);
        world?.Dispose();
        Assert.True((hit.Value-placement.Apply(new(5,5,0))).Length<1e-8);
    }

    [Fact] public void TrimMissAndBoundedRangeDoNotBecomeInfinitePlaneHits()
    {
        using var face = Face();
        Assert.Null(NativeMeasurementRay.FirstHit(face,new(20,20,20),new(0,0,-1),100));
        Assert.Null(NativeMeasurementRay.FirstHit(face,new(5,5,20),new(0,0,-1),10));
        Assert.Null(NativeMeasurementRay.FirstHit(face,new(5,5,20),new(0,0,1),100));
    }

    [Fact] public void IndependentQueriesDoNotAccumulateLoadStateAndDirectionsAreNormalized()
    {
        using var face = Face();
        Assert.Equal(new Vector3d(5,5,0),NativeMeasurementRay.FirstHit(face,new(5,5,20),new(0,0,-100),30));
        Assert.Null(NativeMeasurementRay.FirstHit(face,new(20,20,20),new(0,0,-1),100));
        Assert.Equal(new Vector3d(1,2,0),NativeMeasurementRay.FirstHit(face,new(1,2,20),new(0,0,-1),30));
    }

    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(1000001)]
    [InlineData(double.NaN)] [InlineData(double.PositiveInfinity)]
    public void MeasurementRangePolicyRejectsUnsupportedQueries(double limit)
    {
        using var face = Face();
        var error=Assert.Throws<CadValidationException>(()=>NativeMeasurementRay.FirstHit(face,new(5,5,20),new(0,0,-1),limit));
        Assert.Equal("MeasureRayRangeLimit",error.Message);
    }
}
