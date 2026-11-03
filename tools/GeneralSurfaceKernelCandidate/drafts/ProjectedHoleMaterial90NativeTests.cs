using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

public sealed class ProjectedHoleMaterial90NativeTests
{
    [Theory]
    [InlineData(false,false)][InlineData(false,true)][InlineData(true,false)][InlineData(true,true)]
    public void ProjectedOriginalOuterAndHoleEqualIndependentWholeMaterial(bool spline,bool reverse)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3)
            .Select(v=>new GpPoint(5*u,5*v,6+.2*u*v))).ToArray();
        var definition=spline?FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2):
            FreeformSurfaceDefinition.Bezier(3,3,poles);
        using var basis=FreeformAuthoring.CreateSurfaceFace(definition);
        using var trimmed=SurfaceModeling.CreateTrimmedFace(basis,SketchProfile2d.Create(Rectangle(.1,.9),[Rectangle(.4,.6)],1e-7),1e-7);
        using var located=trimmed.Transformed(ShapeTransform.CreateTranslation(100,-50,7));
        using var reversed=located.Reversed();var original=reverse?reversed:located;
        var before=BrepReferenceSnapshot.Capture(original).CopyBrepBytes();
        var plane=new Axis3(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));
        using var result=CertifiedProjectedFace90.Create(original,plane,new(0,0,1));
        using var outer=ShapeFactory.CreatePolygonWire([new(101,-49,0),new(109,-49,0),new(109,-41,0),new(101,-41,0)],true);
        using var hole=ShapeFactory.CreatePolygonWire([new(104,-46,0),new(106,-46,0),new(106,-44,0),new(104,-44,0)],true);
        using var reverseHole=hole.Reversed();using var expected=PlanarWireFaces.Create(outer,[reverseHole]);
        using var missing=expected.Cut(result);using var extra=result.Cut(expected);
        Assert.Equal(global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE,result.Kind);
        Assert.InRange(Math.Abs(Area(result)-60),0,1e-7);
        Assert.InRange(Area(missing),0,1e-7);Assert.InRange(Area(extra),0,1e-7);
        Assert.Equal(8,result.GetTopologySummary().UniqueCounts.EdgeCount);
        Assert.Equal(before,BrepReferenceSnapshot.Capture(original).CopyBrepBytes());
        ReaderNativeObservation.Record();
    }
    private static SketchCurveChain2d Rectangle(double first,double last)
    {
        SketchPoint2d[] p=[new(first,first),new(last,first),new(last,last),new(first,last)];
        return SketchCurveChain2d.Create(Enumerable.Range(0,4).Select(i=>SketchCurve2d.Segment(p[i],p[(i+1)%4])).ToArray(),true,1e-7);
    }
    private static double Area(Shape shape)
    {
        if(shape.Kind==global::OCCT.TopAbs_ShapeEnum.TopAbs_FACE)return Math.Abs(shape.InspectAdaptiveProperties(InspectionPropertyKind.Area,1e-10).Properties.Mass);
        var faces=shape.GetFaces();try{return faces.Sum(Area);}finally{foreach(var face in faces)face.Dispose();}
    }
}
