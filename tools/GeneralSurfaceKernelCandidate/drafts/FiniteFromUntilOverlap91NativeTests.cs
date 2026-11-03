using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

// The authored span and the actual changed material differ when a span crosses
// the original source boundary. Do not certify only disjoint adds/contained cuts.
public sealed class FiniteFromUntilOverlap91NativeTests
{
    [Theory]
    [InlineData(false,false,false)][InlineData(false,false,true)]
    [InlineData(false,true,false)][InlineData(false,true,true)]
    [InlineData(true,false,false)][InlineData(true,false,true)]
    [InlineData(true,true,false)][InlineData(true,true,true)]
    public void PartialSourceOverlapKeepsTheWholeAuthoredSpanAndOnlyChangesItsBooleanMaterial(bool cut,bool spline,bool hole)
    {
        using var source=ShapeFactory.CreateBox(10,10,5);var faces=source.GetFaces();
        try
        {
            var support=faces.Single(f=>f.GetBoundingBox().Maximum.Z<1e-6);
            using var profile=SketchProfile2d.Create(Rectangle(3,7),hole?[Rectangle(4,6)]:[],1e-7).CreateFace(SketchPlane.XY);
            using var from=Surface(spline,2);using var until=Surface(spline,7);
            byte[] before=BrepReferenceSnapshot.Capture(source).CopyBrepBytes();
            var plane=new Axis3(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));
            using var result=FiniteFromUntilNativeCandidate91.Build(source,profile,support,from,until,plane,new(0,0,1),!cut);
            // z=base+.008*x*y; both rectangles are centered at (5,5).
            // Integrating the bilinear term over outer-minus-hole gives .2*A.
            double area=hole?12:16,changed=(cut?2.8:2.2)*area;
            Assert.InRange(Math.Abs(Volume(result.Material)-changed),0,1e-7);
            Assert.InRange(Math.Abs(Volume(result.Result)-(cut?500-changed:500+changed)),0,1e-7);
            Assert.Equal(before,BrepReferenceSnapshot.Capture(source).CopyBrepBytes());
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
