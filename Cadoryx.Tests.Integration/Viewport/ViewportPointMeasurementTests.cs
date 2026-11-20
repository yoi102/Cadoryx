using Cadoryx.NativeOcct;
using Cadoryx.NativeFixtures;
using Cadoryx.Commands;
using Cadoryx.Db;
using Cadoryx.Editor;
using Cadoryx.Kernel.Abstractions;
using Cadoryx.Kernel.Occt;
using Cadoryx.Rendering;
using Cadoryx.ViewModels;
using Cadoryx.ViewModels.Services.Platform.Notifications;
using Xunit;
using DocumentSnapshot=Cadoryx.Db.DocumentSnapshot;
using Cadoryx.Kernel.Abstractions.Assets;
using Cadoryx.Db.Features;
using Cadoryx.NativeOcct.Topology;

namespace Cadoryx.Tests.Viewport;

public sealed class ViewportPointMeasurementTests
{
    [Fact] public void OrderedPointsDistinguishLengthAndSecondPointAngleVertex()
    {
        var distance=ViewportMeasurement.Evaluate(ViewportMeasurementMode.Distance,[new(new(1,2,3)),new(new(4,6,15))]);
        Assert.Equal(13,distance.Value,10);Assert.False(distance.IsAngle);
        var angle=ViewportMeasurement.Evaluate(ViewportMeasurementMode.ThreePointAngle,[new(new(10,0,0)),new(Vector3d.Zero),new(new(0,20,0))]);
        Assert.Equal(90,angle.Value,10);Assert.True(angle.IsAngle);
        Assert.Throws<CadValidationException>(()=>ViewportMeasurement.Evaluate(ViewportMeasurementMode.ThreePointAngle,[new(Vector3d.Zero),new(Vector3d.Zero),new(Vector3d.UnitZ)]));
        Assert.Throws<CadValidationException>(()=>ViewportMeasurement.Evaluate(ViewportMeasurementMode.Distance,[new(Vector3d.Zero)]));
    }
    [Fact] public void PlaneAnglesAreUnorientedAndReturnBothSmallerAndSupplementaryAngles()
    {
        var result=ViewportMeasurement.Evaluate(ViewportMeasurementMode.PlaneAngle,[new(Vector3d.Zero,Vector3d.UnitZ),new(new(1,2,3),new(0,Math.Sqrt(3)/2,.5))]);
        Assert.Equal(60,result.Value,10);Assert.Equal(120,result.SupplementaryAngle!.Value,10);
        var parallel=ViewportMeasurement.Evaluate(ViewportMeasurementMode.PlaneAngle,[new(Vector3d.Zero,Vector3d.UnitZ),new(Vector3d.Zero,Vector3d.UnitZ*-1)]);
        Assert.Equal(0,parallel.Value,10);Assert.Equal(180,parallel.SupplementaryAngle);
        Assert.Throws<CadValidationException>(()=>ViewportMeasurement.Evaluate(ViewportMeasurementMode.PlaneAngle,[new(Vector3d.Zero),new(Vector3d.Zero,Vector3d.UnitZ)]));
    }
    [Fact] public void PackageRayQueryUsesTrimmedWorldFaceAndReturnsCopiedHitsAfterDisposal()
    {
        using var wire=NativeTopologyFixtures.CreatePolygonWire([new(0,0,0),new(10,0,0),new(10,10,0),new(0,10,0)],true);
        using var local=NativeTopologyFixtures.CreatePlanarFace(wire);
        var placement=new RigidTransform3d(new(100,200,300),Quaterniond.FromAxisAngle(new(0,1,0),Math.PI/6));
        using var transform=OcctGeometryBridge.ToNative(placement);using var face=local.Transformed(transform);
        var origin=placement.Apply(new(5,5,20));var direction=placement.Rotation.Rotate(new(0,0,-1));var expected=placement.Apply(new(5,5,0));
        var hits=RayHits(face,origin,direction,1e-7);
        Assert.True(hits.Done);var copied=Assert.Single(hits.Points);
        Assert.True((copied-expected).Length<1e-8);
        var outside=placement.Apply(new(20,20,20));
        var miss=RayHits(face,outside,direction,1e-7);
        Assert.True(miss.Done);Assert.Empty(miss.Points);
        var vertices=face.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_VERTEX);
        try
        {
            Assert.NotEmpty(vertices);
            foreach(var vertex in vertices)
            {
                var exact=vertex.GetVertexPoint();var inLocal=placement.Inverse().Apply(new(exact.X,exact.Y,exact.Z));
                Assert.True(Math.Abs(inLocal.Z)<1e-9);
                Assert.True(Math.Min(Math.Abs(inLocal.X),Math.Abs(inLocal.X-10))<1e-9);
                Assert.True(Math.Min(Math.Abs(inLocal.Y),Math.Abs(inLocal.Y-10))<1e-9);
            }
        }
        finally{foreach(var vertex in vertices)vertex?.Dispose();}
    }
    [Fact] public async Task PointPickSequenceClearsOnExitAndRejectsDegenerateAngleWithoutLosingEarlierPicks()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Point sequence"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.Review.StartViewportMeasurementCommand.Execute("ThreePointAngle");
            vm.Review.AcceptViewportPoint(new(new(10,0,0)));vm.Review.AcceptViewportPoint(new(Vector3d.Zero));
            vm.Review.AcceptViewportPoint(new(Vector3d.Zero));Assert.Equal(2,vm.Review.MeasurementPicks.Count);Assert.Null(vm.Review.PointMeasurementResult);
            vm.Review.AcceptViewportPoint(new(new(0,10,0)));Assert.Equal(90,vm.Review.PointMeasurementResult!.Value,10);Assert.NotEmpty(vm.Review.Rows);
            vm.Review.AcceptViewportPoint(new(new(5,5,5)));Assert.Single(vm.Review.MeasurementPicks);Assert.Null(vm.Review.PointMeasurementResult);
            vm.Review.EndViewportReview();Assert.Empty(vm.Review.MeasurementPicks);Assert.False(vm.Review.IsViewportMeasurement);
            vm.Review.AcceptViewportPoint(new(Vector3d.Zero));Assert.Empty(vm.Review.MeasurementPicks);
        }
        finally{vm.Detach();}
    }
    [Fact] public void ReviewMarkersHaveNoSelectableCompSolidTopology()
    {
        using var sphere=NativePrimitiveFixtures.CreateSphere(1);
        using var wire=NativeTopologyFixtures.CreatePolygonWire([new(0,0,0),new(1,1,1)],false);
        foreach(var shape in new[]{sphere,wire})
        {
            var parts=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_COMPSOLID);
            try{Assert.Empty(parts);}
            finally{foreach(var part in parts)part?.Dispose();}
        }
    }
    [Fact] public async Task SceneChangeEndsPointCaptureAndClearsOldResult()
    {
        var assets=new MemoryAssetStore();var kernel=new OcctGeometryKernel();
        await using var session=new CadDocumentSession(DocumentSnapshot.Create("Measurement revision"),assets,kernel,new InlineSessionDispatcher());
        await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(10,20,30,RigidTransform3d.Identity),"Box"));
        var vm=new CadDocumentViewModel(session,kernel,new CadMessageLog());
        try
        {
            vm.Review.StartViewportMeasurementCommand.Execute("Distance");
            vm.Review.AcceptViewportPoint(new(Vector3d.Zero));vm.Review.AcceptViewportPoint(new(new(10,0,0)));
            Assert.Equal(10,vm.Review.PointMeasurementResult!.Value,10);
            await session.ExecuteAsync(new AddBodyCommand(new BoxRecipe(2,3,4,RigidTransform3d.Translate(50,0,0)),"Next"));
            Assert.False(vm.Review.IsViewportMeasurement);Assert.Empty(vm.Review.MeasurementPicks);
            Assert.Null(vm.Review.PointMeasurementResult);Assert.Empty(vm.Review.Rows);
        }
        finally{vm.Detach();}
    }
    // Original IntCurvesFace_ShapeIntersector query; points are copied before the algorithm is released.
    private static (bool Done,Vector3d[] Points) RayHits(global::OCCT.TopoDS_Shape face,Vector3d origin,Vector3d direction,double tolerance)
    {
        using var start=new global::OCCT.gp_Pnt(origin.X,origin.Y,origin.Z);using var axis=new global::OCCT.gp_Dir(direction.X,direction.Y,direction.Z);
        using var line=new global::OCCT.gp_Lin(start,axis);
        var algorithm=new global::OCCT.IntCurvesFace_ShapeIntersector();
        try
        {
            algorithm.Load(face,tolerance);algorithm.Perform(line,0,100);
            if(!algorithm.IsDone())return(false,[]);
            int count=algorithm.NbPnt();Assert.InRange(count,0,4096);
            var points=new Vector3d[count];
            for(int i=1;i<=count;i++){using var p=algorithm.Pnt(i);points[i-1]=new(p.X(),p.Y(),p.Z());}
            return(true,points);
        }
        finally{algorithm?.Dispose();}
    }
}
