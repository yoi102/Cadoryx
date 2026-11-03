using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

public sealed class CertifiedProjectedFace90NativeTests
{
    [Theory]
    [InlineData(false,false)][InlineData(false,true)][InlineData(true,false)][InlineData(true,true)]
    public void CompleteProjectedRectangleMatchesIndependentExactPlanarMaterial(bool spline,bool reverse)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3)
            .Select(v=>new GpPoint(3*u,2*v,6+.1*u*v))).ToArray();
        var definition=spline?FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2):
            FreeformSurfaceDefinition.Bezier(3,3,poles);
        using var source=FreeformAuthoring.CreateSurfaceFace(definition);
        using var located=source.Transformed(ShapeTransform.CreateTranslation(100,-50,7));
        using var reversed=located.Reversed();var original=reverse?reversed:located;
        var before=BrepReferenceSnapshot.Capture(original).CopyBrepBytes();
        var plane=new Axis3(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));
        using var result=CertifiedProjectedFace90.Create(original,plane,new(0,0,1));
        using var wire=ShapeFactory.CreatePolygonWire([new(100,-50,0),new(106,-50,0),new(106,-46,0),new(100,-46,0)],true);
        using var expected=ShapeFactory.CreatePlanarFace(wire);
        using var missing=expected.Cut(result);using var extra=result.Cut(expected);
        Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,result.Kind);
        Assert.True(result.GetValidationReport(true,true).IsValid);
        Assert.InRange(Math.Abs(Area(result)-24),0,1e-7);
        Assert.InRange(Area(missing),0,1e-7);Assert.InRange(Area(extra),0,1e-7);
        Assert.Equal(before,BrepReferenceSnapshot.Capture(original).CopyBrepBytes());
        using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(()=>CertifiedProjectedFace90.Create(original,plane,new(0,0,1),cancellation.Token));
        ReaderNativeObservation.Record();
    }
    private static double Area(Shape shape)
    {
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return Math.Abs(shape.InspectAdaptiveProperties(InspectionPropertyKind.Area,1e-10).Properties.Mass);
        var faces=shape.GetFaces();try{return faces.Sum(Area);}finally{foreach(var face in faces)face.Dispose();}
    }
}
