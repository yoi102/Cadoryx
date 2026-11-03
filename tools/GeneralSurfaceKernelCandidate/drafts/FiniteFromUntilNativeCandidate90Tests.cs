using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

public sealed class FiniteFromUntilNativeCandidate90Tests
{
    [Theory]
    [InlineData(false,false)][InlineData(false,true)][InlineData(true,false)][InlineData(true,true)]
    public void NativeFromUntilMustCoverEntireIndependentMaterialAndKeepAllInputs(bool spline,bool hole)
    {
        using var source=ShapeFactory.CreateBox(10,10,5);var faces=source.GetFaces();
        try
        {
            var support=faces.Single(f=>f.GetBoundingBox().Minimum.Z>4.999);
            var profile=SketchProfile2d.Create(Rectangle(3,7),hole?[Rectangle(4,6)]:[],1e-7);
            using var start=profile.CreateFace(new(new(0,0,5),new(1,0,0),new(0,1,0)));
            using var from=Surface(spline,7);using var until=Surface(spline,12);
            var plane=new Axis3(new(0,0,5),new(0,0,1),new(1,0,0),new(0,1,0));
            using var result=FiniteFromUntilNativeCandidate90.Build(source,start,support,from,until,plane,new(0,0,1),true);
            double expected=5*(hole?12:16);
            Assert.InRange(Math.Abs(Volume(result.Material)-expected),0,1e-7);
            Assert.InRange(Math.Abs(Volume(result.Result)-500-expected),0,1e-7);
            Assert.Throws<InvalidDataException>(()=>FiniteFromUntilNativeCandidate90.Build(source,start,support,until,from,plane,new(0,0,1),true));
            using var cancel=new CancellationTokenSource();cancel.Cancel();
            Assert.Throws<OperationCanceledException>(()=>FiniteFromUntilNativeCandidate90.Build(source,start,support,from,until,plane,new(0,0,1),true,cancel.Token));
            ReaderNativeObservation.Record();
        }
        finally{foreach(var face in faces)face.Dispose();}
    }
    private static Shape Surface(bool spline,double z)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new GpPoint(5*u,5*v,z+.2*u*v))).ToArray();
        return FreeformAuthoring.CreateSurfaceFace(spline?FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2):
            FreeformSurfaceDefinition.Bezier(3,3,poles));
    }
    private static SketchCurveChain2d Rectangle(double first,double last)
    {
        SketchPoint2d[] p=[new(first,first),new(last,first),new(last,last),new(first,last)];
        return SketchCurveChain2d.Create(Enumerable.Range(0,4).Select(i=>SketchCurve2d.Segment(p[i],p[(i+1)%4])).ToArray(),true,1e-7);
    }
    private static double Volume(Shape shape)
    {
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID)return Math.Abs(shape.InspectAdaptiveProperties(InspectionPropertyKind.Volume,1e-11).Properties.Mass);
        var solids=shape.GetSubShapes(global::OCCT.TopAbs_ShapeEnum.TopAbs_SOLID);try{return solids.Sum(Volume);}finally{foreach(var solid in solids)solid.Dispose();}
    }
}
