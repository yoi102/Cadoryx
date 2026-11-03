using Cadoryx.NativeOcct;
using Shape = global::OCCT.TopoDS_Shape;
using Cadoryx.Kernel.Occt.SurfaceProof;
using OcctSharp;
using OcctSharp.CopiedCollections;
using OcctSharp.DirectionalBoundaryWorkspaces;
using OcctSharp.Values;
using Xunit;

namespace Cadoryx.Tests;

// Application reader integration, separate from finite trim/material acceptance.
public sealed class OriginalBoundaryReader90NativeTests
{
    private static readonly Axis3 Plane=new(new(0,0,0),new(0,0,1),new(1,0,0),new(0,1,0));

    [Theory]
    [InlineData(false,false,false)][InlineData(false,false,true)]
    [InlineData(false,true,false)][InlineData(false,true,true)]
    [InlineData(true,false,false)][InlineData(true,false,true)]
    [InlineData(true,true,false)][InlineData(true,true,true)]
    public void EveryOriginalSplineOccurrenceBindsTheWholeProjectedBasis(bool spline,bool rational,bool reverse)
    {
        var poles=Enumerable.Range(0,3).SelectMany(u=>Enumerable.Range(0,3).Select(v=>new GpPoint(3*u,2*v,6+.1*u*v))).ToArray();
        double[]? weights=rational?[1,1.2,1,1.1,1.3,1.1,1,1.2,1]:null;
        var definition=spline?FreeformSurfaceDefinition.BSpline(3,3,poles,[0,1],[3,3],[0,1],[3,3],2,2,weights:weights):FreeformSurfaceDefinition.Bezier(3,3,poles,weights);
        using var original=FreeformAuthoring.CreateSurfaceFace(definition);
        using var located=original.Transformed(ShapeTransform.CreateTranslation(100,-50,7));
        using var reversed=located.Reversed();
        VerifyAll(reverse?reversed:located,spline?6:5);
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public void ActualLineOccurrencesUseTheOriginalLineAndFiniteParameterInterval(bool spline)
    {
        string name=spline?"d8-bspline-plane-line-boundary.brep":"d8-bezier-plane-line-boundary.brep";
        using var original=ShapeExchange.ReadBrep(Path.Combine(AppContext.BaseDirectory,"fixtures",name));
        using var located=original.Transformed(ShapeTransform.CreateTranslation(100,-50,7));
        VerifyAll(located,0);
    }

    private static void VerifyAll(Shape face,int expectedType)
    {
        byte[] before=BrepReferenceSnapshot.Capture(face).CopyBrepBytes();
        var complete=DirectionalBoundaryCoefficientCertificate90.CertifyAll(face,Plane,new(0,0,1));
        Assert.Equal(4,complete.Count);
        Assert.Equal(new[]{0,1,2,3},complete.Select(c=>c.Index));
        Assert.All(complete,c=>Assert.True(c.Certificate.IsProved,c.Certificate.Reason));
        using(var cancelled=new CancellationTokenSource())
        {
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(()=>DirectionalBoundaryCoefficientCertificate90.CertifyAll(face,Plane,new(0,0,1),cancelled.Token));
        }
        using var projection=DirectionalBoundaryProjections.Project(face,Plane,new(0,0,1));
        Assert.Equal(4,projection.Occurrences.Count);
        var retained=new List<OriginalBoundaryProofInput>();
        for(int index=0;index<projection.Occurrences.Count;index++)
        {
            var occurrence=projection.Occurrences[index];
            var input=OriginalBoundaryCoefficientReader90.Read(projection,index);
            Assert.Same(occurrence,input.NativeSnapshot.Occurrence);
            Assert.Equal(expectedType,(int)input.NativeSnapshot.LocalBasisType);
            using var projected=projection.CopyCurve(index);
            var target=ReadProjected(projected,occurrence);
            var result=ProjectedBoundaryCoefficientProof.Certify(input.WorldCoefficients,target,
                new(0,0,0),new(0,0,1),new(0,0,1),occurrence.OriginalFirst,occurrence.OriginalLast);
            Assert.True(result.IsProved,result.Reason);
            Assert.Equal(input.WorldCoefficients.Poles.Count,result.CheckedPoleCount);
            Assert.Equal(input.LocalCoefficients.ExpandedKnots,input.WorldCoefficients.ExpandedKnots);
            Assert.Equal(input.LocalCoefficients.Poles.Select(p=>p.Weight),input.WorldCoefficients.Poles.Select(p=>p.Weight));
            retained.Add(input);
        }
        Assert.Equal(before,BrepReferenceSnapshot.Capture(face).CopyBrepBytes());
        ReaderNativeObservation.Record();
        Assert.Throws<ArgumentOutOfRangeException>(()=>OriginalBoundaryCoefficientReader90.Read(projection,-1));
        Assert.Throws<ArgumentOutOfRangeException>(()=>OriginalBoundaryCoefficientReader90.Read(projection,projection.Occurrences.Count));
        projection.Dispose();
        Assert.Throws<ObjectDisposedException>(()=>OriginalBoundaryCoefficientReader90.Read(projection,0));
        Assert.All(retained,input=>Assert.NotEmpty(input.WorldCoefficients.Poles));
    }

    private static BoundaryCurveCoefficients ReadProjected(GeomCurve curve,DirectionalBoundaryOccurrence occurrence)
    {
        using var adaptor=new GeomAdaptorCurve(curve);
        Assert.Equal((int)occurrence.ProjectedCurveType,(int)adaptor.OcctGetType());
        // The actual returned full basis must preserve original u. A change in
        // knots, weights or dispatch is rejected by the coefficient proof.
        if((int)occurrence.ProjectedCurveType==6)
        {
            using var spline=adaptor.BSpline()??throw new InvalidDataException("Missing projected BSpline.");
            var nativePoles=GeomBSplineCurveCollections.Poles(spline);
            Assert.Equal(1,nativePoles.Lower);Assert.Equal(spline.NbPoles(),nativePoles.Count);
            var poles=Enumerable.Range(1,spline.NbPoles()).Select(i=>
            {
                var p=nativePoles[i];return new BoundaryPole3(p.X,p.Y,p.Z,spline.Weight(i));
            }).ToArray();
            var knots=Enumerable.Range(1,spline.NbKnots()).SelectMany(i=>Enumerable.Repeat(spline.Knot(i),spline.Multiplicity(i))).ToArray();
            return new(spline.Degree(),knots,poles);
        }
        using var bezier=adaptor.Bezier()??throw new InvalidDataException("Missing projected Bezier.");
        var nativeBezierPoles=GeomBezierCurveCollections.Poles(bezier);
        Assert.Equal(1,nativeBezierPoles.Lower);Assert.Equal(bezier.NbPoles(),nativeBezierPoles.Count);
        var bezierPoles=Enumerable.Range(1,bezier.NbPoles()).Select(i=>
        {
            var p=nativeBezierPoles[i];return new BoundaryPole3(p.X,p.Y,p.Z,bezier.Weight(i));
        }).ToArray();
        int degree=bezier.Degree();
        return new(degree,[..Enumerable.Repeat(0d,degree+1),..Enumerable.Repeat(1d,degree+1)],bezierPoles);
    }
}
